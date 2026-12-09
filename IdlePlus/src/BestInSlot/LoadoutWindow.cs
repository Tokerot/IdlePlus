using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Databases;
using IdleMMOServer.Scripts.Shared.Combat;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using IdleMMOServer.Scripts.Shared.Data.Items;
using Player;
using Popups;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// The "Best loadouts" button on the game's combat loadouts popup, the window it opens, and
	/// the small marks beside each enemy and tower floor there. Loadouts are kept on the game's
	/// server, so nothing here makes, changes or assigns one: it shows which gear would be best
	/// and leaves making the loadout to the player.
	/// </summary>
	public static class LoadoutWindow {

		private const string ButtonName = "IdlePlusBestLoadoutsButton";
		private const string MarkName = "IdlePlusLoadoutMark";
		private const float PanelWidth = 1240f, PanelHeight = 860f;
		private const float GearWidth = 430f, GearHeight = 500f, ListWidth = PanelWidth - 48f - GearWidth - 24f;

		private const string Good = "#7CD67C", Warn = "#F0B44C", Dim = "#9AA3B2";
		private static readonly Color GoodColor = new Color(0.36f, 0.78f, 0.36f, 1f);
		private static readonly Color WarnColor = new Color(0.94f, 0.66f, 0.22f, 1f);

		private static GameObject _root;
		private static RectTransform _panel;
		private static TextMeshProUGUI _summary, _body, _page;
		private static int _index;
		private static string _shown;
		private static float _nextLook;
		private static bool _loggedError;
		private static CombatLoadoutsPopup _popup;
		internal static CombatLoadoutsPopup Popup => _popup;

		public static bool IsOpen => _root != null && _root.activeSelf;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				LoadoutAdvisor.Tick();
				LoadoutGuide.Tick();
				if (IsOpen) { Draw(); PointAt(); ShowAge(); }

				if (Time.unscaledTime < _nextLook) return;
				_nextLook = Time.unscaledTime + 1f;
				if (!ModSettings.Features.BestLoadouts.Value) { if (IsOpen) Hide(); return; }

				if (_popup == null || !_popup.gameObject.activeInHierarchy) {
					_popup = null;
					foreach (var found in Resources.FindObjectsOfTypeAll<CombatLoadoutsPopup>()) {
						if (found == null || !found.gameObject.scene.IsValid() || !found.gameObject.activeInHierarchy) continue;
						_popup = found;
						break;
					}
				}
				if (_popup == null) return;
				if (!_triedSaved && Player.PlayerData.Instance != null && !string.IsNullOrEmpty(Player.PlayerData.Instance.Username)) {
					_triedSaved = true;
					LoadoutAdvisor.LoadResults();
				}
				AttachButton();
				Mark();
				// The player's loadouts changed (made, edited, set for an enemy): judge them again.
				if (LoadoutAdvisor.LoadoutsChanged) {
					// Wait until the changes stop coming: one read after a run of them.
					var stamp = LoadoutAdvisor.CurrentStamp;
					if (stamp != _changedStamp) { _changedStamp = stamp; _changedAt = Time.unscaledTime; }
					else if (Time.unscaledTime - _changedAt >= 3f) { _changedStamp = null; LoadoutAdvisor.Refresh(Gather()); _shown = null; }
				} else _changedStamp = null;
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Best loadouts failed.", e);
			}
		}

		#region On the game's popup

		private static void AttachButton() {
			var create = _popup._createLoadoutButton;
			if (create == null) return;
			var parent = create.transform.parent;
			if (parent.Find(ButtonName) != null) return;

			var clone = Object.Instantiate(create.gameObject, parent);
			clone.name = ButtonName;
			foreach (var localization in clone.GetComponentsInChildren<global::LocalizationText>(true))
				Object.DestroyImmediate(localization);

			var createRect = create.GetComponent<RectTransform>();
			var rect = clone.GetComponent<RectTransform>();
			var inLayout = parent.GetComponent<HorizontalOrVerticalLayoutGroup>() != null;
			if (inLayout) clone.transform.SetSiblingIndex(create.transform.GetSiblingIndex() + 1);
			else {
				var width = createRect.rect.width > 1f ? createRect.rect.width : createRect.sizeDelta.x;
				rect.anchoredPosition = createRect.anchoredPosition + new Vector2(width + 10f, 0f);
			}

			var label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
			if (label != null) {
				if (CraftCalculatorPopup.Font == null) CraftCalculatorPopup.Font = label.font;
				label.text = "Best loadouts";
				label.enableWordWrapping = false;
				label.fontSizeMax = label.fontSize;
				label.fontSizeMin = 8;
				label.enableAutoSizing = true;
			}
			var button = clone.GetComponent<Button>();
			if (button != null) {
				button.interactable = true;
				button.onClick = new Button.ButtonClickedEvent();
				button.onClick.AddListener((UnityAction)(() => {
					try { Show(); }
					catch (Exception e) { IdleLog.Error("Couldn't open best loadouts.", e); }
				}));
			}
			clone.SetActive(true);
			IdleLog.Info($"Best loadouts button added next to the game's create button ({(inLayout ? "in its row" : "to its right")}, " +
			             $"at {rect.anchoredPosition}, create button {createRect.anchoredPosition} size {createRect.rect.size}).");
		}

		// A small square beside each enemy and floor: green when its loadout is the best owned, amber when not.
		private static void Mark() {
			if (!LoadoutAdvisor.Finished) return;
			foreach (var entry in Resources.FindObjectsOfTypeAll<UICombatLoadoutEnemyEntry>()) {
				if (entry == null || !entry.gameObject.scene.IsValid() || entry._task == null || entry._enemyNameText == null) continue;
				SetMark(entry._enemyNameText.transform, LoadoutAdvisor.EnemyStatus(entry._task.TaskId));
			}
			foreach (var row in Resources.FindObjectsOfTypeAll<TowerLoadoutFloorRow>()) {
				if (row == null || !row.gameObject.scene.IsValid() || row._floorText == null) continue;
				SetMark(row._floorText.transform, LoadoutAdvisor.FloorStatus(row._floor));
			}
		}

		private static void SetMark(Transform beside, int status) {
			var existing = beside.Find(MarkName);
			if (status == 0) { if (existing != null) existing.gameObject.SetActive(false); return; }
			Image image;
			if (existing == null) {
				var rect = NewRect(MarkName, beside);
				rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
				rect.pivot = new Vector2(1f, 0.5f);
				rect.anchoredPosition = new Vector2(-6f, 0f);
				rect.sizeDelta = new Vector2(12f, 12f);
				image = rect.gameObject.AddComponent<Image>();
				image.raycastTarget = false;
				rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
			} else {
				existing.gameObject.SetActive(true);
				image = existing.GetComponent<Image>();
			}
			if (image != null) image.color = status == 1 ? GoodColor : WarnColor;
		}

		#endregion

		#region The enemies to check

		// The enemy's name as the game writes it, or its internal name made readable.
		private static string EnemyName(JobTask task) {
			try {
				var name = GearAdvisor.EnemyName(task);
				if (!string.IsNullOrEmpty(name) && !name.Contains("_")) return name;
			} catch { /* the plain name */ }
			return Readable(task.Name);
		}

		private static string Readable(string key) {
			if (string.IsNullOrEmpty(key)) return "?";
			var words = key.Replace('_', ' ');
			return char.ToUpperInvariant(words[0]) + words.Substring(1);
		}

		internal static string Ranges(List<int> floors) {
			var text = new StringBuilder();
			for (var i = 0; i < floors.Count; i++) {
				var from = floors[i];
				var to = from;
				while (i + 1 < floors.Count && floors[i + 1] == to + 1) { to = floors[++i]; }
				if (text.Length > 0) text.Append(", ");
				text.Append(from == to ? from.ToString() : from + "-" + to);
			}
			return text.ToString();
		}

		private static List<LoadoutAdvisor.Target> Gather() {
			var targets = new List<LoadoutAdvisor.Target>();
			var seen = new HashSet<int>();

			// The enemies the game lists on its own loadouts popup.
			foreach (var entry in Resources.FindObjectsOfTypeAll<UICombatLoadoutEnemyEntry>()) {
				if (entry == null || !entry.gameObject.scene.IsValid()) continue;
				var task = entry._task;
				if (task == null || !seen.Add(task.TaskId)) continue;
				var name = entry._enemyNameText != null ? entry._enemyNameText.text : null;
				if (string.IsNullOrEmpty(name)) name = Readable(task.Name);
				var target = new LoadoutAdvisor.Target { Name = name, TaskId = task.TaskId };
				target.Foes.Add(new LoadoutAdvisor.Foe {
					Task = task, Combat = new ICombatTask(task.Pointer), Weakness = task.AttackStyleWeakness,
				});
				targets.Add(target);
			}

			// Every other enemy of the kind the popup lists: the game only builds the rows of the open tab.
			try {
				var shown = targets.Count;
				var kind = _popup != null && _popup._loadoutSetup != null
					? _popup._loadoutSetup._taskType : IdleMMOServer.Scripts.Shared.Tasks.TaskType.Combat;
				var every = TaskDatabase.Tasks;
				if (every != null && every.TryGetValue(kind, out var ofKind) && ofKind != null) {
					var added = new List<LoadoutAdvisor.Target>();
					foreach (var pair in ofKind) {
						var task = pair.Value;
						if (task == null || task.EnemyHealth <= 0 || task.IsTowerEnemy || !seen.Add(task.TaskId)) continue;
						var target = new LoadoutAdvisor.Target { Name = EnemyName(task), TaskId = task.TaskId };
						target.Foes.Add(new LoadoutAdvisor.Foe {
							Task = task, Combat = new ICombatTask(task.Pointer), Weakness = task.AttackStyleWeakness,
						});
						added.Add(target);
					}
					added.Sort((x, y) => x.TaskId.CompareTo(y.TaskId));
					targets.AddRange(added);
				}
				if (_logGather) IdleLog.Info($"Best loadouts: {shown} enemies from the open tab, {targets.Count - shown} more from the game's list of {kind} tasks.");
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read the game's list of enemies.", e); }

			// The clan bosses, as they are for the player's game mode.
			try {
				var bosses = ClanBossDatabase.ClanBossInfos;
				var mode = Player.PlayerData.Instance.GameMode;
				var count = 0;
				if (bosses != null)
					foreach (var pair in bosses) {
						var info = pair.Value;
						if (info == null) continue;
						var task = info.CreateJobTask(mode);
						if (task == null || !seen.Add(task.TaskId)) continue;
						var target = new LoadoutAdvisor.Target { Name = "Clan boss: " + Readable(pair.Key.ToString()), TaskId = task.TaskId };
						target.Foes.Add(new LoadoutAdvisor.Foe {
							Task = task, Combat = new ICombatTask(task.Pointer), Weakness = task.AttackStyleWeakness,
						});
						targets.Add(target);
						count++;
					}
				if (_logGather) IdleLog.Info($"Best loadouts: {count} clan bosses added.");
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read the clan bosses.", e); }

			// The floors of the Arcane Tower; floors with the same enemies are one entry.
			try {
				var config = ArcaneTowerConfigDatabase.Config;
				var floors = config != null ? config.Floors : null;
				if (floors != null && floors.Count > 0) {
					var byId = new Dictionary<int, JobTask>();
					var all = TaskDatabase.Tasks;
					if (all != null)
						foreach (var byType in all) {
							if (byType.Value == null) continue;
							foreach (var pair in byType.Value) if (pair.Value != null) byId[pair.Value.TaskId] = pair.Value;
						}
					var bySignature = new Dictionary<string, LoadoutAdvisor.Target>();
					var unscaled = 0;
					for (var i = 0; i < floors.Count; i++) {
						var floor = floors[i];
						if (floor == null) continue;
						var rows = floor.Enemies;
						if (rows == null || rows.Count == 0) continue;
						var signature = new StringBuilder();
						var foes = new List<LoadoutAdvisor.Foe>();
						for (var r = 0; r < rows.Count; r++) {
							var row = rows[r];
							if (row == null || !byId.TryGetValue(row.TaskId, out var task)) continue;
							// The enemy as the tower makes it for this floor, with its levels scaled up.
							try {
								var scaled = global::Combat.TowerPageData.FloorEnemyTask(floor, r);
								if (scaled != null) task = scaled; else unscaled++;
							} catch { unscaled++; }
							var weakness = row.Weakness != AttackStyle.None ? row.Weakness : task.AttackStyleWeakness;
							try { if (task.TowerWeaknessOverride != AttackStyle.None) weakness = task.TowerWeaknessOverride; }
							catch { /* the floor's own weakness */ }
							signature.Append(row.TaskId).Append(':').Append((int)weakness).Append(':')
								.Append(row.LevelScale.ToString("0.###", CultureInfo.InvariantCulture)).Append(';');
							foes.Add(new LoadoutAdvisor.Foe { Task = task, Combat = new ICombatTask(task.Pointer), Weakness = weakness });
						}
						if (foes.Count == 0) continue;
						if (!bySignature.TryGetValue(signature.ToString(), out var target)) {
							target = new LoadoutAdvisor.Target();
							target.Foes.AddRange(foes);
							bySignature[signature.ToString()] = target;
							targets.Add(target);
						}
						target.Floors.Add(floor.Floor);
					}
					foreach (var target in bySignature.Values)
						target.Name = "Tower floor" + (target.Floors.Count > 1 ? "s " : " ") + Ranges(target.Floors);
					if (_logGather) IdleLog.Info($"Best loadouts: {floors.Count} tower floors in {bySignature.Count} groups" +
					             (unscaled > 0 ? $", {unscaled} enemies couldn't be scaled and are judged at base strength." : "."));
				}
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read the Arcane Tower's floors.", e); }
			// An enemy whose weakness is drawn afresh each fight (Kronos): one more entry for each weakness it can have,
			// so the best set against each shows. They have no loadout setting of their own.
			try {
				var styles = new[] { AttackStyle.Stab, AttackStyle.Slash, AttackStyle.Pound, AttackStyle.Crush, AttackStyle.Archery, AttackStyle.Magic };
				var extra = new List<LoadoutAdvisor.Target>();
				foreach (var target in targets) {
					if (target.Tower || target.Foes.Count != 1 || target.TaskId >= LoadoutGuide.MadeUpIds) continue;
					var task = target.Foes[0].Task;
					if (task == null || task.AttackStyleWeakness != AttackStyle.RandomizeOnCombatStart) continue;
					foreach (var style in styles) {
						var variant = new LoadoutAdvisor.Target {
							Name = target.Name + " (weak to " + style + ")",
							TaskId = LoadoutGuide.MadeUpIds + task.TaskId * 10 + (int)style,
						};
						variant.Foes.Add(new LoadoutAdvisor.Foe { Task = task, Combat = new ICombatTask(task.Pointer), Weakness = style });
						extra.Add(variant);
					}
				}
				targets.AddRange(extra);
				if (_logGather && extra.Count > 0) IdleLog.Info($"Best loadouts: {extra.Count} entries added for enemies with a weakness that changes.");
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't add the entries by weakness.", e); }

			return targets;
		}

		#endregion

		#region The window

		public static void Show() {
			if (_root == null) Build();
			_root.SetActive(true);
			_root.transform.SetAsLastSibling();
			Fit();
			if (!LoadoutAdvisor.Working && !LoadoutAdvisor.Finished) Recheck();
			_shown = null;
			_gearChanged = LoadoutAdvisor.GearChanged();
			_nextAge = 0f;
		}

		public static void Hide() {
			if (_offer != null) _offer.SetActive(false);
			if (_root != null) _root.SetActive(false);
		}

		private static void Recheck() {
			_gearChanged = false;
			_nextAge = 0f;
			_enemy = null;
			ShowChoice();
			_index = 0;
			_shown = null;
			_logGather = true;
			LoadoutAdvisor.Start(Gather(), _full);
			_logGather = false;
			_full = false;
		}

		private static void Step(int by) {
			var count = Current.Count;
			if (count == 0) return;
			_index = ((_index + by) % count + count) % count;
			_shown = null;
			_enemy = null;
			ShowChoice();
		}

		private static string Number(double value) => value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture);

		private static void Draw() {
			string state;
			if (LoadoutAdvisor.Problem != null) state = "problem";
			else if (LoadoutAdvisor.Working && !LoadoutAdvisor.Refreshing) state = "working" + LoadoutAdvisor.Stage + ":" + LoadoutAdvisor.Done;
			else if (LoadoutAdvisor.Finished) state = "done" + _index + _ofAll + (_enemy != null ? _enemy.Name : "");
			else state = "idle";
			if (state == _shown) return;
			_shown = state;

			if (LoadoutAdvisor.Problem != null) {
				_summary.text = LoadoutAdvisor.Problem;
				_body.text = "";
				_page.text = "";
				DrawGear(null);
				return;
			}
			if (!LoadoutAdvisor.Finished) {
				_summary.text = !LoadoutAdvisor.Working ? "Press Check again to start."
					: LoadoutAdvisor.Quick
						? $"Checking what changed since last time... {LoadoutAdvisor.Done} of {LoadoutAdvisor.Targets.Count}"
					: LoadoutAdvisor.Stage == 1
						? $"Step 1 of 2: comparing your gear against every enemy... {LoadoutAdvisor.Done} of {LoadoutAdvisor.Targets.Count}"
						: $"Step 2 of 2: comparing every item in the game... {LoadoutAdvisor.Done} of {LoadoutAdvisor.Targets.Count}";
				_body.text = "";
				_page.text = "";
				return;
			}

			FillChoices();
			if (_ofAll) { DrawOfAll(); return; }
			var suggestions = LoadoutAdvisor.Suggestions;
			int enemies = 0, floors = 0, open = 0, missing = 0;
			foreach (var target in LoadoutAdvisor.Targets) {
				if (target.Best == null) continue;
				if (target.Tower) floors += target.Floors.Count; else enemies++;
				if (!target.Fine && (target.Tower || LoadoutGuide.CanBeSet(target.TaskId, target.Name))) open += target.Tower ? target.Floors.Count : 1;
			}
			foreach (var suggestion in suggestions) if (suggestion.Existing == null) missing++;
			_summary.text =
				$"<b>{suggestions.Count}</b> loadouts cover {enemies} enemies and {floors} tower floors with the gear you have. " +
				(open == 0 ? $"<color={Good}>Every one of them already uses a loadout that is as good as it gets.</color>"
					: $"<color={Warn}><b>{open}</b> could use a better loadout than they have now</color>" +
					  (missing > 0 ? $", and {missing} of these loadouts you haven't made yet." : ".")) + Room(missing);
			if (suggestions.Count == 0) { _body.text = ""; _page.text = ""; ShowBuild(null); return; }
			if (_index >= suggestions.Count) _index = 0;
			var shown = suggestions[_index];
			ShowBuild(shown);
			_page.text = $"Loadout {_index + 1} of {suggestions.Count}";

			var text = new StringBuilder();
			text.Append("<size=22><b>").Append(shown.Mode).Append(" set</b></size>\n");
			if (shown.Existing != null)
				text.Append("<color=").Append(Good).Append(">You have this as your loadout <b>").Append(shown.Existing).Append("</b>.</color>");
			else
				text.Append("<color=").Append(Warn).Append(">You don't have a loadout like this yet.</color> ")
					.Append("<color=").Append(Dim).Append(">Wear the gear on the right and create one in the game.</color>");
			text.Append("\n\n");
			EnemyLine(text, false);
			text.Append("<b>Best for</b> <color=").Append(Dim).Append(">(damage a second, by the game's own estimate)</color>\n");

			// One line an enemy; tower floors in the same state share a line.
			var lines = new List<string>();
			var away = new List<string>();
			var ordered = new List<LoadoutAdvisor.Target>(shown.Targets);
			ordered.Sort((a, b) => a.Fine != b.Fine ? (a.Fine ? 1 : -1) : string.CompareOrdinal(a.Name, b.Name));
			var floorGroups = new Dictionary<string, List<LoadoutAdvisor.Target>>();
			var floorOrder = new List<string>();
			foreach (var target in ordered) {
				var mark = target.Fine ? " <color=" + Good + ">ok</color>"
					: target.AssignedDps < 0 ? " <color=" + Warn + ">no loadout set</color>" : null;
				if (target.Tower) {
					var key = mark ?? " <color=" + Warn + ">weaker with " + target.AssignedName + "</color>";
					if (!floorGroups.TryGetValue(key, out var group)) { floorGroups[key] = group = new List<LoadoutAdvisor.Target>(); floorOrder.Add(key); }
					group.Add(target);
					continue;
				}
				if (!LoadoutGuide.CanBeSet(target.TaskId, target.Name)) {
					away.Add("<color=" + Dim + ">" + target.Name + " <b>" + Number(target.BestDps) + "</b></color>");
					continue;
				}
				lines.Add(target.Name + " <b>" + Number(target.BestDps) + "</b>" +
				          (mark ?? " <color=" + Warn + ">now " + Number(target.AssignedDps) + " with " + target.AssignedName + "</color>"));
			}
			foreach (var key in floorOrder) {
				var group = floorGroups[key];
				var numbers = new List<int>();
				double low = double.MaxValue, high = 0;
				foreach (var target in group) {
					numbers.AddRange(target.Floors);
					low = Math.Min(low, target.BestDps); high = Math.Max(high, target.BestDps);
				}
				numbers.Sort();
				lines.Add("Tower floor" + (numbers.Count > 1 ? "s " : " ") + Ranges(numbers) + " <b>" +
				          (Number(low) == Number(high) ? Number(low) : Number(low) + " to " + Number(high)) + "</b>" + key);
			}
			if (away.Count > 0) {
				lines.Add("<b>No loadout setting of their own</b> <color=" + Dim + ">(event enemies, and a changing weakness: swap to these yourself)</color>");
				lines.AddRange(away);
			}
			const int room = 20;
			for (var i = 0; i < lines.Count; i++) {
				if (i == room - 1 && lines.Count > room) {
					text.Append("<color=").Append(Dim).Append(">and ").Append(lines.Count - i).Append(" more</color>");
					break;
				}
				text.Append(lines[i]).Append('\n');
			}
			_body.text = text.ToString();
			DrawGear(shown.Set);
		}

		#endregion

		#region The gear, laid out like the game's own equipment

		private class SlotBox {
			public RectTransform Rect;
			public Image Icon, Empty, Back;
			public Item Item;
		}

		private static readonly Dictionary<EquipmentSlot, SlotBox> Boxes = new Dictionary<EquipmentSlot, SlotBox>();
		private static RectTransform _gear;
		private static TextMeshProUGUI _gearName;

		// The boxes copy where the game puts its equipment slots, and their empty-slot pictures.
		private static void BuildBoxes() {
			if (Boxes.Count > 0 || _gear == null) return;
			var places = new Dictionary<EquipmentSlot, Rect>();
			var pictures = new Dictionary<EquipmentSlot, Sprite>();
			try {
				var slots = PlayerData.Instance.Equipment._slots;
				var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
				for (var i = 0; slots != null && i < slots.Length; i++) {
					var slot = slots[i];
					if (slot == null || places.ContainsKey(slot._slot)) continue;
					var rect = slot.GetComponent<RectTransform>();
					if (rect == null) continue;
					rect.GetWorldCorners(corners);
					var place = Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
					if (place.width < 0.001f || place.height < 0.001f) continue;
					places[slot._slot] = place;
					if (slot._placeholderImage != null && slot._placeholderImage.sprite != null) pictures[slot._slot] = slot._placeholderImage.sprite;
				}
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read where the game puts its equipment slots.", e); }

			// Anything the game didn't give a usable place gets a plain grid.
			var usable = places.Count >= 8;
			if (usable) {
				float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
				foreach (var place in places.Values) {
					left = Mathf.Min(left, place.xMin); right = Mathf.Max(right, place.xMax);
					bottom = Mathf.Min(bottom, place.yMin); top = Mathf.Max(top, place.yMax);
				}
				var scale = Mathf.Min(GearWidth / (right - left), GearHeight / (top - bottom));
				var offsetX = (GearWidth - (right - left) * scale) / 2f;
				var offsetY = (GearHeight - (top - bottom) * scale) / 2f;
				foreach (var pair in places) {
					var place = pair.Value;
					AddBox(pair.Key, offsetX + (place.xMin - left) * scale, -(offsetY + (top - place.yMax) * scale),
						place.width * scale, place.height * scale, pictures.TryGetValue(pair.Key, out var picture) ? picture : null);
				}
				IdleLog.Info($"Best loadouts: gear laid out from the game's {places.Count} equipment slots.");
			} else {
				const float size = 92f, gap = 10f;
				for (var i = 0; i < GearAdvisor.Slots.Length; i++)
					AddBox(GearAdvisor.Slots[i], 20f + (i % 4) * (size + gap), -(20f + (i / 4) * (size + gap)), size, size, null);
				IdleLog.Info($"Best loadouts: the game's equipment slots gave no layout ({places.Count} found), using a plain grid.");
			}
		}

		private static void AddBox(EquipmentSlot slot, float x, float y, float width, float height, Sprite empty) {
			var rect = NewRect("Slot" + slot, _gear);
			TopLeft(rect, x, y, width, height);
			var back = rect.gameObject.AddComponent<Image>();
			back.color = new Color(0f, 0f, 0f, 0.35f);
			back.raycastTarget = false;
			var box = new SlotBox { Rect = rect, Back = back };
			var inset = Mathf.Max(3f, width * 0.08f);
			if (empty != null) {
				var emptyRect = NewRect("Empty", rect);
				Stretch(emptyRect, inset, inset, inset, inset);
				box.Empty = emptyRect.gameObject.AddComponent<Image>();
				box.Empty.sprite = empty;
				box.Empty.preserveAspect = true;
				box.Empty.color = new Color(1f, 1f, 1f, 0.25f);
				box.Empty.raycastTarget = false;
			}
			var iconRect = NewRect("Icon", rect);
			Stretch(iconRect, inset, inset, inset, inset);
			box.Icon = iconRect.gameObject.AddComponent<Image>();
			box.Icon.preserveAspect = true;
			box.Icon.raycastTarget = false;
			box.Icon.enabled = false;
			Boxes[slot] = box;
		}

		private static void DrawGear(Dictionary<EquipmentSlot, Item> set) {
			BuildBoxes();
			foreach (var pair in Boxes) {
				var box = pair.Value;
				Item item = null;
				if (set != null) set.TryGetValue(pair.Key, out item);
				box.Item = item;
				Sprite sprite = null;
				if (item != null) { try { sprite = item.LoadSpriteFromResources(); } catch { /* no picture */ } }
				box.Icon.sprite = sprite;
				box.Icon.enabled = sprite != null;
				box.Back.color = item != null && _ofAll && LoadoutAdvisor.Finished && !LoadoutAdvisor.OwnedIds.Contains(item.ItemId)
					? new Color(0.94f, 0.66f, 0.22f, 0.55f) : new Color(0f, 0f, 0f, 0.35f);
				if (box.Empty != null) box.Empty.enabled = sprite == null;
			}
			if (_gearName != null) _gearName.text = "<color=" + Dim + ">Point at an item to see its name.</color>";
		}

		private static EquipmentSlot _pointedAt = EquipmentSlot.None;

		private static void PointAt() {
			if (_gearName == null || Boxes.Count == 0) return;
			var mouse = (Vector2)Input.mousePosition;
			var found = EquipmentSlot.None;
			SlotBox over = null;
			foreach (var pair in Boxes) {
				if (!RectTransformUtility.RectangleContainsScreenPoint(pair.Value.Rect, mouse, null)) continue;
				found = pair.Key; over = pair.Value;
				break;
			}
			if (found == _pointedAt) return;
			_pointedAt = found;
			if (over == null) _gearName.text = "<color=" + Dim + ">Point at an item to see its name.</color>";
			else _gearName.text = "<color=" + Dim + ">" + GearAdvisor.SlotName(found) + ":</color> " +
			                      (over.Item != null ? "<b>" + GearAdvisor.ItemName(over.Item) + "</b>" : "nothing");
		}

		#endregion

		#region Building the window

		// The best sets from every item in the game, and how far what is owned falls short of them.
		private static void DrawOfAll() {
			var suggestions = LoadoutAdvisor.PossibleSuggestions;
			int targets = 0, topped = 0;
			foreach (var target in LoadoutAdvisor.Targets) {
				if (target.Possible == null) continue;
				targets++;
				if (target.Topped) topped++;
			}
			_summary.text =
				$"<b>{suggestions.Count}</b> loadouts would be the best there is, from every item in the game your levels allow. " +
				(topped == targets ? $"<color={Good}>You already own the best for every enemy.</color>"
					: $"For <color={Good}><b>{topped}</b></color> of {targets} enemies and floor groups you already own the best; " +
					  $"<color={Warn}><b>{targets - topped}</b> could do more damage with gear you don't have.</color>");
			if (suggestions.Count == 0) { _body.text = ""; _page.text = ""; DrawGear(null); ShowBuild(null); return; }
			if (_index >= suggestions.Count) _index = 0;
			var shown = suggestions[_index];
			ShowBuild(shown);
			_page.text = $"Loadout {_index + 1} of {suggestions.Count}";

			var text = new StringBuilder();
			text.Append("<size=22><b>").Append(shown.Mode).Append(" set</b></size> <color=").Append(Dim).Append(">best possible</color>\n");
			var lacking = new List<string>();
			foreach (var slot in GearAdvisor.Slots)
				if (shown.Set.TryGetValue(slot, out var item) && item != null && !LoadoutAdvisor.OwnedIds.Contains(item.ItemId))
					lacking.Add(GearAdvisor.ItemName(item));
			if (lacking.Count == 0) text.Append("<color=").Append(Good).Append(">You own every item of this set.</color>");
			else text.Append("<color=").Append(Warn).Append(">You don't have:</color> ").Append(string.Join(", ", lacking))
				.Append(" <color=").Append(Dim).Append(">(outlined on the right)</color>");
			text.Append("\n\n");
			EnemyLine(text, true);
			text.Append("<b>Best for</b> <color=").Append(Dim).Append(">(damage a second, by the game's own estimate)</color>\n");

			var lines = new List<string>();
			var away = new List<string>();
			var ordered = new List<LoadoutAdvisor.Target>(shown.Targets);
			ordered.Sort((a, b) => a.Topped != b.Topped ? (a.Topped ? 1 : -1) : string.CompareOrdinal(a.Name, b.Name));
			var floorsFine = new List<LoadoutAdvisor.Target>();
			var floorsShort = new List<LoadoutAdvisor.Target>();
			foreach (var target in ordered) {
				if (target.Tower) { (target.Topped ? floorsFine : floorsShort).Add(target); continue; }
				if (!LoadoutGuide.CanBeSet(target.TaskId, target.Name)) {
					away.Add("<color=" + Dim + ">" + target.Name + " <b>" + Number(target.PossibleDps) + "</b></color>");
					continue;
				}
				lines.Add(target.Name + " <b>" + Number(target.PossibleDps) + "</b>" +
				          (target.Topped ? " <color=" + Good + ">you own the best</color>"
					          : " <color=" + Warn + ">" + Number(target.BestDps) + " with what you own</color>"));
			}
			foreach (var group in new[] { floorsShort, floorsFine }) {
				if (group.Count == 0) continue;
				var numbers = new List<int>();
				double low = double.MaxValue, high = 0, lowOwned = double.MaxValue, highOwned = 0;
				foreach (var target in group) {
					numbers.AddRange(target.Floors);
					low = Math.Min(low, target.PossibleDps); high = Math.Max(high, target.PossibleDps);
					lowOwned = Math.Min(lowOwned, target.BestDps); highOwned = Math.Max(highOwned, target.BestDps);
				}
				numbers.Sort();
				lines.Add("Tower floor" + (numbers.Count > 1 ? "s " : " ") + Ranges(numbers) + " <b>" + Span(low, high) + "</b>" +
				          (group == floorsFine ? " <color=" + Good + ">you own the best</color>"
					          : " <color=" + Warn + ">" + Span(lowOwned, highOwned) + " with what you own</color>"));
			}
			if (away.Count > 0) {
				lines.Add("<b>No loadout setting of their own</b> <color=" + Dim + ">(event enemies, and a changing weakness: swap to these yourself)</color>");
				lines.AddRange(away);
			}
			const int room = 20;
			for (var i = 0; i < lines.Count; i++) {
				if (i == room - 1 && lines.Count > room) {
					text.Append("<color=").Append(Dim).Append(">and ").Append(lines.Count - i).Append(" more</color>");
					break;
				}
				text.Append(lines[i]).Append('\n');
			}
			_body.text = text.ToString();
			DrawGear(shown.Set);
		}

		// How many loadouts the player has made of those the game allows, and whether the rest fit.
		private static string Room(int missing) {
			try {
				var have = Player.PlayerData.Instance.CombatLoadouts.Loadouts.Count;
				// None may only mean the game hasn't loaded them yet this session.
				if (have == 0)
					return $" <color={Warn}>Your combat loadouts haven't been loaded this session" +
					       (KnownLoadouts.Combat.Count > 0 ? $" ({KnownLoadouts.Combat.Count} are remembered from last time)" : "") +
					       ". Open Combat loadouts once, then press Check again, so this can compare against them.</color>";
				var most = IdleMMOServer.Scripts.Shared.Content.Combat.CombatLoadoutConstants.MAX_LOADOUTS;
				var text = $" <color={Dim}>You have made {have} of {most} loadouts.</color>";
				if (missing > most - have)
					text += $" <color={Warn}>There is room for only {Math.Max(0, most - have)} more.</color>";
				return text;
			} catch { return ""; }
		}

		private static string Span(double low, double high) =>
			Number(low) == Number(high) ? Number(low) : Number(low) + " to " + Number(high);

		private static bool _ofAll;
		private static TextMeshProUGUI _ofAllLabel;

		private static List<LoadoutAdvisor.Suggestion> Current =>
			_ofAll ? LoadoutAdvisor.PossibleSuggestions : LoadoutAdvisor.Suggestions;

		private static int PageOf(LoadoutAdvisor.Target target) {
			var list = Current;
			for (var i = 0; i < list.Count; i++) if (list[i].Targets.Contains(target)) return i;
			return -1;
		}

		// Owned gear or best possible. The page stays on the chosen enemy, or else on the loadout
		// that shares the most enemies with the one that was showing.
		private static void Switch() {
			var before = Current;
			var was = _index < before.Count ? before[_index] : null;
			_ofAll = !_ofAll;
			_shown = null;
			if (_ofAllLabel != null) _ofAllLabel.text = _ofAll ? "Showing: best possible" : "Showing: owned gear";
			_index = 0;
			if (_enemy != null) { var page = PageOf(_enemy); if (page >= 0) _index = page; return; }
			if (was == null) return;
			var had = new HashSet<LoadoutAdvisor.Target>(was.Targets);
			var most = 0;
			var now = Current;
			for (var i = 0; i < now.Count; i++) {
				var shared = 0;
				foreach (var target in now[i].Targets) if (had.Contains(target)) shared += target.Tower ? target.Floors.Count : 1;
				if (shared > most || (shared == most && shared > 0 && now[i].Mode == was.Mode && now[_index].Mode != was.Mode)) { most = shared; _index = i; }
			}
		}

		#region Choosing an enemy

		private const int PickColumns = 4, PickRows = 13, PickSlots = PickColumns * PickRows;
		private static LoadoutAdvisor.Target _enemy;
		private static readonly List<LoadoutAdvisor.Target> Choices = new List<LoadoutAdvisor.Target>();
		private static int _choicesFor = -1, _pickPage;
		private static TextMeshProUGUI _choiceLabel, _pickPageLabel;
		private static GameObject _picker;
		private static readonly List<TextMeshProUGUI> PickLabels = new List<TextMeshProUGUI>();
		private static readonly List<GameObject> PickButtons = new List<GameObject>();

		private static void ShowChoice() {
			if (_choiceLabel != null) _choiceLabel.text = _enemy != null ? _enemy.Name : "Choose an enemy";
		}

		private static void FillChoices() {
			if (_choicesFor == LoadoutAdvisor.Evaluations) return;
			_choicesFor = LoadoutAdvisor.Evaluations;
			Choices.Clear();
			foreach (var target in LoadoutAdvisor.Targets) if (target.Best != null) Choices.Add(target);
			Choices.Sort((a, b) => a.Tower != b.Tower ? (a.Tower ? 1 : -1)
				: a.Tower ? a.Floors[0].CompareTo(b.Floors[0]) : string.CompareOrdinal(a.Name, b.Name));
			_enemy = null;
			_pickPage = 0;
			ShowChoice();
			if (_picker != null) _picker.SetActive(false);
		}

		// The list of enemies to choose from: it covers the lower part of the window while open.
		private static void TogglePicker() {
			if (_picker == null) return;
			_picker.SetActive(!_picker.activeSelf);
			if (_picker.activeSelf) { _picker.transform.SetAsLastSibling(); ShowPickPage(); }
		}

		private static void PickPage(int by) {
			var pages = Math.Max(1, (Choices.Count + PickSlots - 1) / PickSlots);
			_pickPage = ((_pickPage + by) % pages + pages) % pages;
			ShowPickPage();
		}

		private static void ShowPickPage() {
			var pages = Math.Max(1, (Choices.Count + PickSlots - 1) / PickSlots);
			if (_pickPage >= pages) _pickPage = 0;
			for (var i = 0; i < PickSlots; i++) {
				var at = _pickPage * PickSlots + i;
				PickButtons[i].SetActive(at < Choices.Count);
				if (at < Choices.Count) PickLabels[i].text = Choices[at].Name;
			}
			if (_pickPageLabel != null) _pickPageLabel.text = $"Page {_pickPage + 1} of {pages}";
		}

		private static void Chosen(LoadoutAdvisor.Target target) {
			_enemy = target;
			if (_enemy != null) { var page = PageOf(_enemy); if (page >= 0) _index = page; }
			_shown = null;
			ShowChoice();
			if (_picker != null) _picker.SetActive(false);
		}

		private static void AddPicker(RectTransform panel) {
			var open = MakeButton("Enemy", panel, "Choose an enemy", TogglePicker);
			TopLeft(open, 368, -134, 214, 40);
			_choiceLabel = open.GetComponentInChildren<TextMeshProUGUI>(true);
			_choiceLabel.enableAutoSizing = true;
			_choiceLabel.fontSizeMin = 10;
			_choiceLabel.fontSizeMax = 20;
			_choiceLabel.enableWordWrapping = false;

			var list = NewRect("EnemyList", panel);
			TopLeft(list, 16, -182, PanelWidth - 32, PanelHeight - 182 - 12);
			list.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.14f, 1f);
			_picker = list.gameObject;

			var any = MakeButton("Any", list, "Any enemy", () => Chosen(null));
			TopLeft(any, 12, -10, 200, 36);
			var previous = MakeButton("Previous", list, "<", () => PickPage(-1));
			TopLeft(previous, 230, -10, 44, 36);
			_pickPageLabel = CraftCalculatorPopup.Text("Page", list, "", 18, TextAlignmentOptions.Center);
			TopLeft(_pickPageLabel.rectTransform, 280, -10, 160, 36);
			var next = MakeButton("Next", list, ">", () => PickPage(1));
			TopLeft(next, 446, -10, 44, 36);
			var close = MakeButton("Close", list, "Close", TogglePicker);
			TopLeft(close, PanelWidth - 32 - 12 - 120, -10, 120, 36);

			var width = (PanelWidth - 32 - 24 - (PickColumns - 1) * 8f) / PickColumns;
			const float height = 40f;
			PickLabels.Clear(); PickButtons.Clear();
			for (var i = 0; i < PickSlots; i++) {
				var slot = i;
				var button = MakeButton("Pick" + i, list, "", () => {
					var at = _pickPage * PickSlots + slot;
					if (at < Choices.Count) Chosen(Choices[at]);
				});
				TopLeft(button, 12 + (i % PickColumns) * (width + 8f), -58 - (i / PickColumns) * (height + 6f), width, height);
				var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
				label.enableAutoSizing = true;
				label.fontSizeMin = 10;
				label.fontSizeMax = 18;
				label.enableWordWrapping = false;
				PickLabels.Add(label);
				PickButtons.Add(button.gameObject);
			}
			_picker.SetActive(false);
		}

		// The chosen enemy on its own line, above the list.
		private static void EnemyLine(StringBuilder text, bool ofAll) {
			if (_enemy == null) return;
			text.Append("<color=#FFD966><b>").Append(_enemy.Name).Append("</b></color> ");
			if (ofAll)
				text.Append("<b>").Append(Number(_enemy.PossibleDps)).Append("</b> a second with this set")
					.Append(_enemy.Topped ? ", and you own it." : ", " + Number(_enemy.BestDps) + " with what you own.");
			else
				text.Append("<b>").Append(Number(_enemy.BestDps)).Append("</b> a second with this set")
					.Append(_enemy.Fine ? ", and its loadout is fine."
						: _enemy.AssignedDps < 0 ? ". It has no loadout set."
						: ", " + Number(_enemy.AssignedDps) + " now with " + _enemy.AssignedName + ".");
			if (!ofAll) {
				// Worked out once for each enemy looked at.
				if (_potionFor != _enemy) {
					_potionFor = _enemy;
					_potionLine = null;
					if (LoadoutAdvisor.PotionCheck(_enemy, out _, out var without, out var otherMode, out var otherDps))
						_potionLine = $"\n<color={Dim}>Without the potions you have running: {Number(without)} a second. " +
						              (otherDps > without * 1.005 ? $"Your {otherMode} set would then do better, at {Number(otherDps)}."
							              : "This set would still be your best.") + "</color>";
				}
				if (_potionLine != null) text.Append(_potionLine);
			}
			text.Append("\n\n");
		}

		#endregion

		#region Building it in the game

		private static LoadoutAdvisor.Target _potionFor;
		private static string _potionLine;
		private static TextMeshProUGUI _buildLabel;
		private static LoadoutAdvisor.Suggestion _toBuild;

		private static void ShowBuild(LoadoutAdvisor.Suggestion shown) {
			_toBuild = null;
			if (_buildLabel == null) return;
			if (shown == null) _buildLabel.text = "Build";
			else if (shown.OfAll) {
				var owned = true;
				foreach (var item in shown.Set.Values) if (!LoadoutAdvisor.OwnedIds.Contains(item.ItemId)) owned = false;
				if (owned) { _toBuild = shown; _buildLabel.text = shown.Existing != null ? "Assign" : "Build"; }
				else _buildLabel.text = "Not all owned";
			} else { _toBuild = shown; _buildLabel.text = shown.Existing != null ? "Assign" : "Build"; }
		}

		private static GameObject _offer;
		private static TextMeshProUGUI _offerText, _offerEdit;
		private static int _spareId = -1;

		private static void StartBuild() {
			if (_toBuild == null) return;
			if (_toBuild.Existing != null || !FindSpare(_toBuild, out _spareId, out var name, out var differ)) {
				LoadoutGuide.Begin(_toBuild, _toBuild.Existing);
				Hide();
				return;
			}
			// A loadout that isn't needed as it is and is close to this set: it could be edited instead.
			_offerText.text = $"Your loadout <b>{name}</b> isn't the best for anything as it is, and differs from this set in " +
			                  $"<b>{differ}</b> {(differ == 1 ? "item" : "items")}. You can change it into this set, or make a new loadout.";
			_offerEdit.text = "Edit " + name;
			_offer.SetActive(true);
			_offer.transform.SetAsLastSibling();
		}

		private static void Offered(bool edit) {
			_offer.SetActive(false);
			if (_toBuild == null) return;
			LoadoutGuide.Begin(_toBuild, null, edit ? _spareId : -1);
			Hide();
		}

		// The player's loadout nearest to a set, among those no suggestion counts as already made.
		private static bool FindSpare(LoadoutAdvisor.Suggestion wanted, out int id, out string name, out int differ) {
			id = -1; name = null; differ = int.MaxValue;
			try {
				var taken = new HashSet<string>();
				foreach (var list in new[] { LoadoutAdvisor.Suggestions, LoadoutAdvisor.PossibleSuggestions })
					foreach (var group in list) if (group.Existing != null) taken.Add(group.Existing);
				var store = Player.PlayerData.Instance.CombatLoadouts;
				if (store == null || store.Loadouts == null) return false;
				foreach (var pair in store.Loadouts) {
					var loadout = pair.Value;
					if (loadout == null || loadout.Items == null || taken.Contains(loadout.Name)) continue;
					var holds = new Dictionary<EquipmentSlot, int>();
					for (var i = 0; i < loadout.Items.Count; i++)
						if (ItemDatabase.ItemList.TryGetValue(loadout.Items[i], out var item) && item != null) holds[item.EquipmentSlot] = item.ItemId;
					var wrong = 0;
					foreach (var slot in wanted.Set)
						if (!holds.TryGetValue(slot.Key, out var has) || has != slot.Value.ItemId) wrong++;
					if (wrong >= differ) continue;
					differ = wrong; id = pair.Key; name = loadout.Name;
				}
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't look for a loadout to edit.", e); return false; }
			// Worth offering only when most of it can stay.
			return id >= 0 && differ > 0 && differ <= Math.Max(1, wanted.Set.Count / 2);
		}

		private static void AddOffer(RectTransform panel) {
			var box = NewRect("Offer", panel);
			box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
			box.sizeDelta = new Vector2(640, 250);
			box.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.09f, 0.13f, 1f);
			_offer = box.gameObject;
			_offerText = CraftCalculatorPopup.Text("Text", box, "", 19, TextAlignmentOptions.TopLeft);
			TopLeft(_offerText.rectTransform, 24, -20, 592, 120);
			_offerText.richText = true;
			_offerText.enableWordWrapping = true;
			var edit = MakeButton("Edit", box, "Edit", () => Offered(true));
			TopLeft(edit, 24, -150, 290, 44);
			_offerEdit = edit.GetComponentInChildren<TextMeshProUGUI>(true);
			_offerEdit.enableAutoSizing = true;
			_offerEdit.fontSizeMin = 10;
			_offerEdit.fontSizeMax = 20;
			_offerEdit.enableWordWrapping = false;
			var fresh = MakeButton("New", box, "Make a new one", () => Offered(false));
			TopLeft(fresh, 326, -150, 290, 44);
			var cancel = MakeButton("Cancel", box, "Cancel", () => _offer.SetActive(false));
			TopLeft(cancel, 24, -200, 592, 36);
			_offer.SetActive(false);
		}

		#endregion

		private static bool _triedSaved, _gearChanged, _full, _logGather;

		private static void FullCheck() {
			_full = true;
			Recheck();
		}

		private static float _changedAt = -1f;
		private static string _changedStamp;
		private static TextMeshProUGUI _age;
		private static float _nextAge;

		// Beside the title: when the results were worked out, and whether the gear has changed since.
		private static void ShowAge() {
			if (_age == null || Time.unscaledTime < _nextAge) return;
			_nextAge = Time.unscaledTime + 5f;
			if (LoadoutAdvisor.Refreshing) { _age.text = "<color=" + Warn + ">Reading your loadouts again...</color>"; _nextAge = Time.unscaledTime + 0.5f; return; }
			if (LoadoutAdvisor.Working || !LoadoutAdvisor.Finished || LoadoutAdvisor.CheckedAt == null) { _age.text = ""; return; }
			var ago = DateTime.UtcNow - LoadoutAdvisor.CheckedAt.Value;
			var when = ago.TotalMinutes < 2 ? "just now"
				: ago.TotalMinutes < 90 ? (int)ago.TotalMinutes + " minutes ago"
				: ago.TotalHours < 36 ? (int)Math.Round(ago.TotalHours) + " hours ago"
				: (int)Math.Round(ago.TotalDays) + " days ago";
			_age.text = "<color=" + Dim + ">Last checked " + when + ".</color>" +
			            (_gearChanged ? " <color=" + Warn + ">Your gear has changed since: press Check again.</color>" : "");
		}

		private static void Fit() {
			if (_panel == null) return;
			var screen = _root.GetComponent<RectTransform>().rect;
			var scale = 1f;
			if (screen.height > 1f) scale = Mathf.Min(scale, (screen.height - 24f) / PanelHeight);
			if (screen.width > 1f) scale = Mathf.Min(scale, (screen.width - 24f) / PanelWidth);
			_panel.localScale = Vector3.one * Mathf.Max(0.4f, scale);
		}

		private static void Build() {
			_root = new GameObject("IdlePlusBestLoadouts");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30000;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = NewRect("Dim", _root.transform);
			Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var panel = NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);
			_panel = panel;

			var header = NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			var title = CraftCalculatorPopup.Text("Title", header, "Best loadouts", 26, TextAlignmentOptions.Left);
			Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			_age = CraftCalculatorPopup.Text("Age", header, "", 17, TextAlignmentOptions.Left);
			Stretch(_age.rectTransform, 230, 0, 275, 0);
			_age.richText = true;
			var close = MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);
			var whole = MakeButton("Full", header, "Check everything", FullCheck);
			whole.anchorMin = whole.anchorMax = whole.pivot = new Vector2(1, 0.5f);
			whole.anchoredPosition = new Vector2(-62, 0);
			whole.sizeDelta = new Vector2(200, 40);

			_summary = CraftCalculatorPopup.Text("Summary", panel, "", 18, TextAlignmentOptions.TopLeft);
			TopLeft(_summary.rectTransform, 24, -68, PanelWidth - 48, 56);
			_summary.richText = true;
			_summary.enableWordWrapping = true;

			var previous = MakeButton("Previous", panel, "<", () => Step(-1));
			TopLeft(previous, 24, -134, 48, 40);
			_page = CraftCalculatorPopup.Text("Page", panel, "", 20, TextAlignmentOptions.Center);
			TopLeft(_page.rectTransform, 80, -134, 220, 40);
			var next = MakeButton("Next", panel, ">", () => Step(1));
			TopLeft(next, 308, -134, 48, 40);
			var again = MakeButton("Again", panel, "Check again", Recheck);
			TopLeft(again, PanelWidth - 24 - 170, -134, 170, 40);
			var which = MakeButton("Which", panel, "Showing: owned gear", Switch);
			TopLeft(which, PanelWidth - 24 - 170 - 12 - 250, -134, 250, 40);
			var build = MakeButton("Build", panel, "Build", StartBuild);
			TopLeft(build, 594, -134, 178, 40);
			_buildLabel = build.GetComponentInChildren<TextMeshProUGUI>(true);
			AddPicker(panel);
			AddOffer(panel);
			_ofAllLabel = which.GetComponentInChildren<TextMeshProUGUI>(true);
			if (_ofAll) _ofAllLabel.text = "Showing: best possible";

			_body = CraftCalculatorPopup.Text("Body", panel, "", 17, TextAlignmentOptions.TopLeft);
			TopLeft(_body.rectTransform, 24, -190, ListWidth, PanelHeight - 190 - 96);

			_gear = NewRect("Gear", panel);
			TopLeft(_gear, PanelWidth - 24 - GearWidth, -190, GearWidth, GearHeight);
			_gearName = CraftCalculatorPopup.Text("GearName", panel, "", 18, TextAlignmentOptions.Top);
			TopLeft(_gearName.rectTransform, PanelWidth - 24 - GearWidth, -190 - GearHeight - 10, GearWidth, 50);
			_gearName.richText = true;
			_gearName.enableWordWrapping = true;
			_body.richText = true;
			_body.enableWordWrapping = true;
			_body.overflowMode = TextOverflowModes.Truncate;

			var foot = CraftCalculatorPopup.Text("Foot", panel,
				"Idle Plus only shows this. Loadouts are kept on the game's server, so it never makes, changes or assigns one. " +
				"Owned gear is what you wear and what is in your inventory; best possible is every item your levels allow. Both are judged with the potions you have running now and the stance (accurate, aggressive...) you have set " +
				"for each kind of weapon. Only damage is compared, not how well a set protects you. Tower floors are judged against the enemies a party meets there.",
				14, TextAlignmentOptions.BottomLeft);
			foot.rectTransform.anchorMin = new Vector2(0, 0); foot.rectTransform.anchorMax = new Vector2(1, 0);
			foot.rectTransform.pivot = new Vector2(0.5f, 0);
			foot.rectTransform.anchoredPosition = new Vector2(0, 14);
			foot.rectTransform.sizeDelta = new Vector2(-48, 70);
			foot.enableWordWrapping = true;
			foot.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		internal static RectTransform NewRect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		internal static void Stretch(RectTransform rect, float left = 0, float bottom = 0, float right = 0, float top = 0) {
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = new Vector2(left, bottom);
			rect.offsetMax = new Vector2(-right, -top);
		}

		internal static void TopLeft(RectTransform rect, float x, float y, float width, float height) {
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = new Vector2(x, y);
			rect.sizeDelta = new Vector2(width, height);
		}

		internal static RectTransform MakeButton(string name, Transform parent, string label, Action onClick) {
			var rect = NewRect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = new Color(0.22f, 0.26f, 0.33f, 1f);
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Best loadouts button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 20, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
