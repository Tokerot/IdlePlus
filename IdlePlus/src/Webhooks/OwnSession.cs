using System;
using System.Collections.Generic;
using IdlePlus.Utilities;
using UnityEngine;

namespace IdlePlus.Webhooks {

	/// <summary>
	/// The server tells a client when other clan members log in and out, but
	/// not about itself. This reports our own login and logout the same way,
	/// so the channel shows everyone.
	/// </summary>
	public static class OwnSession {

		private static float _loginTime = -1f;
		private static bool _loginPending;
		private static string _loggedInAs;

		/// <summary>Seconds since this character logged in, large if it hasn't.</summary>
		public static float SecondsSinceLogin => _loginTime < 0 ? float.MaxValue : Time.unscaledTime - _loginTime;

		public static void Started() {
			_loginTime = Time.unscaledTime;
			_loginPending = true;
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (!_loginPending) return;
			try {
				// The report says which clan we are in, so wait until the game knows.
				var since = SecondsSinceLogin;
				if (since < 2f) return;
				string clan = null;
				try { clan = global::Guilds.GuildManager.Instance?.OurGuild?.Name; } catch { /* not ready */ }
				if (string.IsNullOrEmpty(clan) && since < 20f) return;
				_loginPending = false;

				var data = global::Player.PlayerData.Instance;
				var name = data != null ? data.Username : null;
				if (string.IsNullOrEmpty(name)) return;
				_loggedInAs = name;
				Report("member-logged-in", $"{name} logged in.", name);
			} catch (Exception e) {
				_loginPending = false;
				IdleLog.Error("Webhooks: own login report failed.", e);
			}
		}

		/// <summary>Back at the character selection, or the game is closing.</summary>
		public static void Ended(bool closing) {
			try {
				_loginPending = false;
				_loginTime = -1f;
				var name = _loggedInAs;
				_loggedInAs = null;
				if (string.IsNullOrEmpty(name)) return;
				Report("member-logged-out", $"{name} logged out.", name);
				// The game is about to go away, give the message a moment to leave.
				if (closing && WebhookSender.Enabled(WebhookKind.ClanLogins)) WebhookSender.Flush(2500);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: own logout report failed.", e);
			}
		}

		// Same shape as the report about another member, so that a second game
		// window in the same clan, which is told about us by the server, and we
		// don't both post it.
		private static void Report(string action, string text, string name) {
			if (!WebhookSender.Enabled(WebhookKind.ClanLogins)) return;
			WebhookSender.Send(WebhookKind.ClanLogins, "/clan", new List<KeyValuePair<string, string>> {
				new KeyValuePair<string, string>("action", action),
				new KeyValuePair<string, string>("username", name)
			}, text);
		}
	}
}
