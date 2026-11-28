using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Combat;
using Guilds;
using Guilds.ClanBossCanvas;
using HarmonyLib;
using IdlePlus.Utilities;
using Minigames;
using Network;

namespace IdlePlus.Webhooks {

	/// <summary>
	/// Listens to what the game is told by the server and turns it into
	/// reports. Each hook is added on its own, so a game update that renames
	/// one thing only loses that one report.
	/// </summary>
	public static partial class WebhookPatches {

		private static string _lastEvent = "None";

		public static void Apply(Harmony harmony) {
			// Boss drops.
			Add(harmony, typeof(ClanBossFightManager), "OnClanBossDefeated", typeof(BossDrops),
				nameof(BossDrops.ClanBossDefeatedPostfix), nameof(BossDrops.ClanBossDefeatedPrefix));
			Add(harmony, typeof(CombatTeam), "AddLootedItem", typeof(BossDrops), nameof(BossDrops.TeamLootPostfix));
			Add(harmony, typeof(CombatLootManager), "AddLoot", typeof(BossDrops), nameof(BossDrops.OwnLootPostfix));

			// Clan actions, as in the original mod.
			var listener = typeof(GuildListener);
			Add(harmony, listener, "OnGuildMemberLoggedIn", nameof(MemberLoggedIn));
			Add(harmony, listener, "OnGuildMemberLoggedOut", nameof(MemberLoggedOut));
			Add(harmony, listener, "OnPlayerLeftGuild", nameof(MemberLeft));
			Add(harmony, listener, "OnGuildMemberKicked", nameof(MemberKicked));
			Add(harmony, listener, "OnGuildMemberPromoted", nameof(MemberPromoted));
			Add(harmony, listener, "OnGuildMemberDemoted", nameof(MemberDemoted));
			// The server doesn't tell us about rank changes we make ourselves.
			Add(harmony, typeof(GuildManager), "OnPromoteButtonPressed", typeof(WebhookPatches),
				nameof(OwnPromotion), nameof(RankBefore));
			Add(harmony, typeof(GuildManager), "OnDemoteButtonPressed", typeof(WebhookPatches),
				nameof(OwnDemotion), nameof(RankBefore));
			Add(harmony, listener, "OnItemSentToVault", nameof(ItemSentToVault));
			Add(harmony, listener, "OnItemsSentToVault", nameof(ItemsSentToVault));
			Add(harmony, listener, "OnItemWithdrawnFromVault", nameof(ItemWithdrawnFromVault));
			Add(harmony, listener, "OnItemsWithdrawnFromVault", nameof(ItemsWithdrawnFromVault));
			Add(harmony, listener, "OnGuildHousePurchased", nameof(HousePurchased));
			Add(harmony, listener, "OnUpgradePurchased", nameof(UpgradePurchased));
			Add(harmony, listener, "OnClanBossModifierPurchased", nameof(BossModifierPurchased));
			Add(harmony, listener, "OnSkillingTicketReceived", nameof(SkillingTicketReceived));

			// Clan events.
			Add(harmony, typeof(MinigameManager), "StartGame", nameof(EventStarted));
			Add(harmony, typeof(MinigameManager), "EndMinigame", typeof(WebhookPatches), nameof(EventEnded), nameof(EventEnding));

			ApplyMore(harmony);
			ApplyExtra(harmony);
		}

		private static void Add(Harmony harmony, Type type, string method, string postfix) =>
			Add(harmony, type, method, typeof(WebhookPatches), postfix);

		private static void Add(Harmony harmony, Type type, string method, Type owner, string postfix, string prefix = null) {
			try {
				var target = AccessTools.Method(type, method);
				if (target == null) {
					IdleLog.Warn($"Webhooks: the game no longer has {type.Name}.{method}, that report is off.");
					return;
				}
				harmony.Patch(target,
					prefix: prefix != null ? new HarmonyMethod(AccessTools.Method(owner, prefix)) : null,
					postfix: new HarmonyMethod(AccessTools.Method(owner, postfix)));
			} catch (Exception e) {
				IdleLog.Error($"Webhooks: couldn't listen to {type.Name}.{method}, that report is off.", e);
			}
		}

		#region Clan actions

		private static void Clan(string action, string text, params string[] pairs) {
			try {
				if (!WebhookSender.Enabled(WebhookKind.ClanActions)) return;
				var parameters = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("action", action) };
				for (var i = 0; i + 1 < pairs.Length; i += 2)
					parameters.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1] ?? ""));
				WebhookSender.Send(WebhookKind.ClanActions, "/clan", parameters, text);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan report failed (" + action + ").", e);
			}
		}

		private static bool On => WebhookSender.Enabled(WebhookKind.ClanActions);
		private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

		public static void MemberLoggedIn(GuildMemberLoggedInMessage __0) {
			if (__0 == null) return;
			Report(WebhookKind.ClanLogins, "/clan", "member-logged-in", $"{__0.GuildMemberName} logged in.",
				"username", __0.GuildMemberName);
		}

		public static void MemberLoggedOut(GuildMemberLoggedOutMessage __0) {
			if (__0 == null) return;
			Report(WebhookKind.ClanLogins, "/clan", "member-logged-out", $"{__0.GuildMemberName} logged out.",
				"username", __0.GuildMemberName);
		}

		public static void MemberLeft(string __0) {
			if (!On) return;
			Clan("member-left-clan", $"{__0} left the clan.", "username", __0);
		}

		public static void MemberKicked(string __0) {
			if (!On) return;
			Clan("member-kicked", $"{__0} was kicked from the clan.", "username", __0);
		}

		public static void MemberPromoted(GuildMemberPromotedMessage __0) {
			if (!On || __0 == null) return;
			RankChanged(true, __0.PlayerName, __0.NewRank.ToString());
		}

		public static void MemberDemoted(GuildMemberDemotedMessage __0) {
			if (!On || __0 == null) return;
			RankChanged(false, __0.PlayerName, __0.NewRank.ToString());
		}

		private static string _lastRankChange;
		private static float _lastRankChangeTime;

		private static void RankChanged(bool promoted, string player, string rank) {
			// In case the game does tell us about our own change after all.
			var change = (promoted ? "+" : "-") + player + rank;
			var now = UnityEngine.Time.unscaledTime;
			if (change == _lastRankChange && now - _lastRankChangeTime < 3f) return;
			_lastRankChange = change;
			_lastRankChangeTime = now;
			Clan(promoted ? "member-promoted" : "member-demoted",
				$"{player} was {(promoted ? "promoted" : "demoted")} to {rank}.", "new_rank", rank, "username", player);
		}

		// GuildManager.OnPromoteButtonPressed / OnDemoteButtonPressed(username):
		// the rank the member had before we changed it, -1 if unknown.
		public static void RankBefore(string __0, out int __state) {
			__state = -1;
			try {
				var guild = GuildManager.Instance != null ? GuildManager.Instance.OurGuild : null;
				if (guild != null && guild.TryGetMember(__0, out var member) && member != null) __state = (int)member.Rank;
			} catch { /* unknown */ }
		}

		public static void OwnPromotion(string __0, int __state) => OwnRankChange(true, __0, __state);
		public static void OwnDemotion(string __0, int __state) => OwnRankChange(false, __0, __state);

		private static void OwnRankChange(bool promoted, string player, int before) {
			try {
				if (!On || before < 0 || string.IsNullOrEmpty(player)) return;
				var after = before + (promoted ? 1 : -1);
				if (!Enum.IsDefined(typeof(global::IdleMMOServer.Scripts.Shared.Clans.GuildRank), after)) return;
				RankChanged(promoted, player, ((global::IdleMMOServer.Scripts.Shared.Clans.GuildRank)after).ToString());
			} catch (Exception e) {
				IdleLog.Error("Webhooks: rank change report failed.", e);
			}
		}

		public static void ItemSentToVault(SendItemToGuildMessage __0) {
			if (!On || __0 == null) return;
			var name = BossDrops.ItemName(__0.ItemId);
			Clan("items-sent-to-vault", $"{__0.Username} put {__0.ItemAmount:N0}x {name} in the clan vault.",
				"items", "{\"" + N(__0.ItemId) + "\":" + N(__0.ItemAmount) + "}", "username", __0.Username);
		}

		public static void ItemsSentToVault(SendItemsToGuildMessage __0) {
			if (!On || __0 == null) return;
			var json = new StringBuilder("{");
			var text = new StringBuilder();
			var items = __0.Items;
			if (items != null)
				foreach (var entry in items) {
					if (json.Length > 1) { json.Append(','); text.Append(", "); }
					json.Append('"').Append(N(entry.Key)).Append("\":").Append(N(entry.Value));
					text.Append(entry.Value.ToString("N0", CultureInfo.InvariantCulture)).Append("x ").Append(BossDrops.ItemName(entry.Key));
				}
			json.Append('}');
			Clan("items-sent-to-vault", $"{__0.Username} put {text} in the clan vault.",
				"items", json.ToString(), "username", __0.Username);
		}

		public static void ItemWithdrawnFromVault(WithdrawItemFromGuildMessage __0) {
			if (!On || __0 == null) return;
			var name = BossDrops.ItemName(__0.ItemId);
			Clan("item-withdrawn-from-vault", $"{__0.Username} took {__0.ItemAmount:N0}x {name} from the clan vault.",
				"item_id", N(__0.ItemId), "item_name", name, "amount", N(__0.ItemAmount), "username", __0.Username);
		}

		public static void ItemsWithdrawnFromVault(WithdrawMultipleItemsFromGuildMessage __0) {
			if (!On || __0 == null) return;
			var json = new StringBuilder("{");
			var text = new StringBuilder();
			var items = __0.Items;
			if (items != null)
				for (var i = 0; i < items.Count; i++) {
					var entry = items[i];
					if (entry == null) continue;
					var amount = entry.Amount.ToString();
					if (json.Length > 1) { json.Append(','); text.Append(", "); }
					json.Append('"').Append(N(entry.ItemId)).Append("\":").Append(Json.Quote(amount));
					text.Append(amount).Append("x ").Append(BossDrops.ItemName(entry.ItemId));
				}
			json.Append('}');
			Clan("items-withdrawn-from-vault", $"{__0.Username} took {text} from the clan vault.",
				"items", json.ToString(), "username", __0.Username);
		}

		public static void HousePurchased() {
			if (!On) return;
			Clan("clan-house-purchased", "A clan house was purchased.");
		}

		public static void UpgradePurchased(ClanUpgradePurchasedMessage __0) {
			if (!On || __0 == null) return;
			var upgrade = __0.Upgrade.ToString();
			Clan("clan-upgrade-purchased", $"{__0.Username} bought the clan upgrade {BossDrops.Spaced(upgrade)}.",
				"upgrade_type", upgrade, "username", __0.Username);
		}

		public static void BossModifierPurchased(ClanBossPurchaseModifierPurchasedMessage __0) {
			if (!On || __0 == null) return;
			string boss = __0.BossType.ToString(), modifier = __0.ModifierType.ToString();
			Clan("clan-boss-modifier-purchased",
				$"{__0.Username} bought {BossDrops.Spaced(modifier)} tier {__0.NewTier} for {BossDrops.Spaced(boss)}.",
				"boss_type", boss, "modifier_type", modifier, "username", __0.Username, "new_tier", N(__0.NewTier));
		}

		public static void SkillingTicketReceived(ReceiveSkillingTicketMessage __0) {
			if (!On || __0 == null) return;
			var skill = __0.Skill.ToString();
			Clan("skilling-ticket-received", $"{__0.Username} received {__0.Amount}x {skill} skilling ticket.",
				"skill", skill, "amount", N(__0.Amount), "username", __0.Username);
		}

		#endregion

		#region Clan events

		public static void EventStarted(Minigame __0) {
			try {
				if (__0 == null) return;
				var type = __0.EventType.ToString();
				if (type == "None") return;
				_lastEvent = type;
				Event("start", type);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan event report failed.", e);
			}
		}

		// The game also runs its "event ended" code when no event was going on.
		// Before it clears things, note which event (if any) is really ending.
		public static void EventEnding(MinigameManager __instance) {
			try {
				var current = __instance != null ? __instance.CurrentMinigame : null;
				if (current == null) return;
				var type = current.EventType.ToString();
				if (type != "None") _lastEvent = type;
			} catch { /* keep what we knew */ }
		}

		public static void EventEnded() {
			try {
				if (_lastEvent == "None") return;
				Event("stop", _lastEvent);
				_lastEvent = "None";
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan event report failed.", e);
			}
		}

		private static void Event(string action, string type) {
			if (!WebhookSender.Enabled(WebhookKind.ClanEvents)) return;
			WebhookSender.Send(WebhookKind.ClanEvents, "/minigame/" + action + "/" + Uri.EscapeDataString(type),
				new List<KeyValuePair<string, string>> {
					new KeyValuePair<string, string>("action", action),
					new KeyValuePair<string, string>("type", type)
				}, $"Clan event {BossDrops.Spaced(type)} {(action == "start" ? "started" : "ended")}.");
		}

		#endregion
	}
}
