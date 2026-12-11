using System;
using System.Collections.Generic;
using System.IO;
using Databases;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Player;
using PlayerMarket;
using Popups.LevelUp;
using UI;
using UnityEngine;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Small things that only change what is drawn: how solid the notices are,
	/// when the quest bubble shows, and the items looked up last on the market.
	/// </summary>
	public static class SmallTouches {

		private static float _next, _nextSlow;

		public static void Tick() {
			if (Time.unscaledTime < _next) return;
			_next = Time.unscaledTime + 0.15f;
			try { QuestBadge(); } catch (Exception e) { Once("quest", e); }
			try { Recents(); } catch (Exception e) { Once("recents", e); }
			try { PetInsight.Tick(); } catch (Exception e) { Once("pets", e); }
			try { RitualPower(); } catch (Exception e) { Once("ritual", e); }
			try { Tallies.Tick();
			try { global::IdlePlus.Records.DropLog.Tick(); } catch (System.Exception e) { Once("drop history", e); } } catch (Exception e) { Once("tallies", e); }
		}

		private static readonly HashSet<string> Logged = new HashSet<string>();
		internal static void Once(string what, Exception e) {
			if (Logged.Add(what)) IdleLog.Error("Small touches (" + what + ") failed.", e);
		}

		#region Notices

		private static CanvasGroup _layer;
		private static int _applied = -1;
		private static readonly HashSet<int> ToastParents = new HashSet<int>();

		public static void Notices() {
			if (Time.unscaledTime < _nextSlow) return;
			_nextSlow = Time.unscaledTime + 1f;
			try {
				var want = Opacity.Notices;
				if (_layer == null) {
					if (want >= 100) return;
					var holder = GameObject.Find("TopCanvas/Animations");
					if (holder == null) return;
					_layer = holder.GetComponent<CanvasGroup>();
					if (_layer == null) _layer = holder.AddComponent<CanvasGroup>();
					_applied = -1;
				}
				if (_applied != want) {
					_layer.alpha = want / 100f;
					_applied = want;
					IdleLog.Info($"Notices drawn at {want}%.");
				}
				// Level-up notices live elsewhere: fade what holds them, as they fade themselves in and out.
				foreach (var toast in Resources.FindObjectsOfTypeAll<LevelUpToast>()) {
					if (toast == null || !toast.gameObject.scene.IsValid()) continue;
					var parent = toast.transform.parent;
					if (parent == null || parent.GetComponent<Canvas>() != null) continue;
					var group = parent.GetComponent<CanvasGroup>();
					if (group == null) {
						if (want >= 100) continue;
						group = parent.gameObject.AddComponent<CanvasGroup>();
						if (ToastParents.Add(parent.GetInstanceID())) IdleLog.Info("Notices: level-up notices are held by " + parent.name + ".");
					}
					if (!ToastParents.Contains(parent.GetInstanceID())) continue;
					group.alpha = want / 100f;
				}
			} catch (Exception e) { Once("notices", e); }
		}

		#endregion

		#region Ritual power in combat

		private const string RitualName = "IdlePlusRitualPower";
		private static Transform _counters;
		private static GameObject _ritual;
		private static TMPro.TextMeshProUGUI _ritualText;
		private static long _ritualShown = -1;
		private static float _nextCounters;

		private static HashSet<string> _spirits;

		// Ritual power only matters while fighting a spirit summoned by an invocation ritual.
		private static bool InvocationFight() {
			try {
				var fights = global::Combat.CombatStateManager.Instance;
				var enemy = fights != null && fights.IsInCombat ? fights.ActiveTask : null;
				if (enemy == null) return false;
				if (enemy.Skill == global::Scripts.Shared.Data.Content.Skills.Skill.Invocation) return true;
				Spirits();
				return _spirits != null && !string.IsNullOrEmpty(enemy.Name) && _spirits.Contains(enemy.Name);
			} catch { return false; }
		}

		// The names of every spirit a ritual can summon, from the game's own task list.
		private static void Spirits() {
			if (_spirits != null && _spirits.Count > 0) return;
			var tasks = global::Databases.TaskDatabase.Tasks;
			if (tasks == null) return;
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var enemies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var byType in tasks) {
				if (byType.Value == null) continue;
				foreach (var entry in byType.Value) {
					var task = entry.Value;
					if (task == null) continue;
					if (task.EnemyHealth > 0 && !string.IsNullOrEmpty(task.Name)) enemies.Add(task.Name);
					var data = task.InvocationData;
					var spirits = data != null && data.SpiritsData != null ? data.SpiritsData.Spirits : null;
					if (spirits == null) continue;
					foreach (var spirit in spirits)
						if (spirit != null && !string.IsNullOrEmpty(spirit.Name)) names.Add(spirit.Name);
				}
			}
			_spirits = names;
			if (names.Count == 0) return;
			var matched = 0;
			foreach (var name in names) if (enemies.Contains(name)) matched++;
			IdleLog.Info("Ritual power counter: " + names.Count + " invocation spirits known, " + matched + " match an enemy by name.");
		}

		private static void RitualPower() {
			if (!ModSettings.Features.RitualPowerInCombat.Value) {
				if (_ritual != null && _ritual.activeSelf) _ritual.SetActive(false);
				return;
			}
			try { Spirits(); } catch { /* the task list is not loaded yet */ }
			if (_counters == null) {
				if (Time.unscaledTime < _nextCounters) return;
				_nextCounters = Time.unscaledTime + 3f;
				foreach (var counter in Resources.FindObjectsOfTypeAll<global::Combat.CombatKeyCounter>()) {
					if (counter == null || !counter.gameObject.scene.IsValid()) continue;
					_counters = counter.transform.parent;
					var made = UnityEngine.Object.Instantiate(counter.gameObject, _counters, false);
					made.name = RitualName;
					var own = made.GetComponent<global::Combat.CombatKeyCounter>();
					if (own != null) UnityEngine.Object.DestroyImmediate(own);
					var icon = made.transform.Find("KeyIcon");
					if (icon != null) icon.gameObject.SetActive(false);
					_ritualText = made.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
					if (_ritualText != null) { _ritualText.richText = true; _ritualText.enableWordWrapping = false; }
					_ritual = made;
					_ritualShown = -1;
					IdleLog.Info("Ritual power counter added to the combat screen.");
					break;
				}
				if (_counters == null) return;
			}
			if (!_counters.gameObject.activeInHierarchy || _ritualText == null) return;
			var data = PlayerData.Instance;
			var coffer = data != null && data.Invocation != null ? data.Invocation.Coffer : null;
			var power = coffer != null ? coffer.RitualPower : 0;
			var show = power > 0 && InvocationFight();
			if (_ritual.activeSelf != show) _ritual.SetActive(show);
			if (!show || power == _ritualShown) return;
			_ritualShown = power;
			_ritualText.text = "<color=#C9A0FF>RP</color> " + power.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
		}

		#endregion

		#region Quest bubble

		private static QuestsHeaderButtonLogic _questsButton;
		private static PlayerQuests _quests;
		private static int _badgeMode;

		private static void QuestBadge() {
			var mode = ModSettings.Features.QuestBadge.Value;
			if (mode == 0 && _badgeMode == 0) return;
			if (_questsButton == null) _questsButton = UnityEngine.Object.FindObjectOfType<QuestsHeaderButtonLogic>();
			if (_quests == null) _quests = UnityEngine.Object.FindObjectOfType<PlayerQuests>();
			if (_questsButton == null || _quests == null) return;
			var bubble = _questsButton._questsNotification;
			if (bubble == null) return;
			bool show;
			if (mode == 2) show = false;
			else if (mode == 1) show = Claimable(_quests._dailyQuests) || Claimable(_quests._weeklyQuests);
			else show = _quests.HasAvailableQuests(); // back to the game's own rule
			if (bubble.activeSelf != show) bubble.SetActive(show);
			if (_badgeMode != mode) IdleLog.Info($"Quest bubble: mode {mode}, shown {show}.");
			_badgeMode = mode;
		}

		private static bool Claimable(Il2CppSystem.Collections.Generic.List<QuestEntryInfo> quests) {
			if (quests == null) return false;
			for (var i = 0; i < quests.Count; i++) {
				var quest = quests[i];
				if (quest != null && quest.IsCompleted && !quest.IsClaimed) return true;
			}
			return false;
		}

		#endregion

		#region Items looked up last on the market

		private const int Kept = 10;
		private static readonly List<int> Recent = new List<int>();
		private static string _recentFor;
		private static PlayerMarketPage _market;
		private static int _lastSeen = -1;
		private static bool _shown;

		private static string RecentFile(string name) {
			var safe = new System.Text.StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "market-recent-" + safe + ".txt");
		}

		private static void Recents() {
			if (!ModSettings.Features.MarketRecents.Value) return;
			var data = PlayerData.Instance;
			if (data == null || string.IsNullOrEmpty(data.Username)) return;
			if (_recentFor != data.Username) {
				_recentFor = data.Username;
				Recent.Clear();
				var text = SharedFiles.ReadAllText(RecentFile(_recentFor));
				if (text != null)
					foreach (var part in text.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
						if (int.TryParse(part, out var id) && !Recent.Contains(id)) Recent.Add(id);
			}
			if (_market == null) _market = UnityEngine.Object.FindObjectOfType<PlayerMarketPage>();
			if (_market == null || !_market.gameObject.activeInHierarchy) return;

			// What the player has open on the offers page is what they looked up.
			var search = _market._searchPage;
			if (search != null && search.gameObject.activeInHierarchy && search._selectedItem != null) {
				var id = search._selectedItem.ItemId;
				if (id != _lastSeen) {
					_lastSeen = id;
					Recent.Remove(id);
					Recent.Insert(0, id);
					while (Recent.Count > Kept) Recent.RemoveAt(Recent.Count - 1);
					SharedFiles.WriteAllText(RecentFile(_recentFor), string.Join(" ", Recent));
				}
			}
			if (Recent.Count == 0) return;

			foreach (var panel in _market.GetComponentsInChildren<ItemSuggestionPanel>(false)) {
				if (panel == null || !panel.gameObject.activeInHierarchy) continue;
				var field = panel._itemSearchInputField;
				var entries = panel._itemResultEntries;
				if (field == null || entries == null || entries.Length == 0) continue;
				if (!string.IsNullOrEmpty(field.text)) { _shown = false; continue; }
				var first = entries[0];
				var item0 = Item(Recent[0]);
				if (first == null || item0 == null) continue;
				if (_shown && first.gameObject.activeSelf && first._item != null && first._item.ItemId == item0.ItemId) continue;
				var owned = panel._playerOwnedItems;
				var used = 0;
				for (var i = 0; i < Recent.Count && used < entries.Length; i++) {
					var item = Item(Recent[i]);
					var entry = entries[used];
					if (item == null || entry == null) continue;
					entry.Setup(panel, item, owned != null && owned.Contains(item));
					entry.gameObject.SetActive(true);
					used++;
				}
				for (var i = used; i < entries.Length; i++)
					if (entries[i] != null && entries[i].gameObject.activeSelf) entries[i].gameObject.SetActive(false);
				if (!_shown) IdleLog.Info($"Market: listed {used} items looked up last.");
				_shown = true;
			}
		}

		private static Item Item(int id) {
			return ItemDatabase.ItemList.TryGetValue(id, out var item) ? item : null;
		}

		#endregion
	}
}
