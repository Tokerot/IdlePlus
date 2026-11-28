using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Combat;
using Databases;
using Guilds.ClanBossCanvas;
using HarmonyLib;
using IdleMMOServer.Scripts.Shared.Combat;
using IdleMMOServer.Scripts.Shared.Tasks;
using IdlePlus.Utilities;
using Network;
using Tasks;
using UnityEngine;

namespace IdlePlus.Webhooks {

	// Third batch: clan parties and chat, combat, the task queue, the market
	// and things other players send you.
	public static partial class WebhookPatches {

		private static readonly Dictionary<string, string> OfferSides = new Dictionary<string, string>();
		private static float _lastDisconnect = -100f;

		private static void ApplyExtra(Harmony harmony) {
			// Clan parties.
			Add(harmony, typeof(ClanBossFightManager), "OnReceivedInvitationToClanBossParty", nameof(BossPartyCalled));
			Add(harmony, typeof(ClanBossFightManager), "StartFight", nameof(BossFightStarted));
			Add(harmony, typeof(ClanBossFightManager), "OnJoinClanBossFightMidRun", typeof(WebhookPatches),
				nameof(BossFightJoinedDone), nameof(BossFightJoining));
			Add(harmony, typeof(ClanBossFightManager), "OnPlayerJoinedClanBossFightMidRun", nameof(BossFightOtherJoined));
			Add(harmony, typeof(ClanBossFightManager), "OnPlayerLeftParty", nameof(BossFightLeft));
			// Not ClanBossFightManager.OnPlayerDied: hooking that made the game close at startup.
			Add(harmony, typeof(ClanBossFightPlayerEntry), "SetDeadState", nameof(BossFightPlayerDeadState));
			// Not PlayerHealth.HandleDeath: hooking that made the game close at startup.
			Add(harmony, typeof(global::Guilds.GuildPage), "OnClanMemberClaimedItems", nameof(MemberItemsClaimed));

			// Chat.
			Add(harmony, typeof(global::ChatboxLogic.ChatboxManager), "OnReceiveChatboxMessage", nameof(ChatReceived));
			Add(harmony, typeof(global::ChatboxLogic.ChatboxManager), "OnReceivePrivateMessage", nameof(PrivateMessageReceived));

			// Combat.
			Add(harmony, typeof(CombatEventRouter), "OnEndCombat", nameof(CombatEnded));
			Add(harmony, typeof(CombatEventRouter), "OnRaidStarted", nameof(RaidStarted));
			Add(harmony, typeof(global::Player.PlayerRaiding), "EndAfkRaid", nameof(AfkRaidEnded));
			Add(harmony, typeof(CombatLootManager), "AddLoot", nameof(RareLoot));
			Add(harmony, typeof(global::Player.PlayerExterminating), "CompleteAssignment", nameof(ExterminatingCompleted));

			// Task queue and connection.
			Add(harmony, typeof(global::Player.PlayerTaskQueue), "ShowNotices", nameof(QueueNotice));
			Add(harmony, typeof(global::Minigames.MinigameManager), "OnDisconnected", nameof(Disconnected));

			// Market.
			Add(harmony, typeof(global::PlayerMarket.PlayerMarketPage), "OnSellOfferConfirmationReceived", nameof(SellOfferCreated));
			Add(harmony, typeof(global::PlayerMarket.PlayerMarketPage), "OnBuyOfferConfirmationReceived", nameof(BuyOfferCreated));

			// Things other players send you.
			Add(harmony, typeof(GroupInvitationManager), "OnReceiveGroupCombatInvitation", nameof(CombatInvitation));
			Add(harmony, typeof(global::Raids.RaidInvitationManager), "OnPlayerInvitedToRaids", nameof(RaidInvitation));
			Add(harmony, typeof(global::Guilds.GuildListener), "OnInvitationReceived", nameof(ClanInvitation));
			Add(harmony, typeof(global::FriendsManager), "OnFriendRequestReceived", nameof(FriendRequest));
			Add(harmony, typeof(global::FriendsManager), "OnFriendshipUpdated", nameof(FriendshipUpdated));
			Add(harmony, typeof(global::Groups.GroupApplicationManager), "OnRaidLobbyApplicationReceived", nameof(RaidApplication));
			Add(harmony, typeof(global::Groups.GroupApplicationManager), "OnReceiveApplicationToCombatLobby", nameof(CombatApplication));
			Add(harmony, typeof(global::Profile.ProfilePanel), "OnReceivedNotification", nameof(Notification));
		}

		private static string Items(Il2CppSystem.Collections.Generic.Dictionary<int, int> items, out string json) {
			var text = new StringBuilder();
			var data = new StringBuilder("{");
			if (items != null)
				foreach (var entry in items) {
					if (data.Length > 1) { data.Append(','); text.Append(", "); }
					data.Append('"').Append(N(entry.Key)).Append("\":").Append(N(entry.Value));
					text.Append(entry.Value.ToString("N0", CultureInfo.InvariantCulture)).Append("x ").Append(BossDrops.ItemName(entry.Key));
				}
			json = data.Append('}').ToString();
			return text.Length > 0 ? text.ToString() : "nothing";
		}

		#region Clan parties

		public static void BossPartyCalled(InviteClanToBossFightMessage __0) {
			if (__0 == null) return;
			var boss = __0.BossType.ToString();
			Report(WebhookKind.ClanParties, "/clan", "clan-boss-party-called",
				$"{__0.Username} is gathering a party for the clan boss **{BossDrops.Spaced(boss)}**.",
				"username", __0.Username, "boss_type", boss);
		}

		// We joined a fight that was already going. The game then sets the fight
		// up the same way as a new one, which must not be reported as a start.
		private static bool _joiningBossFight;

		public static void BossFightJoining(JoinClanBossFightMidRunMessage __0) {
			_joiningBossFight = true;
			try {
				if (__0 != null) BossFightJoined(Me(), __0.BossType.ToString());
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan boss join report failed.", e);
			}
		}

		public static void BossFightJoinedDone() => _joiningBossFight = false;

		// Someone else joined the fight we are in.
		public static void BossFightOtherJoined(ClanBossFightManager __instance, PlayerJoinedClanBossFightMidRunMessage __0) {
			try {
				var player = __0 != null && __0.NewPlayer != null ? __0.NewPlayer.Username : null;
				if (string.IsNullOrEmpty(player)) return;
				var info = __instance != null ? __instance.ActiveBossInfo : null;
				BossFightJoined(player, info != null ? info.BossType.ToString() : "None");
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan boss join report failed.", e);
			}
		}

		private static void BossFightJoined(string player, string boss) {
			Report(WebhookKind.ClanParties, "/clan", "clan-boss-fight-joined",
				$"{player} joined the clan boss **{BossDrops.Spaced(boss)}** fight already under way.",
				"username", player, "boss_type", boss);
		}

		public static void BossFightStarted(StartClanBossFightMessage __0) {
			try {
				if (_joiningBossFight) return;
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.ClanParties)) return;
				var names = new List<string>();
				var players = __0.ParticipatingPlayers;
				if (players != null)
					for (var i = 0; i < players.Count; i++)
						if (players[i] != null && !string.IsNullOrEmpty(players[i].Username)) names.Add(players[i].Username);
				var boss = __0.BossType.ToString();
				Report(WebhookKind.ClanParties, "/clan", "clan-boss-fight-started",
					$"Clan boss **{BossDrops.Spaced(boss)}** fight started with {string.Join(", ", names)}.",
					"boss_type", boss, "players", string.Join(",", names));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan boss start report failed.", e);
			}
		}

		public static void BossFightLeft(LeaveClanBossFightMessage __0) {
			if (__0 == null || __0.LeaveReason != ClanBossLeaveReason.DefeatedByBoss) return;
			PlayerDied(__0.Username);
		}

		// ClanBossFightPlayerEntry.SetDeadState(state): a party member's panel in
		// the clan boss fight was marked dead (or alive again).
		public static void BossFightPlayerDeadState(ClanBossFightPlayerEntry __instance, bool __0) {
			try {
				if (!__0 || __instance == null) return;
				PlayerDied(__instance.Username);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan boss death report failed.", e);
			}
		}

		private static ClanBossFightManager _bossFight;
		private static readonly Dictionary<string, float> RecentDeaths = new Dictionary<string, float>();

		private static string BossType() {
			try {
				if (_bossFight == null)
					foreach (var manager in Resources.FindObjectsOfTypeAll<ClanBossFightManager>()) {
						if (manager == null || !manager.gameObject.scene.IsValid()) continue;
						_bossFight = manager;
						break;
					}
				if (_bossFight == null || !_bossFight.IsActive) return null;
				var info = _bossFight.ActiveBossInfo;
				return info != null ? info.BossType.ToString() : null;
			} catch { return null; }
		}

		/// <summary>
		/// The game tells us about a death in several ways (our own health, the
		/// end of combat, the clan boss fight). Whichever arrives first reports
		/// it; they all describe it the same way, so other game windows that
		/// see the same death recognise it too.
		/// </summary>
		private static void PlayerDied(string player) {
			try {
				if (string.IsNullOrEmpty(player) || player == "Unknown") return;
				if (string.Equals(player, Me(), StringComparison.OrdinalIgnoreCase)) global::IdlePlus.Tabs.WindowTabs.NeedAttention();
				var now = Time.unscaledTime;
				var key = player.ToLowerInvariant();
				if (RecentDeaths.TryGetValue(key, out var last) && now - last < 8f) return;
				if (RecentDeaths.Count > 100) RecentDeaths.Clear();
				RecentDeaths[key] = now;

				var boss = BossType();
				// Clan boss deaths also count as clan boss party news.
				var kind = WebhookSender.Enabled(WebhookKind.Combat) || boss == null ? WebhookKind.Combat : WebhookKind.ClanParties;
				if (boss != null)
					Report(kind, "/combat", "player-died", $"{player} was defeated by the clan boss **{BossDrops.Spaced(boss)}**.",
						"username", player, "where", "clan-boss", "boss_type", boss);
				else
					Report(kind, "/combat", "player-died", $"{player} died in combat.", "username", player, "where", "combat");
			} catch (Exception e) {
				IdleLog.Error("Webhooks: death report failed.", e);
			}
		}

		public static void MemberItemsClaimed(ClaimClanMemberItemsMessage __0) {
			if (!On || __0 == null) return;
			var text = Items(__0.ClaimableMemberItems, out var json);
			Clan("member-items-claimed", $"{__0.Username}'s items were claimed for the clan: {text}.",
				"items", json, "username", __0.Username);
		}

		#endregion

		#region Chat

		public static void ChatReceived(global::Networking.Chat.ChatboxMessage __0) {
			try {
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.ClanChat)) return;
				// Only the clan's own channel, never the public ones.
				if (__0.ChannelId != (byte)global::ChatboxLogic.ChannelId.clan_private) return;
				if (string.IsNullOrEmpty(__0.Message)) return;
				// At login the game is handed the recent messages again.
				if (IsOldChatMessage(__0.Timestamp.Ticks)) return;
				Report(WebhookKind.ClanChat, "/chat/clan", "clan-chat-message", $"**{__0.Sender}**: {__0.Message}",
					"username", __0.Sender, "message", __0.Message);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: clan chat report failed.", e);
			}
		}

		private static bool IsOldChatMessage(long ticks) {
			var sinceLogin = OwnSession.SecondsSinceLogin;
			// No usable time on the message: only trust it once login has settled.
			if (ticks < new DateTime(2020, 1, 1).Ticks) return sinceLogin < 15f;
			// The time may be in UTC or in local time, take whichever is closest to now.
			var utc = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
			var local = (DateTime.Now.Ticks - ticks) / (double)TimeSpan.TicksPerSecond;
			var age = Math.Abs(utc) <= Math.Abs(local) ? utc : local;
			if (age > 120) return true;
			return sinceLogin < 20f && age > 5;
		}

		public static void PrivateMessageReceived(global::Networking.Chat.ChatboxPrivateMessage __0) {
			try {
				if (__0 == null || __0.EchoToSender || !WebhookSender.Enabled(WebhookKind.PrivateMessages)) return;
				if (string.Equals(__0.SendingPlayer, Me(), StringComparison.OrdinalIgnoreCase)) return;
				Report(WebhookKind.PrivateMessages, "/chat/private", "private-message-received",
					$"Private message from **{__0.SendingPlayer}**: {__0.Message}",
					"username", __0.SendingPlayer, "message", __0.Message);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: private message report failed.", e);
			}
		}

		#endregion

		#region Combat

		public static void CombatEnded(EndCombatMessage __0) {
			try {
				if (__0 == null) return;
				var who = string.IsNullOrEmpty(__0.Username) ? Me() : __0.Username;
				if (__0.Reason == CombatEndReason.Death) { PlayerDied(who); return; }
				if (__0.Reason != CombatEndReason.KillGoalReached) return;
				Report(WebhookKind.Combat, "/combat", "kill-goal-reached", $"{who} reached the kill goal, combat ended.",
					"username", who, "continuing", __0.IsContinuing ? "true" : "false");
			} catch (Exception e) {
				IdleLog.Error("Webhooks: combat report failed.", e);
			}
		}

		public static void RaidStarted(StartRaidMessage __0) {
			if (__0 == null) return;
			var raid = __0.RaidType.ToString();
			Report(WebhookKind.Combat, "/combat", "raid-started", $"{Me()} started the raid **{BossDrops.Spaced(raid)}**.",
				"username", Me(), "raid", raid);
		}

		public static void AfkRaidEnded(EndAFKRaidMessage __0) {
			try {
				var info = __0 != null ? __0.RewardInfo : null;
				if (info == null || !WebhookSender.Enabled(WebhookKind.BossDrops)) return;
				var text = Items(info.ItemRewards, out var json);
				var time = TimeSpan.FromMilliseconds(info.DurationMs);
				Report(WebhookKind.BossDrops, "/raid/end", "afk-raid-ended",
					$"{Me()}'s AFK raid ended after {info.CompletedRuns} runs ({(int)time.TotalHours}h {time.Minutes}m): {text}.",
					"username", Me(), "completed_runs", N(info.CompletedRuns),
					"duration_ms", ((long)info.DurationMs).ToString(CultureInfo.InvariantCulture), "items", json);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: AFK raid report failed.", e);
			}
		}

		// CombatLootManager.AddLoot(itemId, amount, task): the game's own idea of a rare drop.
		public static void RareLoot(int __0, int __1, JobTask __2) {
			try {
				if (__2 == null || __2.IsBoss || __2.IsClanBoss || !WebhookSender.Enabled(WebhookKind.RareDrops)) return;
				if (!ItemDatabase.ItemList.TryGetValue(__0, out var item) || item == null) return;
				if (!CombatLootManager.IsRareDrop(item, __2)) return;
				string name = BossDrops.ItemName(__0), monster = BossDrops.Spaced(__2.Name);
				Report(WebhookKind.RareDrops, "/combat", "rare-drop",
					$"{Me()} got a rare drop from {monster}: {__1:N0}x **{name}**.",
					"username", Me(), "monster", monster, "item_id", N(__0), "item_name", name, "amount", N(__1));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: rare drop report failed.", e);
			}
		}

		public static void ExterminatingCompleted(CompleteExterminatingAssignmentMessage __0) {
			if (__0 == null) return;
			var monster = BossDrops.Spaced(__0.MonsterName);
			Report(WebhookKind.Quests, "/player", "exterminating-assignment-completed",
				$"{Me()} completed the exterminating assignment {monster} for {__0.AwardedPoints:N0} points.",
				"username", Me(), "monster", monster, "points", N(__0.AwardedPoints));
		}

		#endregion

		#region Task queue and connection

		public static void QueueNotice(TaskQueueStateMessage __0) {
			try {
				if (__0 == null) return;
				var notice = (TaskQueueNotice)__0.Notice;
				// Mark this window's tab, whether or not webhooks are used.
				if (__0.QueueFinished || notice == TaskQueueNotice.Died || notice == TaskQueueNotice.PausedIdle ||
				    notice == TaskQueueNotice.Paused || notice == TaskQueueNotice.StartFailed)
					global::IdlePlus.Tabs.WindowTabs.NeedAttention();
				if (!WebhookSender.Enabled(WebhookKind.Tasks)) return;
				string text = null;
				if (__0.QueueFinished) text = $"{Me()}'s task queue finished.";
				else if (notice == TaskQueueNotice.Died) text = $"{Me()} died, the task queue stopped.";
				else if (notice == TaskQueueNotice.PausedIdle) text = $"{Me()}'s task queue paused, the character is idle.";
				else if (notice == TaskQueueNotice.Paused) text = $"{Me()}'s task queue paused.";
				else if (notice == TaskQueueNotice.PausedBackupStarted || notice == TaskQueueNotice.BackupStarted)
					text = $"{Me()}'s task queue couldn't continue, the backup task started.";
				else if (notice == TaskQueueNotice.StartFailed) text = $"{Me()}'s task queue couldn't start its next task.";
				if (text == null) return;
				Report(WebhookKind.Tasks, "/player", "task-queue", text,
					"username", Me(), "notice", notice.ToString(), "queue_finished", __0.QueueFinished ? "true" : "false",
					"task_type", N(__0.NoticeTaskType), "task_id", N(__0.NoticeTaskId), "reason", N(__0.NoticeReason),
					"skipped_steps", N(__0.SkippedSteps));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: task queue report failed.", e);
			}
		}

		public static void Disconnected(string __0) {
			if (Time.unscaledTime - _lastDisconnect < 30f) return;
			_lastDisconnect = Time.unscaledTime;
			Report(WebhookKind.Tasks, "/player", "disconnected",
				$"{Me()} was disconnected from the game" + (string.IsNullOrEmpty(__0) ? "." : $": {__0}"),
				"username", Me(), "reason", __0);
		}

		#endregion

		#region Market

		public static void SellOfferCreated(SellOfferCreatedConfirmationMessage __0) => OfferCreated(__0?.MarketOffer, "sell");
		public static void BuyOfferCreated(BuyOfferCreatedConfirmationMessage __0) => OfferCreated(__0?.MarketOffer, "buy");

		private static void OfferCreated(MarketOfferNetwork offer, string side) {
			try {
				if (offer == null) return;
				if (!string.IsNullOrEmpty(offer.Id)) {
					if (OfferSides.Count > 500) OfferSides.Clear();
					OfferSides[offer.Id] = side;
				}
				if (!WebhookSender.Enabled(WebhookKind.Market)) return;
				var name = BossDrops.ItemName(offer.ItemId);
				Report(WebhookKind.Market, "/player", "market-offer-created",
					$"{Me()} posted a {side} offer: {offer.OriginalFullAmount:N0}x {name} at {offer.Price:N0} gold each.",
					"username", Me(), "side", side, "item_id", N(offer.ItemId), "item_name", name,
					"amount", N(offer.OriginalFullAmount), "price", N(offer.Price));
			} catch (Exception e) {
				IdleLog.Error("Webhooks: market offer report failed.", e);
			}
		}

		// "buy", "sell", or "" when the offer was posted before this session.
		private static string OfferSide(string id) =>
			!string.IsNullOrEmpty(id) && OfferSides.TryGetValue(id, out var side) ? side : "";

		#endregion

		#region Things other players send you

		private static void Invite(string action, string text, params string[] pairs) =>
			Report(WebhookKind.Invitations, "/social", action, text, pairs);

		public static void CombatInvitation(ReceiveCombatTeamInvitationMessage __0) {
			if (__0 == null) return;
			Invite("combat-invitation", $"{__0.FromUsername} invited {Me()} to a combat party.",
				"from", __0.FromUsername, "task_id", N(__0.TaskId));
		}

		public static void RaidInvitation(InvitePlayerToRaidsMessage __0) {
			if (__0 == null) return;
			var raid = __0.RaidType.ToString();
			Invite("raid-invitation", $"{__0.Username} invited {Me()} to the raid {BossDrops.Spaced(raid)}.",
				"from", __0.Username, "raid", raid);
		}

		public static void ClanInvitation(ReceiveGuildInviteMessage __0) {
			if (__0 == null) return;
			var clan = string.IsNullOrEmpty(__0.GuildDisplayName) ? __0.GuildName : __0.GuildDisplayName;
			Invite("clan-invitation", $"{__0.PlayerInviting} invited {Me()} to the clan {clan}.",
				"from", __0.PlayerInviting, "clan", clan);
		}

		public static void FriendRequest(ReceiveFriendRequestMessage __0) {
			if (__0 == null) return;
			Invite("friend-request", $"{__0.FromUsername} (total level {__0.TotalLevel}) sent {Me()} a friend request.",
				"from", __0.FromUsername, "total_level", N(__0.TotalLevel));
		}

		public static void FriendshipUpdated(FriendshipUpdatedMessage __0) {
			if (__0 == null) return;
			Invite(__0.NowFriends ? "friend-added" : "friend-removed",
				__0.NowFriends ? $"{Me()} and {__0.OtherUsername} are now friends." : $"{Me()} and {__0.OtherUsername} are no longer friends.",
				"username", __0.OtherUsername);
		}

		public static void RaidApplication(RaidLobbyApplicationReceivedMessage __0) {
			if (__0 == null) return;
			Invite("raid-lobby-application", $"{__0.ApplicantUsername} asked to join {Me()}'s raid lobby.",
				"from", __0.ApplicantUsername);
		}

		public static void CombatApplication(ReceiveApplicationToCombatLobbyMessage __0) {
			if (__0 == null) return;
			Invite("combat-lobby-application", $"{__0.Applicant} asked to join {Me()}'s combat party.", "from", __0.Applicant);
		}

		public static void Notification(PlayerNotificationMessage __0) {
			try {
				if (__0 == null || !WebhookSender.Enabled(WebhookKind.Invitations)) return;
				var items = __0.ReceivedItems;
				if (items == null || items.Count == 0) return;
				var text = Items(items, out var json);
				Invite("items-received", $"{__0.SenderUsername} sent {Me()} {text}.", "from", __0.SenderUsername, "items", json);
			} catch (Exception e) {
				IdleLog.Error("Webhooks: notification report failed.", e);
			}
		}

		#endregion
	}
}
