using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using IdlePlus.Settings;
using IdlePlus.Settings.Types;
using IdlePlus.Utilities;

namespace IdlePlus.Webhooks {

	public enum WebhookKind {
		BossDrops, RareDrops, Combat,
		ClanActions, ClanLogins, ClanEvents, ClanParties, ClanChat,
		Levels, Achievements, Quests, Market, Tasks,
		Milestones, Invitations, PrivateMessages
	}

	/// <summary>
	/// Reports things the game tells this client (a boss dropped something, a
	/// clan member logged in...) to an address the player has entered in the
	/// settings. Nothing is sent unless the player entered an address and
	/// turned the kind of report on, and nothing is ever sent to the game.
	///
	/// Two kinds of address work:
	///  - a Discord webhook address: a readable line is posted to that channel;
	///  - any other address: the same JSON the original Idle Plus sent
	///    (see WEBHOOKS.md), for people running their own server.
	/// </summary>
	public static class WebhookSender {

		private const int MaxQueued = 200;
		private const int MaxTries = 3;

		private class Request {
			public string Url, Body, Token;
			public bool Discord;
			public int Tries;
		}

		private static readonly HttpClient Http = CreateClient();
		private static readonly Queue<Request> Pending = new Queue<Request>();
		private static bool _working;
		private static bool _loggedFailure;

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-Webhooks");
			return client;
		}

		public static bool Enabled(WebhookKind kind) {
			if (string.IsNullOrWhiteSpace(ModSettings.Hooks.Url.Value)) return false;
			return Toggle(kind).Value;
		}

		private static ToggleSetting Toggle(WebhookKind kind) => ModSettings.Hooks.Toggles[kind];

		// Reports that don't say which account they are about: two accounts may
		// each get "the same" one (both invited by the same player...), and both
		// should be sent. Every other report names its player, clan or party.
		private static bool IsPersonal(WebhookKind kind) {
			return kind == WebhookKind.Invitations || kind == WebhookKind.PrivateMessages;
		}

		/// <summary>
		/// Queue a report. Must be called from the game's main thread.
		/// </summary>
		/// <param name="kind">Which setting has to be on for this to be sent.</param>
		/// <param name="path">Path added to the address, for example "/clan". Not used for Discord.</param>
		/// <param name="parameters">Sent as "params".</param>
		/// <param name="text">The line posted to Discord. Null: not worth a Discord post.</param>
		/// <param name="extraJson">Extra members for the JSON body, for example "\"loot\":[...]".</param>
		public static void Send(WebhookKind kind, string path, List<KeyValuePair<string, string>> parameters, string text,
			string extraJson = null) {
			try {
				if (!Enabled(kind)) return;
				var url = ModSettings.Hooks.Url.Value.Trim();
				var request = new Request { Token = (ModSettings.Hooks.Token.Value ?? "").Trim() };

				request.Discord = IsDiscord(url);
				if (request.Discord && text == null) return;

				// Other game windows of ours may be told about the same thing.
				var metadata = Metadata();
				var description = new StringBuilder(kind.ToString()).Append(',').Append(path).Append(',').Append(metadata[2].Value);
				if (IsPersonal(kind)) description.Append(',').Append("to:").Append(metadata[0].Value);
				foreach (var entry in parameters) description.Append(',').Append(entry.Key).Append('=').Append(entry.Value);
				if (!string.IsNullOrEmpty(extraJson)) description.Append(',').Append(extraJson);
				if (!ReportOnce.Claim(description.ToString())) return;

				if (request.Discord) {
					request.Url = url;
					if (text.Length > 1900) text = text.Substring(0, 1900) + "...";
					// allowed_mentions: a player name must never be able to ping @everyone.
					request.Body = "{\"content\":" + Json.Quote(text) + ",\"allowed_mentions\":{\"parse\":[]}}";
				} else {
					request.Url = url.TrimEnd('/') + path;
					var body = new StringBuilder("{\"metadata\":{");
					var first = true;
					foreach (var entry in metadata) Json.Member(body, entry.Key, entry.Value, ref first);
					body.Append("},\"params\":{");
					first = true;
					foreach (var entry in parameters) Json.Member(body, entry.Key, entry.Value, ref first);
					body.Append('}');
					if (!string.IsNullOrEmpty(extraJson)) body.Append(',').Append(extraJson);
					body.Append('}');
					request.Body = body.ToString();
				}

				Enqueue(request);
			} catch (Exception e) {
				IdleLog.Error("Couldn't prepare a webhook report.", e);
			}
		}

		private static void Enqueue(Request request) {
			lock (Pending) {
				if (Pending.Count >= MaxQueued) return;
				Pending.Enqueue(request);
				if (_working) return;
				_working = true;
			}
			Task.Run(Work);
		}

		/// <summary>
		/// Sent once when the player enters a new address, so they can see it works.
		/// </summary>
		public static void SendTest() {
			try {
				var url = (ModSettings.Hooks.Url.Value ?? "").Trim();
				if (url.Length == 0) return;
				_loggedFailure = false;
				const string text = "Idle Plus is connected. Reports you turn on in the settings will appear here.";
				var request = new Request { Token = (ModSettings.Hooks.Token.Value ?? "").Trim(), Discord = IsDiscord(url) };
				if (request.Discord) {
					request.Url = url;
					request.Body = "{\"content\":" + Json.Quote(text) + ",\"allowed_mentions\":{\"parse\":[]}}";
				} else {
					request.Url = url.TrimEnd('/') + "/test";
					var body = new StringBuilder("{\"metadata\":{");
					var first = true;
					foreach (var entry in Metadata()) Json.Member(body, entry.Key, entry.Value, ref first);
					body.Append("},\"params\":{\"action\":\"test\"}}");
					request.Body = body.ToString();
				}
				Enqueue(request);
			} catch (Exception e) {
				IdleLog.Error("Couldn't send the webhook test message.", e);
			}
		}

		private static bool _sending;

		/// <summary>
		/// Wait a moment for what is queued to be sent. Only for when the game
		/// is closing and there won't be a later.
		/// </summary>
		public static void Flush(int milliseconds) {
			var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
			while (DateTime.UtcNow < until) {
				lock (Pending) if (Pending.Count == 0 && !_sending) return;
				System.Threading.Thread.Sleep(20);
			}
		}

		public static bool IsDiscord(string url) {
			if (string.IsNullOrEmpty(url)) return false;
			return url.IndexOf("discord.com/api/webhooks/", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       url.IndexOf("discordapp.com/api/webhooks/", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static List<KeyValuePair<string, string>> Metadata() {
			var result = new List<KeyValuePair<string, string>>();
			string player = "Unknown", mode = "Unknown", clan = "None";
			try {
				var data = global::Player.PlayerData.Instance;
				if (data != null) {
					player = data.Username ?? player;
					mode = data.GameMode.ToString();
				}
			} catch { /* not logged in yet */ }
			try {
				var guild = global::Guilds.GuildManager.Instance?.OurGuild;
				if (guild != null && !string.IsNullOrEmpty(guild.Name)) clan = guild.Name;
			} catch { /* no clan */ }
			result.Add(new KeyValuePair<string, string>("playerName", player));
			result.Add(new KeyValuePair<string, string>("gameMode", mode));
			result.Add(new KeyValuePair<string, string>("clanName", clan));
			result.Add(new KeyValuePair<string, string>("timestamp",
				DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
			result.Add(new KeyValuePair<string, string>("clientVersion", IdlePlus.ModVersion));
			return result;
		}

		private static async Task Work() {
			while (true) {
				Request request;
				lock (Pending) {
					if (Pending.Count == 0) { _working = false; _sending = false; return; }
					request = Pending.Dequeue();
					_sending = true;
				}

				var wait = 0;
				try {
					using (var message = new HttpRequestMessage(HttpMethod.Post, request.Url)) {
						message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
						if (!request.Discord && request.Token.Length > 0)
							message.Headers.TryAddWithoutValidation("Authorization", request.Token);
						using (var response = await Http.SendAsync(message).ConfigureAwait(false)) {
							var code = (int)response.StatusCode;
							if (code == 429) {
								// Asked to slow down.
								wait = 3000;
								var after = response.Headers.RetryAfter;
								if (after != null && after.Delta.HasValue)
									wait = (int)Math.Min(30000, after.Delta.Value.TotalMilliseconds + 250);
							} else if (code >= 500) {
								wait = 1000 * (request.Tries + 1);
							} else if (code >= 400) {
								// Our mistake or a wrong address, trying again won't help.
								LogFailure("the address answered with error " + code);
								request.Tries = MaxTries;
							}
						}
					}
				} catch (Exception e) {
					wait = 1000 * (request.Tries + 1);
					if (request.Tries + 1 >= MaxTries) LogFailure(e.InnerException?.Message ?? e.Message);
				}

				lock (Pending) _sending = false;
				if (wait > 0 && ++request.Tries < MaxTries) {
					await Task.Delay(wait).ConfigureAwait(false);
					lock (Pending) Pending.Enqueue(request);
				} else if (request.Discord) {
					// Stay well below Discord's limit.
					await Task.Delay(600).ConfigureAwait(false);
				}
			}
		}

		// The address is a secret (anyone who has a Discord webhook address can
		// post to it), so it is never written to the log.
		private static void LogFailure(string reason) {
			if (_loggedFailure) return;
			_loggedFailure = true;
			IdleLog.Warn("A webhook report couldn't be delivered: " + reason +
			             ". Further failures won't be logged until the game restarts.");
		}
	}

	/// <summary>The little JSON writing this needs.</summary>
	public static class Json {

		public static string Quote(string text) {
			var result = new StringBuilder("\"");
			foreach (var c in text ?? "") {
				switch (c) {
					case '"': result.Append("\\\""); break;
					case '\\': result.Append("\\\\"); break;
					case '\n': result.Append("\\n"); break;
					case '\r': result.Append("\\r"); break;
					case '\t': result.Append("\\t"); break;
					default:
						if (c < ' ') result.Append("\\u").Append(((int)c).ToString("x4"));
						else result.Append(c);
						break;
				}
			}
			return result.Append('"').ToString();
		}

		public static void Member(StringBuilder body, string name, string value, ref bool first) {
			if (!first) body.Append(',');
			first = false;
			body.Append(Quote(name)).Append(':').Append(Quote(value));
		}
	}
}
