using System;
using System.Collections.Generic;
using Assets.Scripts.Tasks;
using Combat;
using Databases;
using HarmonyLib;
using IdlePlus.TexturePack;
using IdlePlus.Utilities;
using Popups;
using Tasks;
using UnityEngine;

namespace IdlePlus.Patches.Combat {

	/// <summary>
	/// A texture pack's monster pictures were only used on the combat page's
	/// cards and in the fight itself. These cover the other places a monster's
	/// picture is shown: the screen you get after clicking a monster (before
	/// the fight starts), the monsters listed on the exterminating page, and
	/// the kill goal counter.
	/// </summary>
	[HarmonyPatch]
	public static class MonsterPicturePatches {

		// Which area each monster belongs to, by name. Packs file pictures under the area.
		private static Dictionary<string, string> _areas;
		private static bool _loggedError;

		/// <summary>The active pack's picture for a monster, or null if it has none.</summary>
		public static Sprite For(string name, string area = null) {
			var pack = TexturePackManager.CurrentPack;
			if (pack == null || string.IsNullOrEmpty(name)) return null;
			if (string.IsNullOrEmpty(area)) area = AreaOf(name);
			return string.IsNullOrEmpty(area) ? null : pack.TryGetCombatSprite(area, name);
		}

		private static string AreaOf(string name) {
			if (_areas == null || _areas.Count == 0) {
				var areas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				var tasks = TaskDatabase.Tasks;
				if (tasks != null)
					foreach (var byType in tasks) {
						if (byType.Value == null) continue;
						foreach (var entry in byType.Value) {
							var task = entry.Value;
							if (task == null || string.IsNullOrEmpty(task.Name) || task.EnemyHealth <= 0) continue;
							var area = task.IdentifiableType;
							areas[task.Name] = string.IsNullOrEmpty(area) ? "clan_boss" : area;
						}
					}
				_areas = areas;
			}
			return _areas.TryGetValue(name, out var found) ? found : null;
		}

		private static void Apply(UnityEngine.UI.Image image, string name, string area = null) {
			try {
				if (image == null) return;
				var sprite = For(name, area);
				if (sprite != null) image.sprite = sprite;
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Couldn't apply a texture pack's monster picture.", e);
			}
		}

		// The window with a monster's details and loot (clicking the monster before a fight, and
		// elsewhere): the pack's picture, and how many of it this character has killed.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(global::World.WorldEnemyPopup), nameof(global::World.WorldEnemyPopup.Fill))]
		private static void PostfixWorldEnemy(global::World.WorldEnemyPopup __instance, JobTask task) {
			if (task == null || __instance == null) return;
			Apply(__instance._picture, task.Name, task.IdentifiableType);
			try {
				var lines = __instance._lines;
				var kills = global::IdlePlus.Records.DropLog.KillsOf(task.TaskId);
				if (lines != null && kills > 0 && (lines.text == null || lines.text.IndexOf("Kills: ", StringComparison.Ordinal) < 0))
					lines.text = (lines.text ?? "").TrimEnd() + "\nKills: " + kills.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
				var dry = global::IdlePlus.Records.DropLog.DryLines(task);
				if (lines != null && dry != null && lines.text != null && lines.text.IndexOf("<size=80%>", StringComparison.Ordinal) < 0)
					lines.text = lines.text.TrimEnd() + "\n<size=80%><color=#B8BECC>" + dry + "</color></size>";
			} catch { /* the window keeps the game's own lines */ }
		}

		// The loot window of an enemy: under each chance below 1% the odds as "1 in N", and under
		// each below 2% how many kills it has been since that item last dropped.
		private static readonly System.Text.RegularExpressions.Regex Chance =
			new System.Text.RegularExpressions.Regex(@"([\d.,]+)\s*%", System.Text.RegularExpressions.RegexOptions.Compiled);
		private static Dictionary<string, int> _enemies;
		private static bool _toldLoot;

		private static int EnemyNamed(string name) {
			if (string.IsNullOrEmpty(name)) return -1;
			if (_enemies == null) {
				_enemies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
				var tasks = TaskDatabase.Tasks;
				if (tasks != null)
					foreach (var byType in tasks) {
						if (byType.Key != IdleMMOServer.Scripts.Shared.Tasks.TaskType.Combat || byType.Value == null) continue;
						foreach (var pair in byType.Value) {
							var task = pair.Value;
							if (task == null) continue;
							foreach (var known in new[] { task.Name, global::IdlePlus.Webhooks.BossDrops.Spaced(task.Name), global::IdlePlus.BestInSlot.GearAdvisor.EnemyName(task) })
								if (!string.IsNullOrEmpty(known) && !_enemies.ContainsKey(known)) _enemies[known] = task.TaskId;
						}
					}
			}
			return _enemies.TryGetValue(name.Trim(), out var id) ? id : -1;
		}

		private const float Room = 34f;
		private static bool _toldLayout;

		// The mod's own two lines under an item in the loot window, made on first use. The rows of
		// the window are spread a little so the lines have somewhere to go.
		private static TMPro.TextMeshProUGUI Under(LootInfoItem entry, TMPro.TextMeshProUGUI like) {
			if (entry == null || like == null || entry._itemImage == null) return null;
			var found = entry.transform.Find("IdlePlusOdds");
			if (found != null) return found.GetComponent<TMPro.TextMeshProUGUI>();

			var holder = new GameObject("IdlePlusOdds");
			var rect = holder.AddComponent<RectTransform>();
			rect.SetParent(entry.transform, false);
			holder.AddComponent<UnityEngine.UI.LayoutElement>().ignoreLayout = true;
			var text = holder.AddComponent<TMPro.TextMeshProUGUI>();
			text.font = like.font;
			text.fontSharedMaterial = like.fontSharedMaterial;
			text.enableAutoSizing = false;
			text.fontSize = 15;
			text.alignment = TMPro.TextAlignmentOptions.Top;
			text.enableWordWrapping = false;
			text.overflowMode = TMPro.TextOverflowModes.Overflow;
			text.raycastTarget = false;
			text.richText = true;
			text.lineSpacing = -18;
			text.color = new Color(0.85f, 0.86f, 0.90f, 1f);
			rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
			rect.pivot = new Vector2(0.5f, 1f);
			rect.sizeDelta = new Vector2(130, Room);
			rect.anchoredPosition = new Vector2(0, -2);

			var group = entry.transform.parent != null ? entry.transform.parent.GetComponent<UnityEngine.UI.LayoutGroup>() : null;
			if (group != null && group.transform.Find("IdlePlusSpread") == null) {
				var mark = new GameObject("IdlePlusSpread");
				mark.transform.SetParent(group.transform, false);
				mark.AddComponent<RectTransform>();
				mark.AddComponent<UnityEngine.UI.LayoutElement>().ignoreLayout = true;
				mark.SetActive(false);
				var grid = group.TryCast<UnityEngine.UI.GridLayoutGroup>();
				if (grid != null) grid.spacing = new Vector2(grid.spacing.x, grid.spacing.y + Room);
				var padding = group.padding;
				padding.bottom += (int)Room;
				group.padding = padding;
			}
			if (!_toldLayout) {
				_toldLayout = true;
				var entryRect = entry.GetComponent<RectTransform>();
				IdleLog.Info("Loot window: entry " + (entryRect != null ? entryRect.rect.ToString() : "?") + ", rows held by " +
				             (group != null ? group.GetIl2CppType().Name : "no layout group") + ".");
			}
			return text;
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(LootInfoPopup), nameof(LootInfoPopup.ShowLoot))]
		private static void PostfixLoot(LootInfoPopup __instance, string __0) {
			try {
				if (__instance == null || __instance._items == null) return;
				var enemy = EnemyNamed(__0);
				if (enemy < 0 && __instance._nameText != null) enemy = EnemyNamed(__instance._nameText.text);
				foreach (var entry in __instance._items) {
					if (entry == null || !entry.gameObject.activeSelf) continue;
					var label = entry._chanceText;
					var under = Under(entry, label);
					if (under != null) under.text = "";
					if (label == null || string.IsNullOrEmpty(label.text)) continue;
					var plain = System.Text.RegularExpressions.Regex.Replace(label.text, "<[^>]+>", "");
					var found = Chance.Matches(plain);
					if (found.Count == 0) continue;
					// The last figure is the player's own chance, after boosts.
					if (!double.TryParse(found[found.Count - 1].Groups[1].Value.Replace(",", "."), System.Globalization.NumberStyles.Float,
						    System.Globalization.CultureInfo.InvariantCulture, out var chance) || chance <= 0) continue;
					var more = "";
					if (chance < 1) more += "1 in " + Math.Round(100.0 / chance).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
					if (chance < 2 && enemy >= 0 && entry.Item != null) {
						var since = global::IdlePlus.Records.DropLog.Since(enemy, entry.Item.ItemId);
						if (since >= 0) more += (more.Length > 0 ? "\n" : "") + "<color=#B8BECC>dry " + since.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + "</color>";
					}
					if (under != null) under.text = more;
				}
			} catch (Exception e) {
				if (_toldLoot) return;
				_toldLoot = true;
				IdleLog.Error("Loot window: the odds could not be added.", e);
			}
		}

		// A storage's window: what everything kept in it is worth, after its title. Tradeable items
		// at their cheapest market price, the rest at what the shop pays.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(PlayerStoragePopup), nameof(PlayerStoragePopup.RefreshStoredItems))]
		private static void PostfixStorage(PlayerStoragePopup __instance) {
			try {
				var title = __instance != null ? __instance._titleText : null;
				var stored = __instance != null ? __instance._storedEntries : null;
				if (title == null || stored == null) return;
				double worth = 0;
				for (var i = 0; i < stored.Count; i++) {
					var entry = stored[i];
					if (entry == null || !entry.gameObject.activeSelf || entry.Item == null) continue;
					var price = global::IdlePlus.IdleClansAPI.OldIdleAPI.GetMarketEntry(entry.Item);
					double each = price != null && price.LowestSellPrice > 0 && !entry.Item.CanNotBeTraded ? price.LowestSellPrice : entry.Item.BaseValue;
					worth += each * entry.ItemAmount;
				}
				var text = title.text ?? "";
				var cut = text.IndexOf("  <size=60%>", StringComparison.Ordinal);
				if (cut >= 0) text = text.Substring(0, cut);
				if (worth > 0)
					text += "  <size=60%><color=#FFD060>worth " + (worth >= 1e9 ? (worth / 1e9).ToString("0.##") + "B" : worth >= 1e6 ? (worth / 1e6).ToString("0.##") + "M"
						: worth >= 1e4 ? (worth / 1e3).ToString("0.#") + "K" : worth.ToString("N0")) + "</color></size>";
				if (title.text != text) title.text = text;
			} catch { /* the window keeps its own title */ }
		}

		// The screen shown after clicking a monster, before the fight starts.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITaskCombatLobby), nameof(UITaskCombatLobby.Setup))]
		private static void PostfixLobby(UITaskCombatLobby __instance, JobTask task) {
			if (task != null) Apply(__instance._iconImage, task.Name, task.IdentifiableType);
		}

		// The monsters listed under each expert on the exterminating page.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(ExterminatingMonsterEntry), nameof(ExterminatingMonsterEntry.Setup))]
		private static void PostfixExterminatingEntry(ExterminatingMonsterEntry __instance, ExterminatingAssignment assignment) {
			if (assignment != null) Apply(__instance._iconImage, assignment.MonsterName);
		}

		// The "kills towards your goal" counter in a fight.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(CombatKillGoalCounter), nameof(CombatKillGoalCounter.Setup))]
		private static void PostfixKillGoal(CombatKillGoalCounter __instance, JobTask task) {
			if (task != null) Apply(__instance._enemyIcon, task.Name, task.IdentifiableType);
		}
	}
}
