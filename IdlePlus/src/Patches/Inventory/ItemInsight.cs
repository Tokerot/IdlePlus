using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts.Items.DisplayItemInfo;
using Databases;
using HarmonyLib;
using IdlePlus.BestInSlot;
using IdlePlus.IdleClansAPI;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Player;
using Popups;
using Scripts.Databases;
using Tasks;
using TMPro;
using UnityEngine;

namespace IdlePlus.Patches.Inventory {

	/// <summary>
	/// Extra lines on an item's tooltip, from the game's own data and the public market prices:
	/// where the item comes from, whether the shop pays more than the best buy order, and what
	/// the whole stack is worth. Also a warning on the sell screen when the item is in one of
	/// the player's combat loadouts and the sale would take the last one, and a filter on the
	/// combat loadouts list. All of it only shows things.
	/// </summary>
	public static class ItemInsight {

		private const string Mark = "​​"; // tells our lines from the game's
		private const string Dim = "#9AA3B2", Warn = "#F0B44C", Good = "#7CD67C";
		private const int MostSources = 5;

		#region Where items come from

		private class Source {
			public string Name;
			public double Chance;   // in percent, or -1 when it is a certain reward
			public int Order;       // certain rewards first, then by chance
		}

		private static Dictionary<int, List<Source>> _sources;

		private static void Add(int itemId, string name, double chance) {
			if (itemId <= 0 || string.IsNullOrEmpty(name)) return;
			if (!_sources.TryGetValue(itemId, out var list)) _sources[itemId] = list = new List<Source>();
			foreach (var have in list)
				if (have.Name == name) { if (chance > have.Chance) have.Chance = chance; return; }
			list.Add(new Source { Name = name, Chance = chance });
		}

		// Weights in the game's loot tables are percentages when they add up to 100 or less,
		// and shares of the total otherwise.
		private static void AddLoot(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EnemyLoot> loot, string name) {
			if (loot == null || loot.Length == 0) return;
			double total = 0;
			foreach (var entry in loot) if (entry != null) total += entry.Weight;
			var scale = total > 100.5 ? 100.0 / total : 1.0;
			foreach (var entry in loot) if (entry != null && entry.Weight > 0) Add(entry.ItemId, name, entry.Weight * scale);
		}

		private static string Words(string name) {
			if (string.IsNullOrEmpty(name)) return name;
			var text = new StringBuilder();
			foreach (var c in name) {
				if (c == '_') text.Append(' ');
				else if (char.IsUpper(c) && text.Length > 0 && text[text.Length - 1] != ' ') text.Append(' ').Append(char.ToLowerInvariant(c));
				else text.Append(c);
			}
			return text.ToString();
		}

		private static void BuildSources() {
			_sources = new Dictionary<int, List<Source>>();
			var clock = System.Diagnostics.Stopwatch.StartNew();
			IdleLog.Info("Item sources: reading the game's loot tables.");
			try {
				var tasks = TaskDatabase.Tasks;
				if (tasks != null)
					foreach (var byType in tasks) {
						if (byType.Value == null) continue;
						foreach (var pair in byType.Value) {
							var task = pair.Value;
							if (task == null) continue;
							var name = GearAdvisor.EnemyName(task);
							if (string.IsNullOrEmpty(name)) continue;
							var combat = byType.Key == IdleMMOServer.Scripts.Shared.Tasks.TaskType.Combat;
							if (!combat && task.ItemReward > 0) Add(task.ItemReward, name + " (" + GearAdvisor.SkillName(task.Skill) + ")", -1);
							AddLoot(task.Loot, name);
							AddLoot(task.EncounterLoot, name);
							AddLoot(task.PlunderingLoot, name + " (plundering)");
						}
					}
			} catch (Exception e) { IdleLog.Error("Item sources: the tasks could not be read.", e); }

			try {
				var raids = RaidsDatabases.RaidsInfos;
				if (raids != null)
					foreach (var pair in raids) {
						var raid = pair.Value;
						if (raid == null) continue;
						var name = Words(raid.RaidType.ToString()) + " (raid)";
						AddLoot(raid.Rewards, name);
						AddLoot(raid.HighRollerRewards, name);
						AddLoot(raid.PlunderingRaidLoot, "Plundering in " + Words(raid.RaidType.ToString()));
					}
			} catch (Exception e) { IdleLog.Error("Item sources: the raids could not be read.", e); }

			try {
				var bosses = ClanBossDatabase.ClanBossInfos;
				if (bosses != null)
					foreach (var pair in bosses)
						if (pair.Value != null) AddLoot(pair.Value.LootTable, Words(pair.Key.ToString()) + " (clan boss)");
			} catch (Exception e) { IdleLog.Error("Item sources: the clan bosses could not be read.", e); }

			try {
				var tower = ArcaneTowerConfigDatabase.Config;
				if (tower != null) {
					var bands = tower.LootBands;
					for (var b = 0; bands != null && b < bands.Count; b++) {
						var band = bands[b];
						if (band == null || band.Entries == null) continue;
						double total = 0;
						for (var i = 0; i < band.Entries.Count; i++) total += band.Entries[i].Weight;
						for (var i = 0; i < band.Entries.Count && total > 0; i++)
							Add(band.Entries[i].ItemId, $"Arcane Tower floors {band.FromFloor}-{band.ToFloor}", band.Entries[i].Weight * 100.0 / total);
					}
					var chests = tower.BossChests;
					for (var c = 0; chests != null && c < chests.Count; c++) {
						var chest = chests[c];
						if (chest == null) continue;
						for (var pass = 0; pass < 2; pass++) {
							var rows = pass == 0 ? chest.MemberRows : chest.ClanRows;
							for (var i = 0; rows != null && i < rows.Count; i++)
								Add(rows[i].ItemId, $"Arcane Tower floor {chest.Floor} chest", rows[i].ChancePercent);
						}
					}
				}
			} catch (Exception e) { IdleLog.Error("Item sources: the tower could not be read.", e); }

			try {
				var quests = QuestDatabase.Quests;
				if (quests != null)
					foreach (var pair in quests) {
						if (pair.Value == null) continue;
						foreach (var quest in pair.Value)
							if (quest != null) AddLoot(quest.Loot, GearAdvisor.SkillName(pair.Key) + " quests");
					}
			} catch (Exception e) { IdleLog.Error("Item sources: the quests could not be read.", e); }

			foreach (var list in _sources.Values)
				list.Sort((x, y) => (y.Chance < 0 ? 1000 : y.Chance).CompareTo(x.Chance < 0 ? 1000 : x.Chance));
			IdleLog.Info($"Item sources: {_sources.Count} items have a known source, worked out in {clock.ElapsedMilliseconds} ms.");
		}

		private static string Percent(double value) =>
			value.ToString(value >= 10 ? "0" : value >= 1 ? "0.#" : value >= 0.1 ? "0.##" : "0.###", CultureInfo.InvariantCulture) + "%";

		// What an item goes into: the things made from it, from the game's own task list.
		private static Dictionary<int, List<string>> _uses;

		private static string UsesLine(Item item) {
			try {
				if (_uses == null) {
					var tasks = TaskDatabase.Tasks;
					if (tasks == null) return null;
					var uses = new Dictionary<int, List<string>>();
					foreach (var byType in tasks) {
						if (byType.Value == null) continue;
						foreach (var pair in byType.Value) {
							var task = pair.Value;
							var costs = task != null ? task.Costs : null;
							if (costs == null || costs.Length == 0) continue;
							var name = task.ItemReward > 0 ? global::IdlePlus.Webhooks.BossDrops.ItemName(task.ItemReward) : global::IdlePlus.Webhooks.BossDrops.Spaced(task.Name);
							if (string.IsNullOrEmpty(name)) continue;
							for (var i = 0; i < costs.Length; i++) {
								var cost = costs[i];
								if (cost == null || cost.Amount <= 0 || cost.Item <= 0) continue;
								if (!uses.TryGetValue(cost.Item, out var list)) uses[cost.Item] = list = new List<string>();
								if (!list.Contains(name)) list.Add(name);
							}
						}
					}
					_uses = uses;
				}
				if (!_uses.TryGetValue(item.ItemId, out var made) || made.Count == 0) return null;
				var text = new StringBuilder("Used for: ");
				for (var i = 0; i < made.Count && i < MostSources; i++) {
					if (i > 0) text.Append(", ");
					text.Append(made[i]);
				}
				if (made.Count > MostSources) text.Append($", and {made.Count - MostSources} more");
				return text.ToString();
			} catch { return null; }
		}

		private static string SourcesLine(Item item) {
			if (_sources == null) {
				if (TaskDatabase.Tasks == null) return null;
				BuildSources();
			}
			if (!_sources.TryGetValue(item.ItemId, out var list) || list.Count == 0) return null;
			var text = new StringBuilder("From: ");
			for (var i = 0; i < list.Count && i < MostSources; i++) {
				if (i > 0) text.Append(", ");
				text.Append(list[i].Name);
				if (list[i].Chance >= 0) text.Append(' ').Append(Percent(list[i].Chance));
				// Small chances are easier to read as odds.
				if (list[i].Chance > 0 && list[i].Chance < 1) text.Append(" (1 in ").Append(Math.Round(100.0 / list[i].Chance).ToString("N0", CultureInfo.InvariantCulture)).Append(')');
			}
			if (list.Count > MostSources) text.Append($", and {list.Count - MostSources} more");
			return text.ToString();
		}

		#endregion

		#region Prices

		private static double ShopPrice(Item item) {
			if (item == null || item.CanNotBeSoldToGameShop || item.BaseValue <= 0) return 0;
			try {
				var batch = (int)Math.Max(1, Math.Min(1000, 1000000000L / item.BaseValue));
				var value = ItemDatabase.GetItemSellValue(item, batch);
				if (value > 0) return (double)value / batch;
			} catch { /* base value below */ }
			return item.BaseValue;
		}

		private static string Gold(double value) {
			if (value >= 1e9) return (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B";
			if (value >= 1e6) return (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
			if (value >= 1e4) return (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K";
			return Math.Round(value).ToString("#,0", CultureInfo.InvariantCulture);
		}

		private static void PriceLines(Item item, List<string> lines) {
			if (item.ItemId == ItemDatabase.GOLD_ITEM_ID) return;
			var shop = ShopPrice(item);
			var entry = item.CanNotBeTraded ? null : OldIdleAPI.GetMarketEntry(item);
			double buy = entry != null && entry.HighestBuyPrice > 0 ? entry.HighestBuyPrice : 0;
			double sell = entry != null && entry.LowestSellPrice > 0 ? entry.LowestSellPrice : 0;
			if (shop > 0 && buy > 0 && shop > buy)
				lines.Add($"<color={Warn}>The shop pays more ({Gold(shop)}) than the best buy order ({Gold(buy)}).</color>");

		}

		#endregion

		#region The tooltip

		private static bool _loggedError;

		// The game's own method that fills the tooltip can't be hooked (one of its arguments is a
		// kind the hooking doesn't survive: the game crashed). So the open tooltips are looked at a
		// few times a second and our lines added where they are missing.
		private static readonly List<UIItemInfo> Infos = new List<UIItemInfo>();
		private static float _nextFind;

		/// <summary>The item whose tooltip is showing, if any.</summary>
		internal static Item Hovered() {
			try {
				foreach (var info in Infos)
					if (info != null && info.gameObject.activeInHierarchy && info.CurrentItem != null) return info.CurrentItem;
			} catch { /* none */ }
			return null;
		}

		private static void Tooltips() {
			if (Time.unscaledTime >= _nextFind) {
				_nextFind = Time.unscaledTime + 3f;
				Infos.Clear();
				foreach (var info in Resources.FindObjectsOfTypeAll<UIItemInfo>())
					if (info != null && info.gameObject.scene.IsValid()) Infos.Add(info);
			}
			var held = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
			foreach (var info in Infos)
				if (info != null && info.gameObject.activeInHierarchy) { Extend(info); Stack(info, held); }
		}

		// While Shift is held the prices and ritual power on the tooltip show the whole stack.
		private class Swap {
			public bool On;
			public readonly string[] Was = new string[3], Wrote = new string[3];
		}

		private static readonly Dictionary<IntPtr, Swap> Swaps = new Dictionary<IntPtr, Swap>();
		private static readonly System.Text.RegularExpressions.Regex Power = new System.Text.RegularExpressions.Regex(@"RP\s*([\d.,]+)\s*([KMB]?)");

		private static void Stack(UIItemInfo info, bool held) {
			try {
				var item = info.CurrentItem;
				if (item == null) return;
				if (!Swaps.TryGetValue(info.Pointer, out var swap)) Swaps[info.Pointer] = swap = new Swap();
				var labels = new[] { info._localMarketPriceText, info._playerMarketPriceText, info._ritualPowerInfoText };
				if (!held) {
					if (swap.On) {
						swap.On = false;
						for (var i = 0; i < 3; i++)
							if (labels[i] != null && swap.Wrote[i] != null && labels[i].text == swap.Wrote[i]) labels[i].text = swap.Was[i];
					}
					// The game shows the shop's base price. Show what the shop really pays this player.
					var local = labels[0];
					if (local != null && local.gameObject.activeInHierarchy) {
						var real = ShopPrice(item);
						var text = real > 0 ? Gold(real) : null;
						if (text != null && local.text != text) local.text = text;
					}
					return;
				}
				long owned = 0;
				try { owned = PlayerData.Instance.Inventory.GetItemAmount(item, false, false, false); } catch { /* none */ }
				if (owned <= 1) return;
				var shop = ShopPrice(item);
				var entry = item.CanNotBeTraded ? null : OldIdleAPI.GetMarketEntry(item);
				double buy = entry != null && entry.HighestBuyPrice > 0 ? entry.HighestBuyPrice : 0;
				double sell = entry != null && entry.LowestSellPrice > 0 ? entry.LowestSellPrice : 0;
				for (var i = 0; i < 3; i++) {
					var label = labels[i];
					if (label == null || !label.gameObject.activeInHierarchy) continue;
					var said = label.text ?? "";
					if (swap.On && said == swap.Wrote[i]) continue;
					string now = null;
					if (i == 0 && shop > 0) now = Gold(shop * owned);
					else if (i == 1 && said.IndexOf("B:", StringComparison.Ordinal) >= 0 && (buy > 0 || sell > 0))
						now = "B: " + (buy > 0 ? Gold(buy * owned) : "-") + " | S: " + (sell > 0 ? Gold(sell * owned) : "-");
					else if (i == 2) {
						var match = Power.Match(said);
						if (match.Success && double.TryParse(match.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var each)) {
							var unit = match.Groups[2].Value;
							each *= unit == "K" ? 1e3 : unit == "M" ? 1e6 : unit == "B" ? 1e9 : 1;
							now = said.Substring(0, match.Groups[1].Index) + Gold(each * owned) + said.Substring(match.Groups[2].Index + match.Groups[2].Length);
						}
					}
					if (now == null) { swap.Wrote[i] = null; continue; }
					swap.Was[i] = said;
					swap.Wrote[i] = now;
					label.text = now;
				}
				swap.On = true;
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Stack values on the tooltip failed.", e);
			}
		}

		private static void Extend(UIItemInfo __instance) {
			try {
				if (__instance == null) return;
				var already = __instance._descriptionText;
				if (already != null && already.text != null && already.text.IndexOf(Mark, StringComparison.Ordinal) >= 0 &&
				    __instance._descriptionHolderGO != null && __instance._descriptionHolderGO.activeSelf) return;
				var item = __instance.CurrentItem;
				var label = __instance._descriptionText;
				if (item == null || label == null) return;
				var lines = new List<string>();
				var from = SourcesLine(item);
				if (from != null) lines.Add(from);
				var uses = UsesLine(item);
				if (uses != null) lines.Add(uses);
				PriceLines(item, lines);
				if (lines.Count == 0) return;

				var said = label.text ?? "";
				var cut = said.IndexOf(Mark, StringComparison.Ordinal);
				if (cut >= 0) said = said.Substring(0, cut);
				var holder = __instance._descriptionHolderGO;
				var shown = holder == null || holder.activeSelf;
				if (!shown) { said = ""; holder.SetActive(true); }
				said = said.TrimEnd();
				label.richText = true;
				label.text = said + Mark + (said.Length > 0 ? "\n" : "") + $"<size=85%><color={Dim}>" + string.Join("\n", lines) + "</color></size>";
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Item tooltip additions failed.", e);
			}
		}

		#endregion

		#region Selling an item a loadout uses, and the loadout filter

		private static float _nextLook;
		private static InventoryItemInteractionPopup _sellPopup;
		private static string _filter = "";

		private static float _nextSellFind;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextLook) return;
			_nextLook = Time.unscaledTime + 0.1f;
			try {
				if (!ModSettings.Features.ItemInsight.Value) return;
				if (PlayerData.Instance == null || PlayerData.Instance.Inventory == null) return;
				Tooltips();
				if ((_sellPopup == null || !_sellPopup.gameObject.activeInHierarchy) && Time.unscaledTime >= _nextSellFind) {
					_nextSellFind = Time.unscaledTime + 1f;
					foreach (var found in Resources.FindObjectsOfTypeAll<InventoryItemInteractionPopup>())
						if (found != null && found.gameObject.scene.IsValid() && found.gameObject.activeInHierarchy) { _sellPopup = found; break; }
				}
				SellWarning();
				FilterLoadouts();
				SkillingSearch();
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Item checks failed.", e);
			}
		}

		private const string TagName = "IdlePlusSellWarning";
		private static TextMeshProUGUI _tag;

		// A line above the sell buttons when the item is one a loadout uses, or one of the best
		// sets found by Best loadouts, and it is the last one.
		private static void SellWarning() {
			var popup = _sellPopup;
			if (popup == null || !popup.gameObject.activeInHierarchy) return;
			var item = popup._item;
			var anchor = popup._sellButtonsGO;
			string warning = null;
			if (item != null && anchor != null && anchor.activeInHierarchy) {
				var owned = PlayerData.Instance.Inventory.GetItemAmount(item, false, false, false);
				var selling = 0;
				try { selling = popup.ParseAmountField(); } catch { /* treated as none */ }
				if (owned > 0 && (owned == 1 || selling >= owned)) {
					string inLoadout = null;
					var count = 0;
					// As last seen, so it works before the loadout screens have been opened.
					foreach (var loadout in KnownLoadouts.Combat)
						if (loadout.Items.Contains(item.ItemId)) { count++; if (inLoadout == null) inLoadout = loadout.Name; }
					foreach (var loadout in KnownLoadouts.Skilling.Values)
						if (loadout.Items.Contains(item.ItemId)) { count++; if (inLoadout == null) inLoadout = loadout.Name; }
					var enemies = 0;
					foreach (var suggestion in LoadoutAdvisor.Suggestions) {
						if (suggestion == null || suggestion.Set == null) continue;
						foreach (var worn in suggestion.Set.Values)
							if (worn != null && worn.ItemId == item.ItemId) { enemies += suggestion.Targets.Count; break; }
					}
					if (inLoadout != null || enemies > 0) {
						warning = (owned == 1 ? "This is your last one." : "This would leave you without one.");
						if (inLoadout != null) warning += $" Used in your loadout \"{inLoadout}\"" + (count > 1 ? $" and {count - 1} more." : ".");
						if (enemies > 0) warning += $" Best in slot against {enemies} " + (enemies == 1 ? "enemy." : "enemies.");
					}
				}
			}

			if (_tag == null && warning != null && anchor != null) {
				var parent = anchor.transform.parent;
				var existing = parent.Find(TagName);
				if (existing != null) _tag = existing.GetComponent<TextMeshProUGUI>();
				if (_tag == null) {
					_tag = global::IdlePlus.Calculator.CraftCalculatorPopup.Text(TagName, parent, "", 17, TextAlignmentOptions.Center);
					_tag.richText = true;
					_tag.enableWordWrapping = true;
					_tag.color = new Color(0.94f, 0.66f, 0.22f, 1f);
					var size = _tag.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
					size.minHeight = 44;
					size.preferredHeight = 44;
					size.flexibleWidth = 1;
				}
			}
			if (_tag == null) return;
			if (warning != null && anchor != null && _tag.transform.parent == anchor.transform.parent) {
				var at = anchor.transform.GetSiblingIndex();
				if (_tag.transform.GetSiblingIndex() != Math.Max(0, at - 1) && _tag.transform.GetSiblingIndex() != at)
					_tag.transform.SetSiblingIndex(at);
			}
			var show = warning != null;
			if (show && _tag.text != warning) _tag.text = warning;
			if (_tag.gameObject.activeSelf != show) {
				_tag.gameObject.SetActive(show);
				var rect = _tag.transform.parent.GetComponent<RectTransform>();
				if (rect != null) UnityEngine.UI.LayoutRebuilder.MarkLayoutForRebuild(rect);
				IdleLog.Info(show ? "Sell warning shown: " + warning : "Sell warning hidden.");
			}
		}

		// A search box over the item list on the skilling Loadouts popup. It only hides tiles.
		private const string SearchName = "IdlePlusLoadoutSearch";
		private static LoadoutsPopup _skilling;
		private static TMP_InputField _search;
		private static float _nextSkillingFind;
		private static string _searched = "";
		/// <summary>What is typed in the search box on the skilling Loadouts popup, if anything.</summary>
		internal static string SearchText => _search != null && _skilling != null && _skilling.gameObject.activeInHierarchy ? (_search.text ?? "").Trim() : "";
		private static bool _saidMissing;
		private static float _nextEntries;

		private static bool Has(string text, string typed) =>
			text != null && text.IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0;

		// Entries of the popup's loadout list: shown when the loadout's name or its gear matches.
		private static void FilterEntries(LoadoutsPopup popup, string typed) {
			var names = popup._loadoutNames;
			var sets = popup._loadouts;
			if (names == null) return;
			int seen = 0, hidden = 0;
			foreach (var button in popup._loadoutDropdown.GetComponentsInChildren<UnityEngine.UI.Button>(true)) {
				if (button == null || button.GetComponentInParent<UnityEngine.UI.ScrollRect>() == null) continue;
				var label = button.GetComponentInChildren<TMP_Text>(true);
				var said = label != null ? label.text : null;
				if (string.IsNullOrEmpty(said)) continue;
				var index = -1;
				for (var i = 0; i < names.Count; i++) if (names[i] == said) { index = i; break; }
				if (index < 0) continue;
				seen++;
				var show = typed.Length == 0 || Has(said, typed);
				if (!show && KnownLoadouts.Skilling.TryGetValue(index, out var known))
					foreach (var id in known.Items)
						if (ItemDatabase.ItemList.TryGetValue(id, out var item) && item != null && Has(GearAdvisor.ItemName(item), typed)) { show = true; break; }
				if (!show) hidden++;
				if (button.gameObject.activeSelf != show) button.gameObject.SetActive(show);
			}
			var state = typed + "|" + seen + "|" + hidden;
			if (state == _entryState) return;
			_entryState = state;
			IdleLog.Info($"Loadout search: \"{typed}\" - {seen} entries in the list, {hidden} hidden.");
		}

		private static string _entryState = "";

		private static void SkillingSearch() {
			if (_skilling == null || !_skilling.gameObject.activeInHierarchy) {
				if (Time.unscaledTime < _nextSkillingFind) return;
				_nextSkillingFind = Time.unscaledTime + 1f;
				_skilling = null;
				foreach (var found in Resources.FindObjectsOfTypeAll<LoadoutsPopup>())
					if (found != null && found.gameObject.scene.IsValid() && found.gameObject.activeInHierarchy) { _skilling = found; break; }
				if (_skilling == null) return;
				IdleLog.Info("Loadout search: the Loadouts popup is open.");
				_search = null;
				_searched = "";
			}
			var popup = _skilling;
			if (_search == null) {
				var dropdown = popup._loadoutDropdown != null ? popup._loadoutDropdown.GetComponent<RectTransform>() : null;
				var source = popup._activeLoadoutInputField;
				if (dropdown == null || source == null) {
					if (!_saidMissing) { _saidMissing = true; IdleLog.Warn($"Loadout search: the popup's list ({dropdown != null}) or name box ({source != null}) wasn't found."); }
					return;
				}
				var existing = dropdown.parent.Find(SearchName);
				if (existing != null) _search = existing.GetComponent<TMP_InputField>();
				if (_search == null && existing != null) {
					if (!_saidMissing) { _saidMissing = true; IdleLog.Warn("Loadout search: the box is there but its text field is gone."); }
					return;
				}
				if (_search == null) {
					var copy = UnityEngine.Object.Instantiate(source.gameObject, dropdown.parent, false);
					copy.name = SearchName;
					var field = copy.GetComponent<TMP_InputField>();
					// The copy must not do what the name box does.
					field.onValueChanged = new TMP_InputField.OnChangeEvent();
					field.onEndEdit = new TMP_InputField.SubmitEvent();
					field.onSubmit = new TMP_InputField.SubmitEvent();
					field.onDeselect = new TMP_InputField.SelectionEvent();
					field.onSelect = new TMP_InputField.SelectionEvent();
					foreach (var other in copy.GetComponents<MonoBehaviour>()) {
						if (other == null || other.TryCast<TMP_InputField>() != null) continue;
						var space = other.GetIl2CppType().Namespace ?? "";
						if (!space.StartsWith("TMPro") && !space.StartsWith("UnityEngine")) UnityEngine.Object.Destroy(other);
					}
					field.characterLimit = 40;
					field.text = "";
					var hint = field.placeholder != null ? field.placeholder.TryCast<TMP_Text>() : null;
					if (hint != null) hint.text = "Search loadouts...";
					else {
						var made = global::IdlePlus.Calculator.CraftCalculatorPopup.Text("Hint", field.textViewport != null ? field.textViewport : copy.transform, "Search loadouts...", 18, TextAlignmentOptions.Left);
						made.color = new Color(1f, 1f, 1f, 0.45f);
						made.fontStyle = FontStyles.Italic;
						var fill = made.rectTransform;
						fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one; fill.offsetMin = Vector2.zero; fill.offsetMax = Vector2.zero;
						field.placeholder = made;
					}
					field.interactable = true;
					field.readOnly = false;
					var rect = copy.GetComponent<RectTransform>();
					rect.anchorMin = dropdown.anchorMin;
					rect.anchorMax = dropdown.anchorMax;
					rect.pivot = dropdown.pivot;
					rect.sizeDelta = dropdown.sizeDelta;
					rect.anchoredPosition = dropdown.anchoredPosition + new Vector2(0, dropdown.rect.height + 6f);
					_search = field;

					// And a way to the best gear for a skill, above the loadout's name.
					try {
						var name = source.GetComponent<RectTransform>();
						var best = LoadoutWindow.MakeButton("IdlePlusBestLoadouts", name.parent, "Best loadouts", () => SkillLoadoutWindow.Show());
						best.anchorMin = name.anchorMin;
						best.anchorMax = name.anchorMax;
						best.pivot = name.pivot;
						best.sizeDelta = name.sizeDelta;
						best.anchoredPosition = name.anchoredPosition + new Vector2(0, name.rect.height + 6f);
					} catch (Exception e) { IdleLog.Error("Loadout search: the Best loadouts button could not be added.", e); }
					IdleLog.Info($"Loadout search: box placed at {rect.anchoredPosition} above the list ({dropdown.anchoredPosition}, {dropdown.rect.width:0}x{dropdown.rect.height:0}) in {dropdown.parent.name}" +
					             (dropdown.parent.GetComponent<UnityEngine.UI.LayoutGroup>() != null ? ", which lays its children out itself." : "."));
				}
			}
			var typed = (_search.text ?? "").Trim();
			if (typed.Length == 0 && _searched.Length == 0) return;
			if (typed == _searched && Time.unscaledTime < _nextEntries) return;
			_nextEntries = Time.unscaledTime + 0.3f;
			_searched = typed;
			FilterEntries(popup, typed);
			var tiles = popup._spawnedInventoryItems;
			for (var i = 0; tiles != null && i < tiles.Count; i++) {
				var tile = tiles[i];
				if (tile == null || tile.Item == null) continue;
				var show = typed.Length == 0 || (GearAdvisor.ItemName(tile.Item) ?? "").IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0;
				if (tile.gameObject.activeSelf != show) tile.gameObject.SetActive(show);
			}
		}

		// What is typed in the name box on the combat loadouts popup also filters the list under
		// it: by the loadout's name and by the names of the gear in it.
		private static float _nextFilter;

		private static void FilterLoadouts() {
			var popup = LoadoutWindow.Popup;
			if (popup == null || !popup.gameObject.activeInHierarchy || popup._loadoutNameInputField == null) { _filter = ""; return; }
			var typed = (popup._loadoutNameInputField.text ?? "").Trim();
			if (typed.Length == 0 && _filter.Length == 0) return;
			if (typed == _filter && Time.unscaledTime < _nextFilter) return;
			_nextFilter = Time.unscaledTime + 1f;
			_filter = typed;
			foreach (var entry in popup.GetComponentsInChildren<UICombatLoadoutEntry>(true)) {
				if (entry == null || entry._loadout == null) continue;
				var show = typed.Length == 0 || (entry._loadout.Name ?? "").IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0;
				var items = entry._loadout.Items;
				for (var i = 0; !show && items != null && i < items.Count; i++)
					if (ItemDatabase.ItemList.TryGetValue(items[i], out var item) && item != null &&
					    (GearAdvisor.ItemName(item) ?? "").IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0) show = true;
				if (entry.gameObject.activeSelf != show) entry.gameObject.SetActive(show);
			}
		}

		#endregion
	}
}
