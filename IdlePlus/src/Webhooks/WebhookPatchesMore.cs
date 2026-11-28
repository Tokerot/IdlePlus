using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Guilds;
using HarmonyLib;
using IdlePlus.Utilities;
using Network;
using Scripts.Shared.Data.Content.Skills;
using UnityEngine;

namespace IdlePlus.Webhooks {

	// Reports added after the original mod: the clan ones it had that the game
	// has since moved, raids, milestones and things about your own account.
	public static partial class WebhookPatches {

		private static bool _syncingApplications;
		private static readonly HashSet<string> SeenOffers = new HashSet<string>();
		private static float _firstLevelSeen = -1f;

		private static void ApplyMore(Harmony harmony) {
			// Clan.
			Add(harmony, typeof(GuildApplicationManager), "SyncWithGuildState", typeof(WebhookPatches),
				nameof(ApplicationsSynced), nameof(ApplicationsSyncing));
			Add(harmony, typeof(GuildApplicationManager), "AddOrUpdateApplication", nameof(ApplicationReceived));
			Add(harmony, typeof(global::Guilds.UI.GuildEventsView), "OnPlayerJoinedGuild", nameof(MemberJoined));
			Add(harmony, typeof(GuildListener), "OnGuildLeadershipChanged", nameof(LeadershipClaimed));
			Add(harmony, typeof(GuildListener), "OnLeaderLeftGuild", nameof(LeaderLeft));
			Add(harmony, typeof(GuildListener), "OnClanQuestProgress", nameof(ClanQuestProgressed));

			// Raids.
			Add(harmony, typeof(global::Raids.RaidsBattleManager), "OnRaidEnded", nameof(RaidEnded));

			// Milestones of friends and clan members, as the game announces them.
			Add(harmony, typeof(global::FriendMilestoneNotifier), "Show", nameof(Milestone));

			// Your own account.
			Add(harmony, typeof(global::Platforms.PlayerAchievements), "HandleUnlocked", nameof(AchievementUnlocked));
			Add(harmony, typeof(global::Player.PlayerQuests), "OnQuestCompleted", nameof(QuestCompleted));
			Add(harmony, typeof(global::Player.Skilling.PlayerSkills), "SetLevel", typeof(WebhookPatches),
				nameof(LevelSet), nameof(LevelSetting));
			Add(harmony, typeof(global::PlayerMarket.PlayerMarketPage), "OnOfferUpdated", nameof(OfferUpdated));
		}

		private static void Report(WebhookKind kind, string path, string action, string text, params string[] pairs) {
			try {
				if (!WebhookSender.Enabled(kind)) return;
				var parameters = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("action", action) };
				for (var i = 0; i + 1 < pairs.Length; i += 2)
					parameters.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1] ?? ""));
				WebhookSender.Send(kind, path, parameters, text);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: report failed (" + action + ").", e);
			}
		}

		private static string Me() {
			try { return global::Player.PlayerData.Instance != null ? global::Player.PlayerData.Instance.Username : "Unknown"; }
			catch { return "Unknown"; }
		}

		#region Clan

		// At login the game lists the applications that were already waiting;
		// only ones arriving while playing are reported.
		public static void ApplicationsSyncing() => _syncingApplications = true;
		public static void ApplicationsSynced() => _syncingApplications = false;

		public static void ApplicationReceived(string __0, int __1, string __2) {
			if (_syncingApplications || !On) return;
			var text = $"{__0} (total level {__1}) applied to join the clan.";
			if (!string.IsNullOrWhiteSpace(__2)) text += "\n> " + __2.Replace("\n", " ");
			Clan("application-received", text, "player_applying", __0, "player_total_level", N(__1), "message", __2);
		}

		public static void MemberJoined(PlayerJoinedGuildMessage __0) {
			if (!On || __0 == null) return;
			Clan("member-joined-clan", $"{__0.PlayerJoining} joined the clan.", "username", __0.PlayerJoining);
		}

		public static void LeadershipClaimed(ClaimGuildLeadershipMessage __0) {
			if (!On || __0 == null) return;
			Clan("leader-changed", $"{__0.NewLeader} is now the clan leader.", "new_leader", __0.NewLeader, "reason", "claimed");
		}

		public static void LeaderLeft(GuildLeaderLeftGuildMessage __0) {
			if (!On || __0 == null) return;
			Clan("leader-changed", $"The clan leader left, {__0.NewLeader} is now the leader.",
				"new_leader", __0.NewLeader, "reason", "leader-left");
		}

		// Happens constantly, so it only goes to your own server, not to Discord.
		public static void ClanQuestProgressed(ClanQuestProgressUpdate __0) {
			if (!On || __0 == null) return;
			Clan("clan-quest-progressed", null, "slot", N(__0.Slot), "objective_index", N(__0.ObjectiveIndex),
				"contributed", N(__0.Contributed), "contributor_total", N(__0.ContributorTotal));
		}

		#endregion

		#region Raids

		public static void RaidEnded(RaidEndRunMessage __0) {
			try {
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.BossDrops)) return;
				var raid = BossDrops.Spaced(__0.PvmStatType.ToString());
				var party = new List<string>();
				var text = new StringBuilder();
				var loot = new StringBuilder("\"loot\":[");
				var first = true;
				AddRewards(__0.Rewards, "reward", party, text, loot, ref first);
				AddRewards(__0.ExtraRewards, "extra", party, text, loot, ref first);
				AddRewards(__0.CollectionBoxRewards, "collection-box", party, text, loot, ref first);
				loot.Append(']');

				var time = TimeSpan.FromMilliseconds(__0.TimeTakenMs);
				var duration = (int)time.TotalMinutes + "m " + time.Seconds + "s";
				var header = $"**{raid}** raid ended - wave {__0.Wave}, {duration}, {__0.ParticipantCount} players";
				if (party.Count > 0) header += " - " + string.Join(", ", party);

				var extra = new StringBuilder("\"party\":[");
				for (var i = 0; i < party.Count; i++) extra.Append(i > 0 ? "," : "").Append(Json.Quote(party[i]));
				extra.Append("],").Append(loot);

				WebhookSender.Send(WebhookKind.BossDrops, "/raid/end", new List<KeyValuePair<string, string>> {
					new KeyValuePair<string, string>("action", "raid-ended"),
					new KeyValuePair<string, string>("raid", __0.PvmStatType.ToString()),
					new KeyValuePair<string, string>("wave", N(__0.Wave)),
					new KeyValuePair<string, string>("time_taken_ms", __0.TimeTakenMs.ToString(CultureInfo.InvariantCulture)),
					new KeyValuePair<string, string>("participant_count", N(__0.ParticipantCount))
				}, header + text, extra.ToString());
			} catch (Exception e) {
				IdleLog.Error("Webhooks: raid report failed.", e);
			}
		}

		private static void AddRewards(
			Il2CppSystem.Collections.Generic.Dictionary<string, IdleMMOServer.Scripts.Shared.Data.Items.ItemIdWithCost> rewards,
			string kind, List<string> party, StringBuilder text, StringBuilder json, ref bool first) {
			if (rewards == null) return;
			foreach (var entry in rewards) {
				var player = entry.Key;
				if (!string.IsNullOrEmpty(player) && !party.Contains(player)) party.Add(player);
				var item = entry.Value;
				if (item == null || item.Amount <= 0) continue;
				var name = BossDrops.ItemName(item.Item);
				text.Append("\n- ").Append(player).Append(": ").Append(item.Amount.ToString("N0", CultureInfo.InvariantCulture))
					.Append("x ").Append(name);
				if (kind != "reward") text.Append(" (").Append(kind.Replace('-', ' ')).Append(')');
				json.Append(first ? "" : ",").Append("{\"username\":").Append(Json.Quote(player))
					.Append(",\"item_id\":").Append(N(item.Item)).Append(",\"item_name\":").Append(Json.Quote(name))
					.Append(",\"amount\":").Append(N(item.Amount)).Append(",\"kind\":").Append(Json.Quote(kind)).Append('}');
				first = false;
			}
		}

		#endregion

		#region Milestones

		public static void Milestone(MilestoneNotificationMessage __0) {
			try {
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.Milestones)) return;
				string item = __0.ItemId > 0 ? BossDrops.ItemName(__0.ItemId) : "", text;
				if (__0.Level > 0 && !string.IsNullOrEmpty(__0.Skill))
					text = $"{__0.AchieverUsername} reached level {__0.Level} {BossDrops.Spaced(__0.Skill)}.";
				else if (__0.ItemId > 0)
					text = $"{__0.AchieverUsername} received {(__0.Count > 1 ? __0.Count.ToString("N0", CultureInfo.InvariantCulture) + "x " : "")}{item}" +
					       (string.IsNullOrEmpty(__0.Name) ? "." : $" ({BossDrops.Spaced(__0.Name)}).");
				else if (!string.IsNullOrEmpty(__0.Name))
					text = $"{__0.AchieverUsername}: {BossDrops.Spaced(__0.Name)}" + (__0.Count > 0 ? $" ({__0.Count:N0})." : ".");
				else
					text = $"{__0.AchieverUsername} reached a milestone.";

				Report(WebhookKind.Milestones, "/milestone", "milestone", text,
					"username", __0.AchieverUsername, "type", N(__0.Type), "source", N(__0.Source), "skill", __0.Skill,
					"level", N(__0.Level), "item_id", N(__0.ItemId), "item_name", item, "name", __0.Name,
					"count", N(__0.Count), "game_mode", __0.GameMode, "clan", __0.Clan);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: milestone report failed.", e);
			}
		}

		#endregion

		#region Your own account

		public static void AchievementUnlocked(AchievementUnlockedMessage __0) {
			try {
				// Retroactive ones are handed out in bulk when the game adds achievements.
				if (__0 == null || __0.Retroactive || !WebhookSender.Enabled(WebhookKind.Achievements)) return;
				var name = Localized(__0.NameKey);
				Report(WebhookKind.Achievements, "/player", "achievement-unlocked", $"{Me()} unlocked the achievement {name}.",
					"username", Me(), "achievement_id", N(__0.AchievementId), "name", name, "difficulty", N(__0.Difficulty));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: achievement report failed.", e);
			}
		}

		public static void QuestCompleted(QuestCompletedMessage __0) {
			try {
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.Quests)) return;
				string quest = __0.QuestType.ToString(), period = __0.QuestPeriodType.ToString();
				var readable = BossDrops.Spaced(quest.StartsWith("Quest") ? quest.Substring(5) : quest);
				Report(WebhookKind.Quests, "/player", "quest-completed",
					$"{Me()} completed the {period.ToLowerInvariant()} quest {readable}.",
					"username", Me(), "quest", quest, "period", period);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: quest report failed.", e);
			}
		}

		// PlayerSkills.SetLevel(skill, level): remember the level before the change.
		public static void LevelSetting(global::Player.Skilling.PlayerSkills __instance, Skill __0, out int __state) {
			__state = -1;
			try { __state = __instance.GetLevel(__0); } catch { /* unknown */ }
		}

		public static void LevelSet(Skill __0, int __1, int __state) {
			try {
				// Levels are also set one by one when logging in.
				if (_firstLevelSeen < 0) _firstLevelSeen = Time.unscaledTime;
				if (Time.unscaledTime - _firstLevelSeen < 20f) return;
				if (__state < 1 || __1 != __state + 1 || !WebhookSender.Enabled(WebhookKind.Levels)) return;
				var skill = __0.ToString();
				Report(WebhookKind.Levels, "/player", "level-up", $"{Me()} reached level {__1} {skill}.",
					"username", Me(), "skill", skill, "level", N(__1));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: level report failed.", e);
			}
		}

		public static void OfferUpdated(UpdatePlayerMarketOfferMessage __0) {
			try {
				var offer = __0 != null ? __0.Offer : null;
				if (offer == null || offer.Status != MarketOfferStatus.Completed) return;
				if (!WebhookSender.Enabled(WebhookKind.Market)) return;
				if (!string.IsNullOrEmpty(offer.Id) && !SeenOffers.Add(offer.Id)) return;
				var name = BossDrops.ItemName(offer.ItemId);
				var side = OfferSide(offer.Id);
				Report(WebhookKind.Market, "/player", "market-offer-completed",
					$"{Me()}'s {(side.Length > 0 ? side + " " : "")}offer completed: {offer.OriginalFullAmount:N0}x {name} at {offer.Price:N0} gold each.",
					"username", Me(), "side", side, "item_id", N(offer.ItemId), "item_name", name, "amount", N(offer.OriginalFullAmount),
					"price", N(offer.Price), "total_gold", N(offer.AllGoldProcessedInTrade));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: market offer report failed.", e);
			}
		}

		private static string Localized(string key) {
			if (string.IsNullOrEmpty(key)) return "Unknown";
			try {
				var value = global::LocalizationManager.GetLocalizedValue(key, global::Language.English);
				if (!string.IsNullOrEmpty(value)) return value;
			} catch { /* fall through */ }
			return BossDrops.Spaced(key);
		}

		#endregion
	}
}
