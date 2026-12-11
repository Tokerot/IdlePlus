using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IdlePlus.Settings.Types;
using Path = System.IO.Path;
using IdlePlus.Utilities;
using System.Collections.Generic;

namespace IdlePlus.Settings {
	
	[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
	public static class ModSettings {

		#region Settings

		#region Features

		public static readonly SettingCategory FeaturesCategory = SettingCategory.Create("Features",
			Features.CraftCalculator, Features.MarketOpportunities, Features.QueueTimeEstimate, Features.TotalWealth,
			Features.TotalWealthVendorValue, Features.XpHistory, Features.AccountTabs, Features.AccountTabsOneTaskbarButton, Features.AccountTabsReopen, Features.BirdWatching, Features.Planner, Features.ItemInsight, Features.WikiMode, Features.PriceChart, Features.OfferMarks, Features.BoostInfo, Features.ChatTimes, Features.TwelveHourClock, Features.TopBar, Features.TodoList, Features.QuestBadge, Features.RitualPowerInCombat, Features.MarketRecents, Features.PetInsight, Features.BestLoadouts, Features.BestInSlot, Features.ProfitFinder,
			Features.CheckForUpdates);

		public static class Features {
			public static readonly ToggleSetting CraftCalculator = ToggleSetting.Create(
				"feature_craftCalculator",
				"Craft calculator button ($) on crafting task cards.",
				true
			);

			public static readonly ToggleSetting MarketOpportunities = ToggleSetting.Create(
				"feature_marketOpportunities",
				"Market opportunities button on the player market.",
				true
			);

			public static readonly ToggleSetting QueueTimeEstimate = ToggleSetting.Create(
				"feature_queueTimeEstimate",
				"Estimated total time on the task queue.",
				true
			);

			public static readonly ToggleSetting TotalWealth = ToggleSetting.Create(
				"feature_totalWealth",
				"Total wealth shown when hovering the gold in the inventory.",
				true
			);

			public static readonly ToggleSetting XpHistory = ToggleSetting.Create(
				"feature_xpHistory",
				"Experience gained this session (and last hour / 24 hours on long sessions) when hovering a skill's experience.",
				true
			);

			public static readonly DropdownSetting AccountTabs = DropdownSetting.Create(
				"feature_accountTabs",
				"Account tabs: a strip to switch between your open game windows, add one, or lay them out side by side.",
				1,
				"Off", "On", "Only with 2+ game windows"
			);

			public static readonly ToggleSetting AccountTabsOneTaskbarButton = ToggleSetting.Create(
				"feature_accountTabsOneTaskbarButton",
				"Account tabs: show one taskbar button for all game windows.",
				true
			);

			public static readonly ToggleSetting AccountTabsReopen = ToggleSetting.Create(
				"feature_accountTabsReopen",
				"Account tabs: after closing all windows with the X, open the same windows and layout next time.",
				true
			);

			public static readonly ToggleSetting BestInSlot = ToggleSetting.Create(
				"feature_bestInSlot",
				"Best in slot: a button by your equipment that checks your gear for the task you are doing.",
				true
			);

			public static readonly ToggleSetting BestLoadouts = ToggleSetting.Create(
				"feature_bestLoadouts",
				"Best loadouts: on the combat loadouts popup, show which of your gear is best against each enemy.",
				true
			);

			public static readonly ToggleSetting ItemInsight = ToggleSetting.Create(
				"feature_itemInsight",
				"Item tooltips: where an item comes from, when the shop pays more than buy orders, and your stack's worth. Also warns before selling a loadout item.",
				true
			);

			public static readonly DropdownSetting QuestBadge = DropdownSetting.Create(
				"feature_questBadge",
				"The \"!\" bubble on the Quests button.",
				0,
				"As the game shows it", "Only when a reward can be claimed", "Never"
			);

			public static readonly ToggleSetting BoostInfo = ToggleSetting.Create(
				"feature_boostInfo",
				"Boost info (premium only): an 'i' on skilling tasks showing where the task's boosts come from, as remembered from the last time it ran.",
				true
			);

			public static readonly ToggleSetting TwelveHourClock = ToggleSetting.Create(
				"feature_twelveHourClock",
				"Times: use the 12-hour clock (2:32 PM) instead of the 24-hour clock (14:32) wherever the mod shows a time.",
				false
			);

			public static readonly ToggleSetting ChatTimes = ToggleSetting.Create(
				"feature_chatTimes",
				"Chat: show the time each message was sent, in your own time zone.",
				true
			);

			public static readonly ToggleSetting OfferMarks = ToggleSetting.Create(
				"feature_offerMarks",
				"Market offers: mark each of your offers as the best price, or show the price that now beats it.",
				true
			);

			public static readonly ToggleSetting PriceChart = ToggleSetting.Create(
				"feature_priceChart",
				"Price history: middle click an item and pick Price history for a chart of its market price over a day, a week, a month or a year, and to set a price alert on it.",
				true
			);

			public static readonly ToggleSetting TopBar = ToggleSetting.Create(
				"feature_topBar",
				"Top bar: a thin bar above the game for the account tabs, the to-do list and shortcuts to Idle Plus windows. The game's screen moves down to make room.",
				true
			);

			public static readonly ToggleSetting TodoList = ToggleSetting.Create(
				"feature_todoList",
				"To-do list: a small movable list of notes and items you want. Items tick themselves; ones with a price make a shopping list. Shift + middle click an item to add it.",
				true
			);

			public static readonly DropdownSetting WikiMode = DropdownSetting.Create(
				"feature_wikiMode",
				"Wiki (middle click on an item, enemy, task or skill; or the Wiki button): how a page is shown. The full page is the real wiki, calculators included.",
				0,
				"Simple text", "Full wiki page", "Off"
			);

			public static readonly ToggleSetting PetInsight = ToggleSetting.Create(
				"feature_petInsight",
				"Pets: a table of the pet's rates in its info window, and success chances in the plundering pet's task list.",
				true
			);

			public static readonly ToggleSetting RitualPowerInCombat = ToggleSetting.Create(
				"feature_ritualPowerInCombat",
				"Combat: show the ritual power you have left beside the key counter.",
				true
			);

			public static readonly ToggleSetting MarketRecents = ToggleSetting.Create(
				"feature_marketRecents",
				"Player market: list the items you looked up last under the empty search box.",
				true
			);

			public static readonly ToggleSetting Planner = ToggleSetting.Create(
				"feature_planner",
				"Planner: a window (button above) with the tower's loot values, the upgrades you lack, a raid bag suggestion and your gold and kill tallies.",
				true
			);

			public static readonly ToggleSetting ProfitFinder = ToggleSetting.Create(
				"feature_profitFinder",
				"Find profitable skill: a button on the task queue that ranks skilling tasks by profit at market prices.",
				true
			);

			public static readonly ToggleSetting BirdWatching = ToggleSetting.Create(
				"feature_birdWatching",
				"Bird Watching: a just-for-fun skill that gains experience while you are idle. Only on this computer.",
				true
			);

			public static readonly ToggleSetting CheckForUpdates = ToggleSetting.Create(
				"feature_checkForUpdates",
				"Check for a new version of Idle Plus when the game starts.",
				true
			);

			public static readonly ToggleSetting TotalWealthVendorValue = ToggleSetting.Create(
				"feature_totalWealthVendorValue",
				"If total wealth should use vendor value instead of the market value.",
				false
			);
		}
		#endregion

		#region UI

		public static readonly SettingCategory UICategory = SettingCategory.Create("UI",
			UI.EnhancedInventoryStats, UI.ColorTheme);

		public static class UI {
			public static readonly ToggleSetting EnhancedInventoryStats = ToggleSetting.Create(
				"ui_enhancedInventoryStats", true,
				"Enhanced inventory equipment stats.",
				true
			);

			public static readonly DropdownSetting ColorTheme = DropdownSetting.Create(
				"ui_colorTheme",
				"Colour theme for the interface. Custom uses the colour wheel.",
				0,
				System.Array.ConvertAll(global::IdlePlus.Theme.ThemeManager.Presets, preset => preset.Name)
			);
		}
		#endregion

		#region MarketValue

		public static readonly SettingCategory MarketValueCategory = SettingCategory.Create("Item Value",
			MarketValue.DisplayType, MarketValue.DisplayFormat);

		public static class MarketValue {
			public static readonly DropdownSetting DisplayType = DropdownSetting.Create(
				"marketvalue_display",
				"Which market price total wealth uses.",
				0,
				"Sell then buy", "Buy then sell", "Sell only", "Buy only", "Average"
			);

			public static readonly DropdownSetting DisplayFormat = DropdownSetting.Create(
				"marketvalue_format",
				"Which format to display gold values in.",
				0,
				"Default", "Full", "Thousands", "Millions"
			);
		}
		#endregion

		#region Hooks

		public static readonly SettingCategory HooksCategory = SettingCategory.Create("Webhooks: where to send",
			Hooks.Url, Hooks.Token);

		public static readonly SettingCategory HooksClanCategory = SettingCategory.Create("Webhooks: clan",
			Hooks.ClanActions, Hooks.ClanLogins, Hooks.ClanEvents, Hooks.ClanParties, Hooks.ClanChat);

		public static readonly SettingCategory HooksCombatCategory = SettingCategory.Create("Webhooks: combat and loot",
			Hooks.BossDrops, Hooks.RareDrops, Hooks.Combat, Hooks.BossDropsSolo);

		public static readonly SettingCategory HooksAccountCategory = SettingCategory.Create("Webhooks: your account",
			Hooks.Tasks, Hooks.Levels, Hooks.Achievements, Hooks.Quests, Hooks.Market);

		public static readonly SettingCategory HooksSocialCategory = SettingCategory.Create("Webhooks: other players",
			Hooks.Milestones, Hooks.Invitations, Hooks.PrivateMessages);

		public static readonly SettingCategory BossFileCategory = SettingCategory.Create("Boss drop file",
			Hooks.BossDropLog);

		public static class Hooks {
			public static readonly StringSetting Url = StringSetting.Create(
				"hook_backendUrl",
				"Webhook address (Discord webhook or your own server)",
				"",
				@"^https?:\/\/\S{4,}$",
				"It must start with http:// or https://"
			);

			public static readonly StringSetting Token = StringSetting.Create(
				"hook_backendBarrer",
				"Token for your own server (not used for Discord)",
				"",
				@"^[A-Za-z0-9]{8,}$",
				"At least 8 letters or digits."
			);

			private static ToggleSetting Off(string id, string description) => ToggleSetting.Create(id, description, false);

			public static readonly ToggleSetting ClanActions = Off("ClanActionWebHook",
				"Clan actions: applications, members joining and leaving, ranks, vault, upgrades, tickets.");
			public static readonly ToggleSetting ClanLogins = Off("hook_clanLogins",
				"Clan members logging in and out.");
			public static readonly ToggleSetting ClanEvents = Off("MinigameWebHook",
				"Clan events starting and ending.");
			public static readonly ToggleSetting ClanParties = Off("hook_clanParties",
				"Clan boss parties: someone gathering a party, the fight starting, members defeated.");
			public static readonly ToggleSetting ClanChat = Off("hook_clanChat",
				"Clan chat messages (only your clan's own channel).");
			public static readonly ToggleSetting BossDrops = Off("hook_bossDrops",
				"Clan boss, party boss and raid loot, with who was there.");
			public static readonly ToggleSetting RareDrops = Off("hook_rareDrops",
				"Rare drops from ordinary monsters.");
			public static readonly ToggleSetting Combat = Off("hook_combat",
				"Deaths, kill goals reached and raids starting.");
			public static readonly ToggleSetting Tasks = Off("hook_tasks",
				"Task queue alerts (finished, paused, idle, died) and disconnects.");
			public static readonly ToggleSetting Levels = Off("hook_levels",
				"Your level-ups.");
			public static readonly ToggleSetting Achievements = Off("hook_achievements",
				"Achievements you unlock.");
			public static readonly ToggleSetting Quests = Off("hook_quests",
				"Daily and weekly quests and exterminating assignments you complete.");
			public static readonly ToggleSetting Market = Off("hook_market",
				"Your market offers being posted and completed.");
			public static readonly ToggleSetting Milestones = Off("hook_milestones",
				"Milestones of friends and clan members that the game announces.");
			public static readonly ToggleSetting Invitations = Off("hook_invitations",
				"Invitations, friend requests, party applications and items sent to you.");
			public static readonly ToggleSetting PrivateMessages = Off("hook_privateMessages",
				"Private messages you receive.");

			public static readonly ToggleSetting BossDropsSolo = Off("hook_bossDropsSolo",
				"Also loot from bosses you fight alone.");

			public static readonly ToggleSetting BossDropLog = Off("hook_bossDropFile",
				"Save boss drops, who got them and who was in the fight to boss-drops.csv in the mod's folder.");

			public static readonly Dictionary<global::IdlePlus.Webhooks.WebhookKind, ToggleSetting> Toggles =
				new Dictionary<global::IdlePlus.Webhooks.WebhookKind, ToggleSetting> {
					{ global::IdlePlus.Webhooks.WebhookKind.ClanActions, ClanActions },
					{ global::IdlePlus.Webhooks.WebhookKind.ClanLogins, ClanLogins },
					{ global::IdlePlus.Webhooks.WebhookKind.ClanEvents, ClanEvents },
					{ global::IdlePlus.Webhooks.WebhookKind.ClanParties, ClanParties },
					{ global::IdlePlus.Webhooks.WebhookKind.ClanChat, ClanChat },
					{ global::IdlePlus.Webhooks.WebhookKind.BossDrops, BossDrops },
					{ global::IdlePlus.Webhooks.WebhookKind.RareDrops, RareDrops },
					{ global::IdlePlus.Webhooks.WebhookKind.Combat, Combat },
					{ global::IdlePlus.Webhooks.WebhookKind.Tasks, Tasks },
					{ global::IdlePlus.Webhooks.WebhookKind.Levels, Levels },
					{ global::IdlePlus.Webhooks.WebhookKind.Achievements, Achievements },
					{ global::IdlePlus.Webhooks.WebhookKind.Quests, Quests },
					{ global::IdlePlus.Webhooks.WebhookKind.Market, Market },
					{ global::IdlePlus.Webhooks.WebhookKind.Milestones, Milestones },
					{ global::IdlePlus.Webhooks.WebhookKind.Invitations, Invitations },
					{ global::IdlePlus.Webhooks.WebhookKind.PrivateMessages, PrivateMessages }
				};
		}
		#endregion

		#endregion

		// Category registration, each category must be registered here, if not
		// it won't be loaded or saved.
		public static readonly SettingCategory[] Categories = {
			FeaturesCategory, UICategory, MarketValueCategory, HooksCategory, HooksClanCategory, HooksCombatCategory,
			HooksAccountCategory, HooksSocialCategory, BossFileCategory
		};

		#region Save/Load

		// Several game windows share this file. Reads allow other windows to
		// read and write at the same time, writes go to a private temp file
		// that then replaces the real one in a single step, so a window can
		// never see a half written file. The last window to change a setting
		// wins; other windows pick it up the next time they start.
		private static readonly object SaveLock = new object();

		public static void Load() {
			try {
				var filePath = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "settings.dat");
				if (!File.Exists(filePath)) return;

				using (var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
				using (var data = new BinaryReader(file)) {
					var entries = data.ReadInt32();
					for (var i = 0; i < entries; i++) {
						var id = data.ReadString();
						var length = data.ReadByte();
						var bytes = data.ReadBytes(length);

						var setting = Categories.SelectMany(category => category.Settings)
							.FirstOrDefault(s => s.Id == id);
						setting?.Deserialize(bytes);
					}
				}
			} catch (Exception e) {
				IdleLog.Error("Couldn't load the Idle Plus settings, using defaults.", e);
			}
		}

		public static async void Save() {
			await Task.Run(() => {
				try {
					lock (SaveLock) {
						var path = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus");
						Directory.CreateDirectory(path);
						var filePath = Path.Combine(path, "settings.dat");
						var tempPath = filePath + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";

						using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
						using (var data = new BinaryWriter(file)) {
							data.Write(Categories.Sum(category => category.Settings.Length));
							foreach (var category in Categories) {
								foreach (var setting in category.Settings) {
									var bytes = setting.Serialize();
									data.Write(setting.Id);
									data.Write((byte)bytes.Length);
									data.Write(bytes);
								}
							}
						}

						SharedFiles.ReplaceFile(tempPath, filePath);
					}
				} catch (Exception e) {
					IdleLog.Error("Couldn't save the Idle Plus settings.", e);
				}
			});
		}

		#endregion		
	}
}