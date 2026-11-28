using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Combat;
using Databases;
using Guilds.ClanBossCanvas;
using IdlePlus.API.Utility.Game;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Network;
using Tasks;
using UnityEngine;

namespace IdlePlus.Webhooks {

	/// <summary>
	/// Records what bosses drop, who got it and who was in the fight. Every
	/// drop is written to a file next to the mod (boss-drops.csv) and, when
	/// turned on, reported through the webhook.
	/// </summary>
	public static class BossDrops {

		public class Loot {
			public string Player;
			public int ItemId, Amount;
			public bool ToClan;
		}

		private static string LogFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "boss-drops.csv");

		// The same drop can reach us through two of the game's paths.
		private static readonly Dictionary<string, float> Recent = new Dictionary<string, float>();
		private static List<string> _clanBossParty = new List<string>();

		#region Hooks (called by WebhookPatches)

		// ClanBossFightManager.OnClanBossDefeated, before the game handles it.
		public static void ClanBossDefeatedPrefix(ClanBossFightManager __instance) {
			try {
				var party = new List<string>();
				var entries = __instance.InstantiatedPlayerEntries;
				if (entries != null)
					foreach (var entry in entries) {
						var name = entry.Value != null ? entry.Value.Username : null;
						if (!string.IsNullOrEmpty(name) && !party.Contains(name)) party.Add(name);
					}
				_clanBossParty = party;
			} catch (Exception e) {
				IdleLog.Error("Boss drops: couldn't read the clan boss party.", e);
			}
		}

		public static void ClanBossDefeatedPostfix(ClanBossDefeatedMessage __0) {
			try {
				if (__0 == null) return;
				var loot = new List<Loot>();
				var list = __0.Loot;
				if (list != null)
					for (var i = 0; i < list.Count; i++) {
						var entry = list[i];
						if (entry == null) continue;
						loot.Add(new Loot {
							Player = entry.Username, ItemId = entry.ItemId, Amount = entry.ItemAmount, ToClan = entry.ToClanCollection
						});
					}
				var party = new List<string>(_clanBossParty);
				foreach (var entry in loot)
					if (!string.IsNullOrEmpty(entry.Player) && !party.Contains(entry.Player)) party.Add(entry.Player);
				Report("clan-boss", Spaced(__0.BossType.ToString()), party, loot);
			} catch (Exception e) {
				IdleLog.Error("Boss drops: couldn't record the clan boss kill.", e);
			}
		}

		// CombatTeam.AddLootedItem(username, item, amount): a member of our party got loot.
		public static void TeamLootPostfix(CombatTeam __instance, string __0, Item __1, int __2) {
			try {
				if (__instance == null || __1 == null) return;
				var task = __instance.Task;
				if (task == null || !task.IsBoss || task.IsClanBoss) return;
				Single(task, __0, __1.ItemId, __2, Members(__instance));
			} catch (Exception e) {
				IdleLog.Error("Boss drops: couldn't record party loot.", e);
			}
		}

		// CombatLootManager.AddLoot(itemId, amount, task): we got loot.
		public static void OwnLootPostfix(CombatLootManager __instance, int __0, int __1, JobTask __2) {
			try {
				if (__2 == null || !__2.IsBoss || __2.IsClanBoss) return;
				var me = global::Player.PlayerData.Instance != null ? global::Player.PlayerData.Instance.Username : "Unknown";
				List<string> party = null;
				var team = __instance != null && __instance._teamManager != null ? __instance._teamManager.Team : null;
				if (team != null) party = Members(team);
				if (party == null || party.Count == 0) party = new List<string> { me };
				Single(__2, me, __0, __1, party);
			} catch (Exception e) {
				IdleLog.Error("Boss drops: couldn't record loot.", e);
			}
		}

		#endregion

		private static List<string> Members(CombatTeam team) {
			var result = new List<string>();
			var members = team.Members;
			if (members == null) return result;
			for (var i = 0; i < members.Count; i++) {
				var name = members[i] != null ? members[i].Username : null;
				if (!string.IsNullOrEmpty(name) && !result.Contains(name)) result.Add(name);
			}
			return result;
		}

		private static void Single(JobTask task, string player, int itemId, int amount, List<string> party) {
			var now = Time.unscaledTime;
			var key = (player ?? "").ToLowerInvariant() + "|" + itemId + "|" + amount;
			if (Recent.TryGetValue(key, out var seen) && now - seen < 1.5f) return;
			if (Recent.Count > 200) Recent.Clear();
			Recent[key] = now;

			if (!string.IsNullOrEmpty(player) && !party.Exists(p => string.Equals(p, player, StringComparison.OrdinalIgnoreCase)))
				party.Add(player);
			Report(party.Count > 1 ? "group-boss" : "solo-boss", Spaced(task.Name),
				party, new List<Loot> { new Loot { Player = player, ItemId = itemId, Amount = amount } });
		}

		private static void Report(string source, string boss, List<string> party, List<Loot> loot) {
			var names = new Dictionary<int, string>();
			foreach (var entry in loot)
				if (!names.ContainsKey(entry.ItemId)) names[entry.ItemId] = ItemName(entry.ItemId);

			// Every window lists the fighters in its own order.
			party.Sort(StringComparer.OrdinalIgnoreCase);

			if (ModSettings.Hooks.BossDropLog.Value) {
				// Another game window in the same fight would write the same lines.
				var description = new StringBuilder("file,").Append(source).Append(',').Append(boss).Append(',')
					.Append(string.Join(",", party));
				foreach (var entry in loot)
					description.Append(',').Append(entry.Player).Append('=').Append(entry.ItemId).Append('x').Append(entry.Amount);
				if (ReportOnce.Claim(description.ToString())) WriteLog(source, boss, party, loot, names);
			}
			if (!WebhookSender.Enabled(WebhookKind.BossDrops)) return;
			// Our own solo kills would be a constant stream, they stay in the file.
			if (source == "solo-boss" && !ModSettings.Hooks.BossDropsSolo.Value) return;

			var text = new StringBuilder();
			text.Append("**").Append(boss).Append("**");
			text.Append(source == "clan-boss" ? " (clan boss) defeated" : " dropped loot");
			text.Append(" - in the fight: ").Append(string.Join(", ", party));
			foreach (var entry in loot) {
				text.Append('\n').Append("- ").Append(entry.Player).Append(": ")
					.Append(entry.Amount.ToString("N0", CultureInfo.InvariantCulture)).Append("x ").Append(names[entry.ItemId]);
				if (entry.ToClan) text.Append(" (to the clan)");
			}
			if (loot.Count == 0) text.Append("\n- no loot");

			var extra = new StringBuilder("\"party\":[");
			for (var i = 0; i < party.Count; i++) extra.Append(i > 0 ? "," : "").Append(Json.Quote(party[i]));
			extra.Append("],\"loot\":[");
			for (var i = 0; i < loot.Count; i++) {
				var entry = loot[i];
				extra.Append(i > 0 ? "," : "").Append("{\"username\":").Append(Json.Quote(entry.Player))
					.Append(",\"item_id\":").Append(entry.ItemId.ToString(CultureInfo.InvariantCulture))
					.Append(",\"item_name\":").Append(Json.Quote(names[entry.ItemId]))
					.Append(",\"amount\":").Append(entry.Amount.ToString(CultureInfo.InvariantCulture))
					.Append(",\"to_clan\":").Append(entry.ToClan ? "true" : "false").Append('}');
			}
			extra.Append(']');

			WebhookSender.Send(WebhookKind.BossDrops, "/boss/drop", new List<KeyValuePair<string, string>> {
				new KeyValuePair<string, string>("action", "boss-drop"),
				new KeyValuePair<string, string>("source", source),
				new KeyValuePair<string, string>("boss", boss)
			}, text.ToString(), extra.ToString());
		}

		private static void WriteLog(string source, string boss, List<string> party, List<Loot> loot,
			Dictionary<int, string> names) {
			try {
				var lines = new StringBuilder();
				if (!File.Exists(LogFile)) lines.AppendLine("time_utc,kind,boss,player,item,amount,to_clan,in_the_fight");
				var time = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
				var fighters = string.Join("; ", party);
				foreach (var entry in loot)
					lines.Append(time).Append(',').Append(source).Append(',').Append(Csv(boss)).Append(',')
						.Append(Csv(entry.Player)).Append(',').Append(Csv(names[entry.ItemId])).Append(',')
						.Append(entry.Amount.ToString(CultureInfo.InvariantCulture)).Append(',')
						.Append(entry.ToClan ? "yes" : "no").Append(',').Append(Csv(fighters)).AppendLine();
				if (loot.Count == 0)
					lines.Append(time).Append(',').Append(source).Append(',').Append(Csv(boss)).Append(",,,0,no,")
						.Append(Csv(fighters)).AppendLine();

				// Several game windows may write to this file.
				using (var file = new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
				using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
					writer.Write(lines.ToString());
			} catch (Exception e) {
				IdleLog.Warn("Boss drops: couldn't write boss-drops.csv: " + e.Message);
			}
		}

		private static string Csv(string value) {
			value = value ?? "";
			// A leading = + - @ would be run as a formula by spreadsheet programs.
			if (value.Length > 0 && "=+-@".IndexOf(value[0]) >= 0) value = "'" + value;
			if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
			return "\"" + value.Replace("\"", "\"\"") + "\"";
		}

		public static string ItemName(int itemId) {
			try {
				if (ItemDatabase.ItemList.TryGetValue(itemId, out var item) && item != null) {
					var name = item.IdlePlus_GetLocalizedEnglishName();
					if (!string.IsNullOrEmpty(name)) return name;
				}
			} catch { /* fall through */ }
			return "item " + itemId;
		}

		// "OtherWorldlyGolem" / "other_worldly_golem" -> "Other Worldly Golem"
		public static string Spaced(string name) {
			if (string.IsNullOrEmpty(name)) return "Unknown";
			var result = new StringBuilder();
			var upperNext = true;
			for (var i = 0; i < name.Length; i++) {
				var c = name[i];
				if (c == '_' || c == ' ') { if (result.Length > 0) result.Append(' '); upperNext = true; continue; }
				if (i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1])) result.Append(' ');
				result.Append(upperNext ? char.ToUpperInvariant(c) : c);
				upperNext = false;
			}
			return result.ToString().Replace("  ", " ").Trim();
		}
	}
}
