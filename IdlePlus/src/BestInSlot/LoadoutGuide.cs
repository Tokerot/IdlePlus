using System;
using System.Collections.Generic;
using Databases;
using Equipment;
using IdleMMOServer.Scripts.Shared.Data.Items;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using Player;
using Player.Inventory;
using Popups;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// Walks the player through making a loadout in the game's own screens: it outlines the
	/// button or slot to press next and says what to do in a small box in the corner. It only
	/// draws outlines. Every press is the player's own; nothing is clicked or sent for them.
	/// </summary>
	public static class LoadoutGuide {

		private static readonly Color Next = new Color(1f, 0.85f, 0.2f, 1f);
		private static readonly Color Wrong = new Color(1f, 0.25f, 0.25f, 1f);
		private static readonly Color Pick = new Color(0.36f, 0.9f, 0.36f, 1f);

		private class Frame {
			public RectTransform Root;
			public readonly Image[] Edges = new Image[4];
		}

		public static bool Active { get; private set; }

		private static Dictionary<EquipmentSlot, Item> _set;
		private static List<LoadoutAdvisor.Target> _for;
		private static readonly System.Text.RegularExpressions.Regex Tags = new System.Text.RegularExpressions.Regex("<[^>]+>");
		private static readonly HashSet<int> Before = new HashSet<int>();
		private static int _id = -1;
		private static bool _made;
		private static GameObject _frames, _corner;
		private static TextMeshProUGUI _text;
		private static readonly List<Frame> Pool = new List<Frame>();
		private static readonly List<RectTransform> Marked = new List<RectTransform>();
		private static readonly List<Color> Colours = new List<Color>();
		private static readonly List<RectTransform> Within = new List<RectTransform>(); // a scrolling list it must be in view of
		private static float _nextLook;
		private static string _step;
		private static bool _loggedError;

		/// <summary>Starts guiding towards a loadout holding this set.</summary>
		// A skilling loadout: the same outlines on the game's other loadouts screen.
		private static bool _skilling;
		private static string _skillName, _loadoutName;
		private static IdleMMOServer.Scripts.Shared.Tasks.TaskType _taskType;

		/// <summary>Starts guiding towards a skilling loadout holding this set, set for this skill.</summary>
		private static bool _notice;

		/// <summary>Shows a short note where the guide would be, for a few seconds.</summary>
		public static void Notice(string text) {
			if (_frames == null) Build();
			Restore();
			Marked.Clear(); Colours.Clear(); Within.Clear();
			_notice = true;
			_step = null;
			_text.text = text;
			_frames.SetActive(true);
			_corner.SetActive(true);
			Active = true;
			_doneAt = Time.unscaledTime;
			IdleLog.Info("Loadout guide: already done, not started.");
		}

		public static void BeginSkilling(Dictionary<EquipmentSlot, Item> set, string skillName, IdleMMOServer.Scripts.Shared.Tasks.TaskType taskType) {
			// Already made and set for the skill, as last seen: say so and leave it there.
			if (KnownLoadouts.Assigned.TryGetValue(taskType.ToString(), out var setFor) && !string.IsNullOrEmpty(setFor))
				foreach (var known in KnownLoadouts.Skilling.Values) {
					if (!string.Equals(known.Name, setFor, StringComparison.OrdinalIgnoreCase)) continue;
					var belt = false;
					foreach (var id in known.Items)
						if (ItemDatabase.ItemList.TryGetValue(id, out var held) && held != null && held.EquipmentSlot == EquipmentSlot.Belt) belt = true;
					var all = true;
					foreach (var item in set.Values)
						if (item != null && !known.Items.Contains(item.ItemId) && !(belt && item.EquipmentSlot == EquipmentSlot.Belt)) all = false;
					if (!all) break;
					Notice($"<color=#7CD67C>Nothing to do: <b>{known.Name}</b> already holds your best {skillName} gear and is what {skillName} auto-equips.</color>");
					return;
				}
			_notice = false;
			_set = new Dictionary<EquipmentSlot, Item>(set);
			_for = new List<LoadoutAdvisor.Target>();
			_skilling = true;
			_skillName = skillName;
			_taskType = taskType;
			_loadoutName = null;
			_step = null;
			_nextLook = 0f;
			if (_frames == null) Build();
			_frames.SetActive(true);
			_corner.SetActive(true);
			Active = true;
			IdleLog.Info($"Loadout guide started for a {skillName} loadout of {_set.Count} items.");
		}

		private static T Open<T>() where T : Component {
			foreach (var found in Resources.FindObjectsOfTypeAll<T>())
				if (found != null && found.gameObject.scene.IsValid() && found.gameObject.activeInHierarchy) return found;
			return null;
		}

		private static void LookSkilling() {
			// Setting it for the skill, on the screen behind the configure button.
			var config = Open<Popups.LoadoutsTaskConfigurationPopup>();
			if (config != null) {
				Popups.LoadoutAutoConfigEntry entry = null;
				var entries = config._instantiedEntries;
				if (entries != null && entries.ContainsKey(_taskType)) entry = entries[_taskType];
				if (entry == null || entry._loadoutDropdown == null) {
					Say("norow", $"There is no row for {_skillName} here. Press X to stop.");
					return;
				}
				var chosen = "";
				try { chosen = Clean(entry._loadoutDropdown.GetCurrentlySelectedItemName); } catch { /* none chosen */ }
				if (_loadoutName != null && string.Equals(chosen, _loadoutName, StringComparison.OrdinalIgnoreCase)) {
					KnownLoadouts.Assigned[_taskType.ToString()] = _loadoutName;
					Say("done", $"<color=#7CD67C><b>{_loadoutName}</b> is made and set for {_skillName}.</color> This closes by itself in a moment.");
					return;
				}
				if (_loadoutName == null) {
					Mark(entry, Wrong);
					Say("assign", $"<b>4.</b> In the row for <b>{_skillName}</b>, outlined in red, choose the loadout you just saved.");
					return;
				}
				var name = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				Add(name, _loadoutName);
				// Only the list of this skill's own row counts, and only while it is open.
				if (MarkRows(name, null, true, entry._loadoutDropdown.transform) != null) {
					Say("assign", $"<b>4.</b> Choose <b>{_loadoutName}</b>, outlined in green.");
					return;
				}
				Mark(entry._loadoutDropdown, Wrong);
				Say("assign", $"<b>4.</b> Open the list in the row for <b>{_skillName}</b>, outlined in red, and choose <b>{_loadoutName}</b>.");
				return;
			}

			var popup = Open<Popups.LoadoutsPopup>();
			if (popup == null) {
				Say("closed", _loadoutName == null
					? "Open <b>Loadouts</b> (by your equipment) to carry on."
					: $"Open <b>Loadouts</b> and press its configure button to set <b>{_loadoutName}</b> for {_skillName}.");
				return;
			}

			var index = popup._activeLoadoutIndex;
			var names = popup._loadoutNames;
			if (names != null && index >= 0 && index < names.Count && !string.IsNullOrEmpty(names[index])) _loadoutName = Clean(names[index]);
			else if (popup._activeLoadoutInputField != null) _loadoutName = Clean(popup._activeLoadoutInputField.text);

			// What the loadout on screen holds against what it should hold.
			var holds = new HashSet<int>();
			Il2CppSystem.Collections.Generic.HashSet<Item> items = null;
			if (popup._loadoutsBeingEdited != null && popup._loadoutsBeingEdited.ContainsKey(index)) items = popup._loadoutsBeingEdited[index];
			else if (popup._loadouts != null && popup._loadouts.ContainsKey(index)) items = popup._loadouts[index];
			if (items != null) foreach (var item in items) if (item != null) holds.Add(item.ItemId);

			// Any belt carries the tools: a loadout that has one needs no other.
			var hasBelt = false;
			foreach (var id in holds)
				if (ItemDatabase.ItemList.TryGetValue(id, out var held) && held != null && held.EquipmentSlot == EquipmentSlot.Belt) hasBelt = true;
			var missing = new Dictionary<int, Item>();
			foreach (var item in _set.Values)
				if (item != null && !holds.Contains(item.ItemId) && !(hasBelt && item.EquipmentSlot == EquipmentSlot.Belt)) missing[item.ItemId] = item;
			// While the player is searching the list themself, nothing is hidden.
			var searching = !string.IsNullOrEmpty(global::IdlePlus.Patches.Inventory.ItemInsight.SearchText);
			if (missing.Count > 0) {
				var shown = new HashSet<int>();
				// The loadout has no belt: any belt the player owns will do, so all are offered.
				var anyBelt = false;
				foreach (var item in missing.Values) if (item.EquipmentSlot == EquipmentSlot.Belt) anyBelt = true;
				var spawned = popup._spawnedInventoryItems;
				for (var i = 0; spawned != null && i < spawned.Count; i++) {
					var tile = spawned[i];
					if (tile == null || !tile.gameObject.activeInHierarchy) continue;
					if (tile.Item != null && anyBelt && tile.Item.EquipmentSlot == EquipmentSlot.Belt) { Mark(tile, Pick); if (missing.ContainsKey(tile.Item.ItemId)) shown.Add(tile.Item.ItemId); continue; }
					if (tile.Item == null || !missing.ContainsKey(tile.Item.ItemId)) { if (!searching) Hide(tile.gameObject); continue; }
					Mark(tile, Pick);
					shown.Add(tile.Item.ItemId);
				}
				var lines = new List<string>();
				foreach (var item in missing.Values)
					lines.Add(item.EquipmentSlot == EquipmentSlot.Belt ? "A belt: any one of those outlined"
						: GearAdvisor.ItemName(item) + (shown.Contains(item.ItemId) ? "" : " <color=#F0B44C>(not in the list here)</color>"));
				// Which loadout to change: the one on screen may be another skill's, and another may be nearer.
				var own = _taskType.ToString();
				var usedBy = new List<string>();
				foreach (var pair in KnownLoadouts.Assigned)
					if (pair.Key != own && string.Equals(pair.Value, _loadoutName, StringComparison.OrdinalIgnoreCase)) usedBy.Add(pair.Key);
				string closest = null;
				var most = _set.Count - missing.Count;
				foreach (var known in KnownLoadouts.Skilling.Values) {
					if (string.Equals(known.Name, _loadoutName, StringComparison.OrdinalIgnoreCase)) continue;
					var has = 0;
					foreach (var item in _set.Values) if (item != null && known.Items.Contains(item.ItemId)) has++;
					if (has > most) { most = has; closest = known.Name; }
				}
				var which = $"<b>1.</b> This changes the loadout chosen at the top (<b>{_loadoutName}</b>).";
				if (usedBy.Count > 0) which += $" <color=#F0B44C>It is what {string.Join(", ", usedBy)} auto-equips, so changing it changes that too.</color>";
				if (closest != null) which += $" <color=#7CD67C>Your closest is <b>{closest}</b> ({most} of {_set.Count} items already): choose it in the list at the top, outlined in yellow, to change that one instead.</color>";
				else if (usedBy.Count > 0) which += " Choose an unused one in the list at the top, outlined in yellow, to keep it.";
				else which += " Choose another there first if you'd rather keep it.";
				if (closest != null || usedBy.Count > 0) Mark(popup._loadoutDropdown, Next);
				// With that list open, the closest loadout is outlined in it.
				if (closest != null) {
					var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					Add(wanted, closest);
					MarkRows(wanted, null, true, popup._loadoutDropdown.transform);
				}
				Say("pick", which + "\n" +
				            $"<b>2.</b> Click the items outlined in green ({missing.Count} left; the rest are hidden until you have):\n" + string.Join("\n", lines));
				return;
			}

			var unsaved = false;
			try { unsaved = popup.UnsavedChangesExistInCurrentLoadout(); } catch { /* treated as saved */ }
			if (unsaved) {
				Mark(popup._saveLoadoutButton, Next);
				Say("save", $"<b>3.</b> <b>{_loadoutName}</b> holds the right items. Press save, outlined in yellow.");
				return;
			}

			// Already set for the skill, as last seen on the configure screen: nothing left to do.
			if (KnownLoadouts.Assigned.TryGetValue(_taskType.ToString(), out var setFor) && string.Equals(setFor, _loadoutName, StringComparison.OrdinalIgnoreCase)) {
				Say("done", $"<color=#7CD67C><b>{_loadoutName}</b> is made and set for {_skillName}.</color> This closes by itself in a moment.");
				return;
			}

			Button configure = null;
			foreach (var button in popup.GetComponentsInChildren<Button>(true)) {
				var calls = button.onClick;
				for (var i = 0; calls != null && i < calls.GetPersistentEventCount(); i++)
					if (calls.GetPersistentMethodName(i) == "OnConfigureButtonPressed") configure = button;
			}
			if (configure != null) Mark(configure, Next);
			Say("configure", $"<b>4.</b> <b>{_loadoutName}</b> is saved. Press the configure button{(configure != null ? ", outlined in yellow," : "")} to set it for {_skillName}.");
		}

		public static void Begin(LoadoutAdvisor.Suggestion suggestion, string existing = null, int edit = -1) {
			if (existing != null && edit < 0) {
				var left = false;
				foreach (var target in suggestion.Targets)
					if (!target.Fine && (target.Tower || CanBeSet(target.TaskId, target.Name))) left = true;
				if (!left) {
					Notice($"<color=#7CD67C>Nothing to do: <b>{existing}</b> is already made and set everywhere it is best.</color>");
					return;
				}
			}
			_notice = false;
			_skilling = false;
			_set = new Dictionary<EquipmentSlot, Item>(suggestion.Set);
			_for = new List<LoadoutAdvisor.Target>(suggestion.Targets);
			Before.Clear();
			try {
				var loadouts = PlayerData.Instance.CombatLoadouts.Loadouts;
				if (loadouts != null) foreach (var pair in loadouts) Before.Add(pair.Key);
			} catch { /* none yet */ }
			_id = -1;
			_made = false;
			// A loadout the player already has that does the job: only the assigning is left.
			try {
				var have = PlayerData.Instance.CombatLoadouts.Loadouts;
				if (existing != null && have != null)
					foreach (var pair in have)
						if (pair.Value != null && pair.Value.Name == existing) { _id = pair.Key; _made = true; break; }
			} catch { /* treated as not made */ }
			if (!_made && edit >= 0) _id = edit; // a loadout to change into this set, in place of a new one
			_step = null;
			_nextLook = 0f;
			if (_frames == null) Build();
			_frames.SetActive(true);
			_corner.SetActive(true);
			Active = true;
			IdleLog.Info($"Loadout guide started for a set of {_set.Count} items{(_made ? ", already made as " + existing : "")}.");
		}

		// While items are being picked, everything else in the list is put out of sight so the
		// ones to pick need no scrolling. It is all put back at every look and when the guide ends.
		private static readonly List<GameObject> Hidden = new List<GameObject>();

		private static void Restore() {
			foreach (var hidden in Hidden) if (hidden != null && !hidden.activeSelf) hidden.SetActive(true);
			Hidden.Clear();
		}

		private static void Hide(GameObject thing) {
			if (thing == null || !thing.activeSelf) return;
			thing.SetActive(false);
			Hidden.Add(thing);
		}

		// Hides the other rows of the lists that hold the rows marked from this place on.
		private static void HideOtherRows(int from) {
			var keep = new Dictionary<IntPtr, HashSet<IntPtr>>();
			var lists = new List<RectTransform>();
			for (var i = from; i < Marked.Count; i++) {
				var row = Marked[i];
				var scroll = row != null ? row.GetComponentInParent<ScrollRect>() : null;
				var content = scroll != null ? scroll.content : null;
				if (content == null) continue;
				Transform top = row;
				while (top != null && top.parent != content) top = top.parent;
				if (top == null) continue;
				if (!keep.TryGetValue(content.Pointer, out var kept)) { keep[content.Pointer] = kept = new HashSet<IntPtr>(); lists.Add(content); }
				kept.Add(top.Pointer);
			}
			foreach (var content in lists) {
				var kept = keep[content.Pointer];
				for (var i = 0; i < content.childCount; i++) {
					var child = content.GetChild(i);
					if (!kept.Contains(child.Pointer)) Hide(child.gameObject);
				}
			}
		}

		public static void End() {
			Active = false;
			_doneAt = -1f;
			Restore();
			Marked.Clear();
			Colours.Clear();
			Within.Clear();
			if (_frames != null) _frames.SetActive(false);
			if (_corner != null) _corner.SetActive(false);
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (!Active) return;
			try {
				if (!_notice && Time.unscaledTime >= _nextLook) {
					_nextLook = Time.unscaledTime + 0.25f;
					Look();
				}
				Draw();
				// Finished: the guide puts itself away after a few seconds.
				if (_doneAt >= 0f && Time.unscaledTime > _doneAt + 5f) { IdleLog.Info("Loadout guide: finished, closed."); End(); }
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Loadout guide failed.", e);
				End();
			}
		}

		private static float _doneAt = -1f;

		private static void Say(string step, string text) {
			if (step != "done") _doneAt = -1f;
			else if (_doneAt < 0f) _doneAt = Time.unscaledTime;
			if (_step == step + text) return;
			if (_step == null || !_step.StartsWith(step)) IdleLog.Info("Loadout guide: " + step);
			_step = step + text;
			_text.text = text;
		}

		// Works out what the player should press next, and what to outline for it.
		private static void Look() {
			_looks++;
			Restore();
			Marked.Clear();
			Colours.Clear();
			Within.Clear();

			if (_skilling) { LookSkilling(); return; }
			var store = PlayerData.Instance != null ? PlayerData.Instance.CombatLoadouts : null;
			var loadouts = store != null ? store.Loadouts : null;
			if (loadouts == null) { Say("waiting", "Waiting for the game's loadouts."); return; }
			if (_id < 0)
				foreach (var pair in loadouts)
					if (!Before.Contains(pair.Key)) { _id = pair.Key; break; }

			var popup = LoadoutWindow.Popup;
			if (popup == null || !popup.gameObject.activeInHierarchy) {
				Say("closed", "Open <b>Combat loadouts</b> to carry on.");
				return;
			}

			if (_id < 0) {
				Mark(popup._loadoutNameInputField, Next);
				Mark(popup._createLoadoutButton, Next);
				Say("create", "<b>1.</b> Type a name and press the create button. The new loadout starts as a copy of what you are wearing.");
				return;
			}
			if (!loadouts.TryGetValue(_id, out var loadout) || loadout == null) {
				Say("gone", "That loadout is gone. Press X to stop.");
				return;
			}

			// What the loadout holds now against what it should hold.
			var holds = new Dictionary<EquipmentSlot, int>();
			if (loadout.Items != null)
				for (var i = 0; i < loadout.Items.Count; i++)
					if (ItemDatabase.ItemList.TryGetValue(loadout.Items[i], out var item) && item != null)
						holds[item.EquipmentSlot] = item.ItemId;
			var wrong = new Dictionary<EquipmentSlot, Item>();
			foreach (var pair in _set)
				if (!holds.TryGetValue(pair.Key, out var has) || has != pair.Value.ItemId) wrong[pair.Key] = pair.Value;

			if (wrong.Count == 0 || _made) { Assign(popup, store, loadout); return; }

			var view = popup._detailedView;
			var open = view != null && view.gameObject.activeInHierarchy && view._loadoutId == _id;
			if (!open) {
				foreach (var entry in Resources.FindObjectsOfTypeAll<UICombatLoadoutEntry>()) {
					if (entry == null || !entry.gameObject.activeInHierarchy || entry._loadout == null || entry._loadout.Id != _id) continue;
					Button details = null;
					foreach (var button in entry.GetComponentsInChildren<Button>(true)) {
						var calls = button.onClick;
						for (var i = 0; calls != null && i < calls.GetPersistentEventCount(); i++)
							if (calls.GetPersistentMethodName(i) == "OnViewLoadoutButtonPressed") details = button;
					}
					if (details != null) Mark(details, Next); else Mark(entry, Next);
					break;
				}
				Say("details", $"<b>2.</b> Press the details button on <b>{loadout.Name}</b>. {wrong.Count} of its slots need another item.");
				return;
			}

			// The list the game opens for a slot: outline the row of the item to take. The rows are
			// found by their text, so this works whatever that list is made of.
			var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var starts = new List<string>();
			foreach (var item in wrong.Values) {
				foreach (var own in new[] { false, true }) {
					try { Add(exact, item.GetLocalizedName(own, false)); } catch { /* no such name */ }
					try {
						// An enchanted item may be listed as its plain name with the enchantment after it.
						var plain = Clean(item.GetLocalizedNameWithoutEnchantments(own));
						if (plain.Length > 0 && Clean(item.GetLocalizedName(own, false)) != plain) starts.Add(plain);
					} catch { /* no such name */ }
				}
				Add(exact, GearAdvisor.ItemName(item));
			}
			var before = Marked.Count;
			var listed = MarkRows(exact, starts, false);
			if (listed == null) NoteList(exact);
			if (listed != null) {
				HideOtherRows(before);
				Say("pick", $"<b>4.</b> Pick <b>{listed}</b>, outlined in green. The rest of the list is hidden until you have.");
				return;
			}

			var names = new List<string>();
			var slots = view._slots;
			for (var i = 0; slots != null && i < slots.Count; i++) {
				var slot = slots[i];
				if (slot == null || !wrong.TryGetValue(slot.Slot, out var item)) continue;
				Mark(slot, Wrong);
				names.Add(GearAdvisor.SlotName(slot.Slot) + ": " + GearAdvisor.ItemName(item));
			}
			if (names.Count == 0) foreach (var pair in wrong) names.Add(GearAdvisor.SlotName(pair.Key) + ": " + GearAdvisor.ItemName(pair.Value));
			Say("slots", $"<b>3.</b> Click a slot outlined in red and change it ({wrong.Count} left):\n" + string.Join("\n", names));
		}

		// The loadout is made: now the enemies and tower floors it should be set for.
		private static void Assign(CombatLoadoutsPopup popup, global::Scripts.Client.PlayerCombatLoadouts store,
			IdleMMOServer.Scripts.Shared.Content.Combat.CombatLoadout loadout) {
			var enemies = new Dictionary<int, string>();
			var floors = new List<int>();
			foreach (var target in _for) {
				if (target.Fine) continue; // what it has now is as good
				if (target.Tower) {
					foreach (var floor in target.Floors)
						if (!store.TowerFloorLoadouts.TryGetValue(floor, out var set) || set != _id) floors.Add(floor);
				} else if (!CanBeSet(target.TaskId, target.Name)) {
					// event enemies: the game gives them no dropdown, so there is nothing to set
				} else if (!store.EnemyTaskLoadouts.TryGetValue(target.TaskId, out var set) || set != _id) enemies[target.TaskId] = target.Name;
			}
			if (enemies.Count == 0 && floors.Count == 0) {
				Say("done", $"<color=#7CD67C><b>{loadout.Name}</b> is made and set everywhere it is best.</color> This closes by itself in a moment.");
				return;
			}

			// The list of a dropdown that is open: outline this loadout in it.
			var name = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			Add(name, loadout.Name);
			if (MarkRows(name, null, true) != null) {
				Say("choose", $"<b>6.</b> Pick <b>{loadout.Name}</b>, outlined in green.");
				return;
			}

			foreach (var entry in Resources.FindObjectsOfTypeAll<UICombatLoadoutEnemyEntry>()) {
				if (entry == null || !entry.gameObject.activeInHierarchy || entry._task == null) continue;
				if (enemies.ContainsKey(entry._task.TaskId) && entry._loadoutDropdown != null) Mark(entry._loadoutDropdown, Wrong);
			}
			foreach (var row in Resources.FindObjectsOfTypeAll<TowerLoadoutFloorRow>()) {
				if (row == null || !row.gameObject.activeInHierarchy || row._dropdown == null) continue;
				if (floors.Contains(row._floor)) Mark(row._dropdown, Wrong);
			}

			// The tabs that hold the enemies and floors not on the one that is open.
			var onScreen = Marked.Count;
			var tabs = 0;
			try {
				var setup = popup._loadoutSetup;
				var navigation = setup != null ? setup._navigationContent : null;
				if (navigation != null) {
					// The area tab of each enemy whose row isn't showing, by the game's own tab list.
					var wanted = new HashSet<int>();
					var counts = "";
					var seen = "";
					_rowFor.Clear();
					_placed.Clear();
					var manager = setup._panelManager;
					var buttons = manager != null ? manager._buttons : null;
					foreach (var entry in Resources.FindObjectsOfTypeAll<UICombatLoadoutEnemyEntry>()) {
						if (manager == null || entry == null || !entry.gameObject.scene.IsValid() || entry._task == null) continue;
						if (!enemies.ContainsKey(entry._task.TaskId) || !entry.transform.IsChildOf(popup.transform)) continue;
						_rowFor.Add(entry._task.TaskId);
						var panels = manager._panels;
						var index = -1;
						for (var i = 0; panels != null && i < panels.Length && index < 0; i++)
							if (panels[i] != null && entry.transform.IsChildOf(panels[i].transform)) index = i;
						if (index >= 0) Learned[entry._task.TaskId] = index;
						seen += entry._task.TaskId + "@" + index + ":" + entry._task.IdentifiableType + (index >= 0 && panels[index].activeInHierarchy ? " on, " : ", ");
						if (index < 0 || panels[index].activeInHierarchy) continue;
						wanted.Add(index);
					}
					// The game only builds an area's rows while that area is open, so for the rest the
					// area comes from where the row was last seen, or from the enemy's own area name.
					var open = -1;
					for (var i = 0; manager != null && manager._panels != null && i < manager._panels.Length; i++)
						if (manager._panels[i] != null && manager._panels[i].activeInHierarchy) open = i;
					var total = buttons != null ? buttons.Length : 0;
					foreach (var pair in enemies) {
						if (_rowFor.Contains(pair.Key) || total == 0) continue;
						if (!Learned.TryGetValue(pair.Key, out var index)) {
							index = -1;
							string area = null;
							var all = TaskDatabase.Tasks;
							if (all != null)
								foreach (var byType in all) {
									if (byType.Value == null || !byType.Value.ContainsKey(pair.Key)) continue;
									var task = byType.Value[pair.Key];
									if (task == null || GearAdvisor.EnemyName(task) != pair.Value) continue;
									area = task.IdentifiableType;
									break;
								}
							var place = Array.IndexOf(Areas, (area ?? "").ToLowerInvariant());
							if (place >= 0 && place < total) index = place;
							else if (area == "misc") index = total - 1;
							seen += pair.Key + "~" + area + "=" + index + ", ";
						}
						if (index >= 0 && index != open) { _placed.Add(pair.Key); wanted.Add(index); }
					}
					counts = (buttons != null ? "buttons " + buttons.Length : "no buttons") + ", panels " + (manager != null && manager._panels != null ? manager._panels.Length : -1) + ", rows " + seen;
					foreach (var index in wanted) {
						if (buttons == null || index >= buttons.Length || buttons[index] == null) continue;
						Mark(buttons[index], Next);
						if (buttons[index].gameObject.activeInHierarchy) tabs++;
					}
					// The tower's groups of floors that are closed and hold a floor to set.
					var towerShown = false;
					foreach (var section in Resources.FindObjectsOfTypeAll<TowerLoadoutSection>()) {
						if (section == null || !section.gameObject.scene.IsValid() || !section.gameObject.activeInHierarchy) continue;
						towerShown = true;
						if (section.IsOpen) continue;
						var holds = false;
						foreach (var floor in floors) if (floor >= section._firstFloor && floor <= section._lastFloor) holds = true;
						if (!holds) continue;
						if (section._headerButton != null) Mark(section._headerButton, Next); else Mark(section, Next);
						tabs++;
					}
					var needEnemies = enemies.Count > 0 && !navigation.gameObject.activeInHierarchy;
					var needTower = floors.Count > 0 && !towerShown;
					var methods = new List<string>();
					foreach (var button in popup.GetComponentsInChildren<Button>(true)) {
						if (button == null || !button.gameObject.activeInHierarchy || button.GetComponentInParent<ScrollRect>() != null) continue;
						var calls = button.onClick;
						var tower = false;
						for (var c = 0; calls != null && c < calls.GetPersistentEventCount(); c++) {
							var method = calls.GetPersistentMethodName(c);
							methods.Add(method);
							if (method == "ShowTowerTab") tower = true;
						}
						var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
						var said = label != null ? Clean(label.text) : "";
						if (said.StartsWith("The Arcane Tower", StringComparison.OrdinalIgnoreCase)) tower = true;
						if ((tower && needTower) || (needEnemies && said.Equals("Enemies", StringComparison.OrdinalIgnoreCase))) { Mark(button, Next); tabs++; }
					}
					var state = navigation.childCount + "/" + counts + "/" + string.Join(",", wanted) + "/" + needEnemies + needTower + "/" + string.Join(",", methods);
					_tabState = state;
				}
			} catch (Exception e) { if (!_loggedError) { _loggedError = true; IdleLog.Error("Loadout guide: the tabs could not be read.", e); } }

			var text = new System.Text.StringBuilder();
			text.Append("<b>5.</b> Set <b>").Append(loadout.Name).Append("</b> in each dropdown outlined in red.");
			if (tabs > 0) text.Append(onScreen > 0 ? " More are behind what is outlined in yellow." : " They are behind what is outlined in yellow: open it.");
			if (enemies.Count > 0) {
				var listed = new List<string>(enemies.Values);
				listed.Sort(StringComparer.Ordinal);
				text.Append("\n<b>Enemies</b> (").Append(listed.Count).Append("): ");
				for (var i = 0; i < listed.Count && i < 8; i++) text.Append(i > 0 ? ", " : "").Append(listed[i]);
				if (listed.Count > 8) text.Append(" and ").Append(listed.Count - 8).Append(" more");
			}
			if (floors.Count > 0) {
				floors.Sort();
				text.Append("\n<b>Arcane Tower</b> floors: ").Append(LoadoutWindow.Ranges(floors));
			}
			// Enemies with no row anywhere in the popup can't be set now (an event that isn't on).
			{
				var absent = new List<string>();
				foreach (var pair in enemies) if (!_rowFor.Contains(pair.Key) && !_placed.Contains(pair.Key)) absent.Add(pair.Value);
				if (absent.Count > 0) text.Append("\n<color=#9AA3B2>Not in the game's list right now: ").Append(string.Join(", ", absent)).Append(".</color>");
			}
			if (Marked.Count == 0 && tabs == 0) text.Append("\n<color=#F0B44C>None of them is on this tab: open another tab.</color>");
			Say("assign", text.ToString());
		}

		// Event enemies (the game's "misc" group) have no loadout dropdown of their own.
		private static readonly Dictionary<int, bool> Settable = new Dictionary<int, bool>();

		/// <summary>Entries from this number up are made up by the mod (an enemy at one of its weaknesses).</summary>
		internal const int MadeUpIds = 100000;

		internal static bool CanBeSet(int taskId, string name) {
			if (taskId >= MadeUpIds) return false;
			if (Settable.TryGetValue(taskId, out var known)) return known;
			var can = true;
			try {
				var all = TaskDatabase.Tasks;
				if (all != null)
					foreach (var byType in all) {
						if (byType.Value == null || !byType.Value.ContainsKey(taskId)) continue;
						var task = byType.Value[taskId];
						if (task == null || GearAdvisor.EnemyName(task) != name) continue;
						can = task.IdentifiableType != "misc";
						break;
					}
			} catch { /* treated as settable */ }
			Settable[taskId] = can;
			return can;
		}

		private static string _tabState;
		// Where each enemy's row was seen this session, and the areas in the order of their tabs.
		private static readonly Dictionary<int, int> Learned = new Dictionary<int, int>();
		private static readonly string[] Areas = {
			"woods", "cave", "wilderness", "haunted_graveyard", "uncharted_grounds", "lair_of_beasts", "valley_of_gods", "exterminating", "invocation"
		};
		private static readonly HashSet<int> _rowFor = new HashSet<int>();
		private static readonly HashSet<int> _placed = new HashSet<int>();

		// Which of the body's panels this is in, counted from the first.
		private static int TabOf(Transform thing, Transform body) {
			var top = thing;
			while (top != null && top.parent != body) top = top.parent;
			return top != null ? top.GetSiblingIndex() : -1;
		}

		// The slot's list is open but nothing in it matched: write what it holds to the log, once a list.
		private static int _notedList;

		private static void NoteList(HashSet<string> wanted) {
			try {
				foreach (var picker in Resources.FindObjectsOfTypeAll<Popups.EquipmentSlotPickerPopup>()) {
					if (picker == null || !picker.gameObject.activeInHierarchy) continue;
					var said = new List<string>();
					foreach (var label in picker.GetComponentsInChildren<TextMeshProUGUI>(false)) {
						if (label == null || string.IsNullOrEmpty(label.text)) continue;
						said.Add("[" + label.text.Replace("\n", "|") + "]");
						if (said.Count >= 40) break;
					}
					var key = string.Join("", said).GetHashCode();
					if (key == _notedList) return;
					_notedList = key;
					IdleLog.Info("Loadout guide: no row matched. Wanted: " + string.Join(" / ", wanted) + ". The list holds: " + string.Join(" ", said));
					return;
				}
			} catch { /* only a note */ }
		}

		private static string Clean(string text) => string.IsNullOrEmpty(text) ? "" : Tags.Replace(text, "").Trim();

		private static void Add(HashSet<string> names, string name) {
			name = Clean(name);
			if (name.Length > 0) names.Add(name);
		}

		// Outlines, in green, the rows of an open scrolling list whose text is one of these names
		// (or begins with one of the others). Returns the text found, or null.
		private static string MarkRows(HashSet<string> exact, List<string> starts, bool inDropdown, Transform under = null) {
			string found = null;
			foreach (var label in Resources.FindObjectsOfTypeAll<TextMeshProUGUI>()) {
				if (label == null || !label.gameObject.activeInHierarchy) continue;
				var said = label.text;
				if (string.IsNullOrEmpty(said) || said.Length > 200) continue;
				said = Clean(said);
				// A row may carry more than the name: a second line, or an enchantment after it.
				var line = said;
				var cut = line.IndexOf('\n');
				if (cut > 0) line = line.Substring(0, cut).Trim();
				var hit = exact.Contains(said) || exact.Contains(line);
				if (!hit && !inDropdown)
					foreach (var name in exact)
						if (line.Length > name.Length && line.StartsWith(name, StringComparison.OrdinalIgnoreCase) && !char.IsLetter(line[name.Length])) { hit = true; break; }
				if (!hit && starts != null)
					foreach (var start in starts)
						if (line.Length > start.Length && line.StartsWith(start, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
				if (!hit) continue;
				var scroll = label.GetComponentInParent<ScrollRect>();
				if (scroll == null) continue;
				if (under != null) {
					if (!label.transform.IsChildOf(under)) continue;
					// A closed list is still there, only faded out or shrunk away.
					var open = true;
					for (var at = label.transform; at != null && open; at = at.parent) {
						var group = at.GetComponent<CanvasGroup>();
						if ((group != null && group.alpha < 0.5f) || at.localScale.x < 0.5f || at.localScale.y < 0.5f) open = false;
						if (at == under) break;
					}
					if (!open) continue;
				}
				// For a dropdown, only its opened list counts, not the choice it shows when closed.
				if (inDropdown ? scroll.GetComponentInParent<TMP_Dropdown>() == null && scroll.GetComponentInParent<Michsky.MUIP.CustomDropdown>() == null
					    : label.GetComponentInParent<UICombatLoadoutEntry>() != null) continue;
				var row = label.transform.parent != null ? label.transform.parent.GetComponent<RectTransform>() : null;
				if (row == null || row == scroll.content) row = label.rectTransform;
				Marked.Add(row);
				Colours.Add(Pick);
				Within.Add(scroll.viewport != null ? scroll.viewport : scroll.GetComponent<RectTransform>());
				found = said;
			}
			return found;
		}

		private static void Mark(Component target, Color colour) {
			if (target == null) return;
			var rect = target.GetComponent<RectTransform>();
			if (rect == null) return;
			Marked.Add(rect);
			Colours.Add(colour);
			// Inside a scrolling list it is only outlined while in view.
			var scroll = rect.GetComponentInParent<ScrollRect>();
			Within.Add(scroll == null ? null : scroll.viewport != null ? scroll.viewport : scroll.GetComponent<RectTransform>());
		}

		// Puts an outline over each marked thing, wherever it is on screen this frame.
		// An outline is only drawn while the thing it marks is on top: not under an open list,
		// another popup or one of the mod's own windows. Checked once after every look.
		private static int _looks, _coveredAt = -1;
		private static readonly List<bool> Covered = new List<bool>();

		private static bool IsCovered(RectTransform rect, Vector2 centre) {
			try {
				var system = UnityEngine.EventSystems.EventSystem.current;
				if (system == null) return false;
				var pointer = new UnityEngine.EventSystems.PointerEventData(system) { position = centre };
				var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
				system.RaycastAll(pointer, hits);
				for (var i = 0; i < hits.Count; i++) {
					var hit = hits[i].gameObject;
					if (hit == null) continue;
					var top = hit.transform;
					// The guide's own pieces don't count.
					if ((_frames != null && top.IsChildOf(_frames.transform)) || (_corner != null && top.IsChildOf(_corner.transform))) continue;
					return !(top.IsChildOf(rect) || rect.IsChildOf(top));
				}
			} catch { /* treated as in view */ }
			return false;
		}

		private static void Draw() {
			var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
			var used = 0;
			var recheck = _coveredAt != _looks || Covered.Count != Marked.Count;
			if (recheck) {
				_coveredAt = _looks;
				Covered.Clear();
				for (var i = 0; i < Marked.Count; i++) Covered.Add(false);
			}
			var pulse = 0.65f + 0.35f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3f));
			for (var i = 0; i < Marked.Count; i++) {
				var rect = Marked[i];
				if (rect == null || !rect.gameObject.activeInHierarchy) continue;
				var canvas = rect.GetComponentInParent<Canvas>();
				var root = canvas != null ? canvas.rootCanvas : null;
				var camera = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
				rect.GetWorldCorners(corners);
				float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
				for (var c = 0; c < 4; c++) {
					var point = RectTransformUtility.WorldToScreenPoint(camera, corners[c]);
					left = Mathf.Min(left, point.x); right = Mathf.Max(right, point.x);
					bottom = Mathf.Min(bottom, point.y); top = Mathf.Max(top, point.y);
				}
				if (right - left < 2f || top - bottom < 2f) continue;
				var view = i < Within.Count ? Within[i] : null;
				if (view != null && !RectTransformUtility.RectangleContainsScreenPoint(
					    view, new Vector2((left + right) / 2f, (bottom + top) / 2f), camera)) continue;
				if (recheck) Covered[i] = IsCovered(rect, new Vector2((left + right) / 2f, (bottom + top) / 2f));
				if (Covered[i]) continue;

				if (used == Pool.Count) Pool.Add(NewFrame());
				var frame = Pool[used++];
				const float pad = 4f;
				frame.Root.anchoredPosition = new Vector2(left - pad, bottom - pad);
				frame.Root.sizeDelta = new Vector2(right - left + 2 * pad, top - bottom + 2 * pad);
				var colour = Colours[i];
				colour.a = pulse;
				foreach (var edge in frame.Edges) edge.color = colour;
				frame.Root.gameObject.SetActive(true);
			}
			for (var i = used; i < Pool.Count; i++) Pool[i].Root.gameObject.SetActive(false);
		}

		private static Frame NewFrame() {
			const float thick = 4f;
			var frame = new Frame { Root = LoadoutWindow.NewRect("Outline", _frames.transform) };
			frame.Root.anchorMin = frame.Root.anchorMax = frame.Root.pivot = Vector2.zero;
			for (var i = 0; i < 4; i++) {
				var edge = LoadoutWindow.NewRect("Edge", frame.Root);
				switch (i) {
					case 0: edge.anchorMin = new Vector2(0, 1); edge.anchorMax = new Vector2(1, 1); edge.pivot = new Vector2(0.5f, 1); edge.sizeDelta = new Vector2(0, thick); break;
					case 1: edge.anchorMin = new Vector2(0, 0); edge.anchorMax = new Vector2(1, 0); edge.pivot = new Vector2(0.5f, 0); edge.sizeDelta = new Vector2(0, thick); break;
					case 2: edge.anchorMin = new Vector2(0, 0); edge.anchorMax = new Vector2(0, 1); edge.pivot = new Vector2(0, 0.5f); edge.sizeDelta = new Vector2(thick, 0); break;
					default: edge.anchorMin = new Vector2(1, 0); edge.anchorMax = new Vector2(1, 1); edge.pivot = new Vector2(1, 0.5f); edge.sizeDelta = new Vector2(thick, 0); break;
				}
				edge.anchoredPosition = Vector2.zero;
				frame.Edges[i] = edge.gameObject.AddComponent<Image>();
				frame.Edges[i].raycastTarget = false;
			}
			return frame;
		}

		private static void Build() {
			// The outlines: in screen pixels, and never in the way of a click.
			_frames = new GameObject("IdlePlusLoadoutGuideOutlines");
			Object.DontDestroyOnLoad(_frames);
			var canvas = _frames.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;

			// The box in the corner.
			_corner = new GameObject("IdlePlusLoadoutGuide");
			global::IdlePlus.Unity.PopupStyle.Register(_corner);
			Object.DontDestroyOnLoad(_corner);
			var cornerCanvas = _corner.AddComponent<Canvas>();
			cornerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
			cornerCanvas.sortingOrder = 30011;
			var scaler = _corner.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_corner.AddComponent<GraphicRaycaster>();

			var panel = LoadoutWindow.NewRect("Panel", _corner.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 1);
			panel.anchoredPosition = new Vector2(-16, -16);
			panel.sizeDelta = new Vector2(440, 250);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.96f);

			var title = CraftCalculatorPopup.Text("Title", panel, "Building loadout", 22, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(title.rectTransform, 14, -10, 340, 32);
			title.fontStyle = FontStyles.Bold;
			var close = LoadoutWindow.MakeButton("Close", panel, "X", End);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 1);
			close.anchoredPosition = new Vector2(-8, -8);
			close.sizeDelta = new Vector2(36, 36);

			_text = CraftCalculatorPopup.Text("Text", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(_text.rectTransform, 14, -50, 412, 190);
			_text.richText = true;
			_text.enableWordWrapping = true;
			_text.overflowMode = TextOverflowModes.Truncate;
		}
	}
}
