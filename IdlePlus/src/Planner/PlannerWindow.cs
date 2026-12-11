using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Databases;
using IdleMMOServer.Scripts.Shared.Data.Items;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.IdleClansAPI;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Localizations;
using Player;
using Raids;
using Scripts.Databases;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Planner {

	/// <summary>
	/// A window of things worth knowing before spending time or gold: what the Arcane Tower's
	/// loot is worth, what the upgrades you lack cost, and what to put in a raid bag. It reads
	/// the game's own data and the public market prices. The one thing it writes is the raid
	/// bag, which the game itself keeps in a file on this computer and never sends anywhere.
	/// </summary>
	public static class PlannerWindow {

		private const float PanelWidth = 1180f, PanelHeight = 840f;
		private const int LinesAPage = 29;
		private const string Good = "#7CD67C", Warn = "#F0B44C", Dim = "#9AA3B2";

		private static GameObject _root;
		private static TextMeshProUGUI _body, _page, _note;
		private static GameObject _saveBag;
		private static readonly List<TextMeshProUGUI> TabLabels = new List<TextMeshProUGUI>();
		private static readonly string[] Tabs = { "Tower loot", "Upgrades", "Raid bag", "Tallies", "Drop history", "Unlocks", "Notices", "Trades" };
		private static readonly List<string> Lines = new List<string>();
		private static int _tab, _pageIndex;
		private static List<int> _bag;

		public static bool IsOpen => _root != null && _root.activeSelf;

		/// <summary>Adds the button that opens the window to the Idle Plus settings tab.</summary>
		public static void AddOpenButton(Transform parent) {
			var button = LoadoutWindow.MakeButton("IdlePlusPlannerButton", parent, "Planner...", Show);
			button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
			button.anchoredPosition = new Vector2(544, -18);
			button.sizeDelta = new Vector2(160, 42);
		}

		public static void Show() {
			try {
				if (!ModSettings.Features.Planner.Value) return;
				if (PlayerData.Instance == null) return;
				if (_root == null) Build();
				_root.SetActive(true);
				Fill();
			} catch (Exception e) { IdleLog.Error("Planner: could not open.", e); }
		}

		public static void Hide() { if (_root != null) _root.SetActive(false); }

		// For working on the mod: with an empty file dev/planner-test.txt in the mod's folder, every
		// page is worked out once after logging in and written to dev/planner-pages.txt.
		private static float _testAt = -1f;
		private static bool _tested;

		public static void Tick() {
			if (_tested) return;
			try {
				if (PlayerData.Instance == null || PlayerData.Instance.Inventory == null) { _testAt = -1f; return; }
				if (_testAt < 0f) { _testAt = Time.unscaledTime + 25f; return; }
				if (Time.unscaledTime < _testAt) return;
				_tested = true;
				var folder = System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev");
				if (!System.IO.File.Exists(System.IO.Path.Combine(folder, "planner-test.txt"))) return;
				if (_root == null) Build();
				var text = new StringBuilder();
				var kept = _tab;
				for (var tab = 0; tab < Tabs.Length; tab++) {
					_tab = tab;
					Fill();
					text.Append("=== ").Append(Tabs[tab]).Append(" ===\n");
					foreach (var line in Lines) text.Append(line).Append('\n');
					text.Append("NOTE: ").Append(_note.text).Append("\n\n");
				}
				_tab = kept;
				System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "planner-pages.txt"), text.ToString());
				IdleLog.Info("Planner: wrote every page to dev/planner-pages.txt.");
			} catch (Exception e) { _tested = true; IdleLog.Error("Planner: the self test failed.", e); }
		}

		private static void Pick(int tab) { _tab = tab; _pageIndex = 0; Fill(); }

		private static void Step(int by) {
			var pages = Pages;
			_pageIndex = ((_pageIndex + by) % pages + pages) % pages;
			Draw();
		}

		// Where the second column starts on a page laid out in two columns, or -1.
		private static int Split = -1;
		private static int Pages => Split >= 0 ? 1 : Math.Max(1, (Lines.Count + LinesAPage - 1) / LinesAPage);
		private static TextMeshProUGUI _second;
		private static readonly List<GameObject> Arrows = new List<GameObject>();

		private static void Fill() {
			Split = -1;
			Lines.Clear();
			_bag = null;
			var note = "";
			try {
				if (_tab == 0) note = Tower();
				else if (_tab == 1) note = Upgrades();
				else if (_tab == 2) note = RaidBag();
				else if (_tab == 3) note = global::IdlePlus.Patches.UI.Tallies.Page(Lines);
				else if (_tab == 4) note = global::IdlePlus.Records.DropLog.Page(Lines);
				else if (_tab == 5) note = SkillUnlocks.Page(Lines);
				else if (_tab == 6) note = global::IdlePlus.Patches.UI.NoticeHistory.Page(Lines);
				else note = global::IdlePlus.Records.TradeLog.Page(Lines);
			} catch (Exception e) {
				Lines.Add($"<color={Warn}>This page could not be worked out. The reason is in the log.</color>");
				IdleLog.Error($"Planner: the '{Tabs[_tab]}' page failed.", e);
			}
			_note.text = note;
			_saveBag.SetActive(_tab == 2 && _bag != null && _bag.Count > 0);
			for (var i = 0; i < TabLabels.Count; i++) TabLabels[i].fontStyle = i == _tab ? FontStyles.Bold | FontStyles.Underline : FontStyles.Normal;
			Draw();
		}

		private static void Draw() {
			var pages = Pages;
			if (_pageIndex >= pages) _pageIndex = pages - 1;
			var each = Split >= 0 ? Math.Max(Split, Lines.Count - Split) : LinesAPage;
			var text = new StringBuilder();
			var end = Split >= 0 ? Split : Math.Min(Lines.Count, (_pageIndex + 1) * each);
			for (var i = Split >= 0 ? 0 : _pageIndex * each; i < end; i++) text.Append(Lines[i]).Append('\n');
			_body.text = text.ToString();
			text.Clear();
			for (var i = Split >= 0 ? Split : Lines.Count; i < Lines.Count; i++) text.Append(Lines[i]).Append('\n');
			_second.text = text.ToString();
			_page.text = pages > 1 ? $"Page {_pageIndex + 1} of {pages}" : "";
			foreach (var arrow in Arrows) arrow.SetActive(pages > 1);
		}

		#region Shared

		private static Item ItemOf(int id) {
			try { return ItemDatabase.ItemList.TryGetValue(id, out var item) ? item : null; }
			catch { return null; }
		}

		/// <summary>What one of the item is worth: the day's market average, or what the shop pays.</summary>
		private static double Value(Item item, out bool market) {
			market = false;
			if (item == null) return 0;
			if (item.ItemId == ItemDatabase.GOLD_ITEM_ID) return 1;
			double shop = item.CanNotBeSoldToGameShop ? 0 : Math.Max(0, item.BaseValue);
			if (!item.CanNotBeTraded) {
				var entry = OldIdleAPI.GetMarketEntry(item);
				if (entry != null) {
					double price = entry.AveragePrice > 0 ? entry.AveragePrice : entry.GetBuySellPrice();
					if (price > shop) { market = true; return price; }
				}
			}
			return shop;
		}

		private static string Gold(double value) {
			if (value >= 1e9) return (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B";
			if (value >= 1e6) return (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
			if (value >= 1e4) return (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K";
			return Math.Round(value).ToString("#,0", CultureInfo.InvariantCulture);
		}

		private static string Percent(double value) =>
			value.ToString(value >= 10 ? "0" : value >= 1 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + "%";

		private static string Amounts(int low, int high) => low == high || high <= 0 ? Math.Max(1, low).ToString() : low + "-" + high;

		private static string Local(string key) {
			if (string.IsNullOrEmpty(key)) return null;
			try {
				var value = LocalizationManager.GetLocalizedValue(key, Language.English);
				if (!string.IsNullOrEmpty(value) && value != key) return value;
			} catch { /* the key made readable */ }
			var words = key.Replace('_', ' ');
			return char.ToUpperInvariant(words[0]) + words.Substring(1);
		}

		#endregion

		#region Tower

		private static string Tower() {
			var config = ArcaneTowerConfigDatabase.Config;
			if (config == null) { Lines.Add("The game has not loaded the tower's data yet."); return ""; }

			Lines.Add("<b>Loot from a floor</b>  <color=" + Dim + ">(the average worth of one drop, and what it is most likely to be)</color>");
			var bands = config.LootBands;
			for (var b = 0; bands != null && b < bands.Count; b++) {
				var band = bands[b];
				if (band == null || band.Entries == null) continue;
				double weight = 0, worth = 0;
				var rows = new List<KeyValuePair<double, string>>();
				for (var i = 0; i < band.Entries.Count; i++) weight += band.Entries[i].Weight;
				for (var i = 0; i < band.Entries.Count && weight > 0; i++) {
					var entry = band.Entries[i];
					var item = ItemOf(entry.ItemId);
					var each = Value(item, out _);
					var amount = (Math.Max(1, entry.MinAmount) + Math.Max(Math.Max(1, entry.MinAmount), entry.MaxAmount)) / 2.0;
					var share = entry.Weight / weight;
					worth += share * amount * each;
					rows.Add(new KeyValuePair<double, string>(share * amount * each,
						$"{(item != null ? GearAdvisor.ItemName(item) : "item " + entry.ItemId)} x{Amounts(entry.MinAmount, entry.MaxAmount)} " +
						$"<color={Dim}>{Percent(share * 100)}{(each > 0 ? ", " + Gold(amount * each) : ", can't be sold")}{(entry.ClimberBoosted ? ", Climber bonus" : "")}</color>"));
				}
				rows.Sort((x, y) => y.Key.CompareTo(x.Key));
				Lines.Add($"<b>Floors {band.FromFloor}-{band.ToFloor}</b>: about <color={Good}>{Gold(worth)}</color> gold a drop on floor {band.FromFloor}");
				for (var i = 0; i < Math.Min(5, rows.Count); i++) Lines.Add("      " + rows[i].Value);
				if (rows.Count > 5) Lines.Add($"      <color={Dim}>and {rows.Count - 5} more</color>");
			}

			Split = Lines.Count;
			Lines.Add("<b>Boss chests</b>  <color=" + Dim + ">(each line has its own chance)</color>");
			var chests = config.BossChests;
			for (var c = 0; chests != null && c < chests.Count; c++) {
				var chest = chests[c];
				if (chest == null) continue;
				double worth = 0;
				var rows = new List<string>();
				for (var pass = 0; pass < 2; pass++) {
					var list = pass == 0 ? chest.MemberRows : chest.ClanRows;
					for (var i = 0; list != null && i < list.Count; i++) {
						var row = list[i];
						var item = ItemOf(row.ItemId);
						var each = Value(item, out _);
						var amount = (Math.Max(1, row.MinAmount) + Math.Max(Math.Max(1, row.MinAmount), row.MaxAmount)) / 2.0;
						if (pass == 0) worth += row.ChancePercent / 100.0 * amount * each;
						rows.Add($"{(item != null ? GearAdvisor.ItemName(item) : "item " + row.ItemId)} x{Amounts(row.MinAmount, row.MaxAmount)} " +
						         $"<color={Dim}>{Percent(row.ChancePercent)}{(each > 0 ? ", " + Gold(amount * each) : "")}{(pass == 1 ? ", for the clan" : "")}</color>");
					}
				}
				Lines.Add($"<b>Floor {chest.Floor}</b>: about <color={Good}>{Gold(worth)}</color> gold a chest" +
				          (chest.KeyKeepChancePercent > 0 ? $", {chest.KeyKeepChancePercent}% chance to keep the key" : ""));
				foreach (var row in rows) Lines.Add("      " + row);
			}
			return "Worth is the day's average market price, or what the shop pays where that is more. Items that can't be sold count as nothing, " +
			       "so a chest with a rare untradable drop is worth more than its figure. Amounts grow on higher floors within a band.";
		}

		#endregion

		#region Upgrades

		private class Wanted {
			public string Name, About, Needs, Items;
			public double Gold, ItemsWorth;
			public int Credits, Tier, Tiers;
			public bool Clan;
			public double Total => Gold + ItemsWorth;
		}

		private static bool _loggedUpgrades;

		private static string Upgrades() {
			var manager = global::Upgrades.UpgradeManager.Instance;
			var list = UpgradeDatabase.PlayerUpgradeList;
			if (manager == null || list == null) { Lines.Add("The game has not loaded the upgrades yet."); return ""; }
			var data = PlayerData.Instance;
			var gold = (double)Il2CppSystem.Decimal.ToDouble(data.Inventory.Gold);
			var debug = System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev", "planner-debug.txt")) && !_loggedUpgrades;
			_loggedUpgrades = true;

			var wanted = new List<Wanted>();
			foreach (var upgrade in list) {
				try {
					if (upgrade == null || upgrade.Discontinued || upgrade.IsClanUpgrade) continue;
					var type = upgrade.Type;
					var tiers = Math.Max(1, upgrade.Costs != null ? upgrade.Costs.Length : 1);
					var owned = 0;
					// The game counts steps from 0, and its "next" is the step that would be bought now.
					if (manager.IsUnlocked(type)) owned = Math.Max(1, manager.GetNextTier(type));
					if (debug)
						IdleLog.Info($"Planner upgrade {type}: unlocked={manager.IsUnlocked(type)} tier={manager.GetUpgradeUnlockedTier(type)} next={manager.GetNextTier(type)} " +
						             $"count={manager.GetUpgradeTierCount(type)} maxed={manager.UpgradeIsMaxed(type)} costs={(upgrade.Costs != null ? string.Join(",", (int[])upgrade.Costs) : "none")} " +
						             $"repeat={upgrade.IsRepeatable}/{upgrade.RepeatableCount} names={(upgrade.TierNameLocKeys != null ? upgrade.TierNameLocKeys.Length : 0)}");
					if (manager.UpgradeIsMaxed(type)) continue;
					var index = Math.Min(owned, tiers - 1);

					var want = new Wanted { Tier = owned + 1, Tiers = Math.Max(tiers, manager.GetUpgradeTierCount(type)), Credits = upgrade.ClanCreditCost };
					if (upgrade.Costs != null && upgrade.Costs.Length > 0) want.Gold = upgrade.Costs[index];
					var names = upgrade.TierNameLocKeys;
					want.Name = names != null && names.Length > 0 ? Local(names[Math.Min(index, names.Length - 1)]) : Local(type.ToString());
					var abouts = upgrade.TierDescriptionLocKeys;
					if (abouts != null && abouts.Length > 0) want.About = Local(abouts[Math.Min(index, abouts.Length - 1)]);

					var items = new List<ItemIdWithCost>();
					if (upgrade.HasPerTierItemCosts) {
						var per = upgrade.PerTierItemCosts;
						if (per != null && index < per.Length && per[index] != null) items.Add(per[index]);
					} else if (upgrade.ItemCosts != null && owned == 0) {
						foreach (var cost in upgrade.ItemCosts) if (cost != null) items.Add(cost);
					}
					foreach (var cost in items) {
						var item = ItemOf(cost.Item);
						if (item == null || cost.Amount <= 0) continue;
						var have = data.Inventory.GetItemAmount(item, false, false, false);
						var missing = Math.Max(0, cost.Amount - have);
						if (missing > 0 && item.CanNotBeTraded) {
							// It can't be bought: it has to be found.
							want.Needs = (want.Needs == null ? "" : want.Needs + ", ") + "the " + GearAdvisor.ItemName(item) + " (a drop)";
							continue;
						}
						want.ItemsWorth += missing * Value(item, out _);
						want.Items = (want.Items == null ? "" : want.Items + ", ") + cost.Amount.ToString("#,0") + " " + GearAdvisor.ItemName(item) +
						             (missing > 0 ? $" <color={Warn}>(you have {have:#,0})</color>" : $" <color={Good}>(owned)</color>");
					}

					var requirements = upgrade.SkillRequirements;
					for (var i = 0; requirements != null && i < requirements.Length; i++) {
						var requirement = requirements[i];
						if (requirement == null || requirement.Requirements == null || requirement.Requirements.Length == 0) continue;
						var level = requirement.Requirements[Math.Min(index, requirement.Requirements.Length - 1)];
						if (level <= 0 || data.Skills.GetLevel(requirement.Skill) >= level) continue;
						want.Needs = (want.Needs == null ? "" : want.Needs + ", ") + GearAdvisor.SkillName(requirement.Skill) + " " + level;
					}
					wanted.Add(want);
				} catch (Exception e) { IdleLog.Error("Planner: an upgrade could not be read.", e); }
			}

			// Ones that can be bought now first, cheapest first; then the rest, cheapest first.
			wanted.Sort((x, y) => {
				var xNow = x.Needs == null && x.Total <= gold ? 0 : 1;
				var yNow = y.Needs == null && y.Total <= gold ? 0 : 1;
				return xNow != yNow ? xNow.CompareTo(yNow) : x.Total.CompareTo(y.Total);
			});

			if (wanted.Count == 0) { Lines.Add("You have every upgrade."); return ""; }
			Lines.Add($"<b>{wanted.Count} upgrades you could still buy.</b>  You have {Gold(gold)} gold.");
			foreach (var want in wanted) {
				var now = want.Needs == null && want.Total <= gold;
				var head = $"<b>{want.Name}</b>" + (want.Tiers > 1 ? $" <color={Dim}>(step {want.Tier} of {want.Tiers})</color>" : "") + ": ";
				var cost = want.Gold > 0 ? Gold(want.Gold) + " gold" : "";
				if (want.ItemsWorth > 0) cost += (cost.Length > 0 ? " + " : "") + "about " + Gold(want.ItemsWorth) + " of items";
				if (want.Credits > 0) cost += (cost.Length > 0 ? " + " : "") + want.Credits + " clan credits";
				if (cost.Length == 0) cost = "no gold";
				Lines.Add(head + $"<color={(now ? Good : Warn)}>{cost}</color>" +
				          (want.Needs != null ? $"  <color={Warn}>needs {want.Needs}</color>" : now ? "" : $"  <color={Dim}>{Gold(want.Total - gold)} short</color>"));
				if (want.Items != null) Lines.Add("      " + want.Items);
				if (!string.IsNullOrEmpty(want.About)) Lines.Add($"      <color={Dim}>{Trim(want.About)}</color>");
			}
			return "Green can be bought now. Items you still need are counted at the day's average market price. " +
			       "Clan upgrades are left out. Buying is done in the game's shop as always.";
		}

		private static string Trim(string text) {
			text = text.Replace("\n", " ").Replace("\r", "");
			return text.Length > 130 ? text.Substring(0, 127) + "..." : text;
		}

		#endregion

		#region Raid bag

		private static RaidType _bagRaid = RaidType.None;

		private static string RaidBag() {
			RaidsLevelInfo info = null;
			foreach (var pair in RaidsDatabases.RaidsInfos) {
				if (pair.Value != null && pair.Value.DefaultBagSize > 0) { info = pair.Value; break; }
			}
			if (info == null) { Lines.Add("No raid uses a bag."); return ""; }
			_bagRaid = info.RaidType;
			var raidName = Readable(info.RaidType.ToString());
			var size = info.DefaultBagSize;

			Lines.Add($"<b>{raidName}</b>: a bag of {size} items, tools and gear, you can switch to during the raid.");
			var saved = new List<int>();
			try {
				var stored = RaidLoadoutStorage.LoadLoadout(info.RaidType);
				if (stored != null) foreach (var id in stored) saved.Add(id);
			} catch (Exception e) { IdleLog.Error("Planner: the saved raid bag could not be read.", e); }
			Lines.Add("Your saved bag: " + (saved.Count == 0 ? $"<color={Dim}>nothing saved yet</color>" : Names(saved)));
			Lines.Add("");

			// The raid's enemies, and the set the best loadouts check found for each.
			var names = new List<string>();
			if (info.WaveEnemes != null) foreach (var enemy in info.WaveEnemes) if (enemy != null && !names.Contains(enemy.EnemyName)) names.Add(enemy.EnemyName);
			if (info.Bosses != null) foreach (var boss in info.Bosses) if (boss != null && !names.Contains(boss.Name)) names.Add(boss.Name);

			var found = new List<LoadoutAdvisor.Target>();
			foreach (var name in names) {
				JobTask task = null;
				try { task = TaskDatabase.GetTaskByName(name); } catch { /* not a normal enemy */ }
				if (task == null) continue;
				foreach (var target in LoadoutAdvisor.Targets) {
					if (target.Tower || target.TaskId != task.TaskId || target.Best == null) continue;
					if (!found.Contains(target)) found.Add(target);
					break;
				}
			}
			// Tools in the bag stay in it: the raid's own tasks need them, and no combat check knows that.
			var tools = new List<int>();
			foreach (var id in saved) { var held = ItemOf(id); if (held != null && held.IsTool) tools.Add(id); }
			if (tools.Count > 0) Lines.Add($"<b>Tools kept in the bag</b> ({tools.Count}): " + Names(tools));
			else Lines.Add($"<color={Dim}>Put the tools the raid needs in your bag in the game once: they are kept, and the rest is filled with gear.</color>");
			var room = Math.Max(0, size - tools.Count);
			if (found.Count == 0) {
				Lines.Add($"<color={Warn}>Open Combat loadouts and run Best loadouts once.</color> The suggestion is made from its results for the {names.Count} enemies of this raid.");
				return "Idle Plus never puts anything in the bag during a raid. It can only fill in the bag the game remembers on this computer.";
			}

			// The set to wear: the one that is best against the most of them.
			var groups = new Dictionary<string, List<LoadoutAdvisor.Target>>();
			foreach (var target in found) {
				var key = Key(target.Best);
				if (!groups.TryGetValue(key, out var members)) groups[key] = members = new List<LoadoutAdvisor.Target>();
				members.Add(target);
			}
			List<LoadoutAdvisor.Target> main = null;
			foreach (var members in groups.Values) if (main == null || members.Count > main.Count) main = members;
			var worn = new HashSet<int>();
			foreach (var item in main[0].Best.Values) if (item != null) worn.Add(item.ItemId);

			Lines.Add($"<b>Wear</b> your best set against {main.Count} of the {found.Count} enemies ({main[0].Mode}): " + Names(new List<int>(worn), 6));
			Lines.Add($"      <color={Dim}>{Enemies(main)}</color>");

			// The bag: what the other enemies' best sets have that this one doesn't, most needed first.
			var need = new Dictionary<int, List<LoadoutAdvisor.Target>>();
			foreach (var target in found) {
				if (main.Contains(target)) continue;
				foreach (var item in target.Best.Values) {
					if (item == null || worn.Contains(item.ItemId)) continue;
					if (!need.TryGetValue(item.ItemId, out var users)) need[item.ItemId] = users = new List<LoadoutAdvisor.Target>();
					users.Add(target);
				}
			}
			var order = new List<int>(need.Keys);
			order.Sort((x, y) => {
				var byUse = need[y].Count.CompareTo(need[x].Count);
				if (byUse != 0) return byUse;
				return Weapon(y).CompareTo(Weapon(x));
			});
			if (order.Count == 0) {
				Lines.Add($"<color={Good}>That one set is your best against every enemy of the raid, so the bag doesn't matter.</color>");
				return "Made from your last Best loadouts check, with the gear you own.";
			}
			Lines.Add("");
			Lines.Add($"<b>Gear for the other {room} places</b> <color={Dim}>(what your best sets against the other enemies use, most used first)</color>");
			_bag = new List<int>(tools);
			order.RemoveAll(id => tools.Contains(id));
			for (var i = 0; i < order.Count; i++) {
				var item = ItemOf(order[i]);
				var inBag = i < room;
				if (inBag) _bag.Add(order[i]);
				Lines.Add($"      {(inBag ? $"<color={Good}>{i + 1}.</color>" : $"<color={Dim}>-</color>")} " +
				          $"{(item != null ? GearAdvisor.ItemName(item) : "item " + order[i])} <color={Dim}>for {Enemies(need[order[i]])}</color>");
				if (i == room - 1 && order.Count > room) Lines.Add($"      <color={Dim}>These didn't fit:</color>");
			}
			var same = _bag.Count == saved.Count;
			for (var i = 0; same && i < _bag.Count; i++) same = saved.Contains(_bag[i]);
			if (same) { _bag = null; Lines.Add($"<color={Good}>Your saved bag already holds these.</color>"); }
			return "Made from your last Best loadouts check, with the gear you own, against the enemies at their normal strength. " +
			       "\"Save as my raid bag\" writes the list to the file where the game remembers your bag on this computer; nothing is sent to the server, " +
			       "and you still set up the bag yourself in the raid.";
		}

		private static void SaveBag() {
			if (_bag == null || _bag.Count == 0 || _bagRaid == RaidType.None) return;
			try {
				var list = new Il2CppSystem.Collections.Generic.List<int>();
				foreach (var id in _bag) list.Add(id);
				RaidLoadoutStorage.SaveLoadout(_bagRaid, list);
				IdleLog.Info($"Planner: saved a raid bag of {_bag.Count} items for {_bagRaid} to the game's local file.");
			} catch (Exception e) { IdleLog.Error("Planner: the raid bag could not be saved.", e); }
			Fill();
		}

		private static int Weapon(int id) {
			var item = ItemOf(id);
			return item != null && item.EquipmentSlot == EquipmentSlot.RightHand ? 1 : 0;
		}

		private static string Key(Dictionary<EquipmentSlot, Item> set) {
			var ids = new List<int>();
			foreach (var item in set.Values) if (item != null) ids.Add(item.ItemId);
			ids.Sort();
			return string.Join(",", ids);
		}

		private static string Names(List<int> ids, int most = 20) {
			var text = new StringBuilder();
			for (var i = 0; i < ids.Count && i < most; i++) {
				var item = ItemOf(ids[i]);
				text.Append(i > 0 ? ", " : "").Append(item != null ? GearAdvisor.ItemName(item) : "item " + ids[i]);
			}
			if (ids.Count > most) text.Append($" and {ids.Count - most} more");
			return text.ToString();
		}

		private static string Enemies(List<LoadoutAdvisor.Target> targets) {
			var text = new StringBuilder();
			for (var i = 0; i < targets.Count && i < 8; i++) text.Append(i > 0 ? ", " : "").Append(targets[i].Name);
			if (targets.Count > 8) text.Append($" and {targets.Count - 8} more");
			return text.ToString();
		}

		private static string Readable(string name) {
			var text = new StringBuilder();
			foreach (var c in name) {
				if (char.IsUpper(c) && text.Length > 0) text.Append(' ').Append(char.ToLowerInvariant(c));
				else text.Append(c);
			}
			return text.ToString();
		}

		#endregion

		#region Building

		private static void Build() {
			_root = new GameObject("IdlePlusPlanner");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30005;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = LoadoutWindow.NewRect("Dim", _root.transform);
			LoadoutWindow.Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			var title = CraftCalculatorPopup.Text("Title", header, "Planner", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			var close = LoadoutWindow.MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			TabLabels.Clear();
			for (var i = 0; i < Tabs.Length; i++) {
				var index = i;
				var tab = LoadoutWindow.MakeButton("Tab" + i, panel, Tabs[i], () => Pick(index));
				LoadoutWindow.TopLeft(tab, 24 + i * 106, -68, 102, 40);
				var tabText = tab.GetComponentInChildren<TextMeshProUGUI>(true);
				if (tabText != null) tabText.fontSize = 14;
				TabLabels.Add(tab.GetComponentInChildren<TextMeshProUGUI>(true));
			}
			var previous = LoadoutWindow.MakeButton("Previous", panel, "<", () => Step(-1));
			LoadoutWindow.TopLeft(previous, PanelWidth - 24 - 48 - 170 - 48 - 16, -68, 48, 40);
			_page = CraftCalculatorPopup.Text("Page", panel, "", 19, TextAlignmentOptions.Center);
			LoadoutWindow.TopLeft(_page.rectTransform, PanelWidth - 24 - 48 - 170 - 8, -68, 170, 40);
			var next = LoadoutWindow.MakeButton("Next", panel, ">", () => Step(1));
			LoadoutWindow.TopLeft(next, PanelWidth - 24 - 48, -68, 48, 40);
			Arrows.Clear();
			Arrows.Add(previous.gameObject);
			Arrows.Add(next.gameObject);

			var save = LoadoutWindow.MakeButton("SaveBag", panel, "Save as my raid bag", SaveBag);
			LoadoutWindow.TopLeft(save, 24 + Tabs.Length * 106 + 4, -68, 230, 40);
			_saveBag = save.gameObject;
			_saveBag.SetActive(false);

			_body = CraftCalculatorPopup.Text("Body", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(_body.rectTransform, 24, -122, PanelWidth - 48, PanelHeight - 122 - 92);
			_body.richText = true;
			_body.enableWordWrapping = false;
			_body.overflowMode = TextOverflowModes.Truncate;
			_second = CraftCalculatorPopup.Text("Second", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(_second.rectTransform, PanelWidth / 2f + 30, -122, PanelWidth / 2f - 54, PanelHeight - 122 - 92);
			_second.richText = true;
			_second.enableWordWrapping = false;
			_second.overflowMode = TextOverflowModes.Truncate;

			_note = CraftCalculatorPopup.Text("Note", panel, "", 14, TextAlignmentOptions.BottomLeft);
			_note.rectTransform.anchorMin = new Vector2(0, 0); _note.rectTransform.anchorMax = new Vector2(1, 0);
			_note.rectTransform.pivot = new Vector2(0.5f, 0);
			_note.rectTransform.anchoredPosition = new Vector2(0, 14);
			_note.rectTransform.sizeDelta = new Vector2(-48, 66);
			_note.enableWordWrapping = true;
			_note.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		#endregion
	}
}
