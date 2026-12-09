using System;
using System.Collections.Generic;
using System.Text;
using Databases;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Inventory;
using Navigation;
using Scripts.Shared.Data.Content.Skills;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// The "best in slot" button next to the equipment, and the window it
	/// opens. The button turns amber while the gear worn isn't the best owned
	/// for the running task. Everything here only shows information: the mod
	/// never equips or unequips anything.
	/// </summary>
	public static class BestInSlotWindow {

		private const string ButtonName = "IdlePlusBestInSlotButton";

		private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
		private static readonly Color PanelColor = new Color(0.10f, 0.12f, 0.16f, 0.98f);
		private static readonly Color HeaderColor = new Color(0.16f, 0.19f, 0.25f, 1f);
		private static readonly Color RowColor = new Color(1f, 1f, 1f, 0.04f);
		private static readonly Color NeutralButtonColor = new Color(0.25f, 0.28f, 0.35f, 1f);
		private static readonly Color WarnColor = new Color(1f, 0.74f, 0.25f, 1f);

		private const string Dim = "#9AA3B2";
		private const string Good = "#7CD992";
		private const string Warn = "#F5C04A";
		private const string Info = "#7FB8FF";

		private const float RowHeight = 44f;
		private const float FixedHeight = 56 + 56 + 62 + 30 + 64;   // everything but the rows
		private const float ColSlot = 20f, ColWorn = 150f, ColBest = 470f, ColUpgrade = 800f, PanelWidth = 1180f;

		// The button.
		private static GameObject _button;
		private static Image _buttonImage;
		private static GameObject _badge;
		private static Main.HoverableInformationText _buttonHover;
		private static float _nextLook, _nextCheck;
		private static bool _loggedError, _loggedWindowError;

		// The window.
		private static GameObject _root;
		private static TextMeshProUGUI _contextLabel, _summary;
		private static RectTransform _rows, _panel;
		private static readonly List<GearContext> Contexts = new List<GearContext>();
		private static int _contextIndex;
		private static string _contextChoice;       // what the player last picked, kept across refreshes
		private static string _shown;
		private static float _nextRefresh;

		public static bool IsOpen => _root != null && _root.activeSelf;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				if (IsOpen && Time.unscaledTime >= _nextRefresh) Refresh();

				if (Time.unscaledTime < _nextLook) return;
				_nextLook = Time.unscaledTime + 1f;

				if (NavigationManager.Instance == null) { _button = null; if (IsOpen) Hide(); return; }
				if (!ModSettings.Features.BestInSlot.Value) {
					if (_button != null) { Object.Destroy(_button); _button = null; }
					if (IsOpen) Hide();
					return;
				}
				if (_button == null) BuildButton();
				else PlaceButton(_button.transform);
				if (_button == null || !_button.activeInHierarchy) return;
				if (Time.unscaledTime < _nextCheck) return;
				_nextCheck = Time.unscaledTime + 3f;
				CheckActiveTask();
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Best in slot failed.", e);
			}
		}

		#region The button

		private static string _placedAt;

		/// <summary>
		/// Puts the button after the game's own buttons beside the equipment: it continues the row
		/// or column they make, past whichever of them is last (the game added Wardrobe there).
		/// Checked again every second, since the game shows and hides its buttons.
		/// </summary>
		private static void PlaceButton(Transform button) {
			var holder = button.parent;
			var pets = holder != null ? holder.Find("PetsButton") : null;
			var equipment = holder != null ? holder.Find("EquipmentButton") : null;
			if (pets == null || equipment == null) return;
			var petsRect = pets.GetComponent<RectTransform>();
			var first = (Vector2)equipment.localPosition;
			var step = (Vector2)pets.localPosition - first;
			var length = step.magnitude;
			if (length < 1f) return;
			var along = step / length;

			// The game's other buttons, wherever they hang: its siblings here, and Wardrobe.
			var others = new List<Vector2>();
			var names = "";
			for (var i = 0; i < holder.childCount; i++) {
				var child = holder.GetChild(i);
				// Wardrobe appears a moment after the others: its place is kept for it from the start.
				var later = child.name.IndexOf("Wardrobe", StringComparison.OrdinalIgnoreCase) >= 0;
				if (child == button || child == equipment || (!child.gameObject.activeInHierarchy && !later)) continue;
				others.Add(child.localPosition);
				names += child.name + " ";
			}
			foreach (var wardrobe in Resources.FindObjectsOfTypeAll<global::UI.WardrobeButton>()) {
				if (wardrobe == null || !wardrobe.gameObject.scene.IsValid() || !wardrobe.gameObject.activeInHierarchy) continue;
				if (wardrobe.transform.parent == holder) continue;
				others.Add(holder.InverseTransformPoint(wardrobe.transform.position));
				names += "Wardrobe(" + wardrobe.transform.parent.name + ") ";
			}

			Vector2 target;
			if (Mathf.Abs(step.y) >= Mathf.Abs(step.x)) {
				// A column: one step past the last button in it.
				var last = (Vector2)pets.localPosition;
				foreach (var other in others) {
					var offset = other - first;
					var across = offset - along * Vector2.Dot(offset, along);
					if (across.magnitude > length * 0.75f) continue;
					if (Vector2.Dot(offset, along) > Vector2.Dot(last - first, along)) last = other;
				}
				target = last + step;
			} else {
				// Side by side: underneath, below anything already there.
				var height = petsRect.rect.height > 1f ? petsRect.rect.height : 40f;
				target = new Vector2((pets.localPosition.x + first.x) / 2f, Mathf.Min(pets.localPosition.y, first.y) - height - 6f);
				for (var tries = 0; tries < 4; tries++) {
					var taken = false;
					foreach (var other in others)
						if (Mathf.Abs(other.y - target.y) < height * 0.8f && Mathf.Abs(other.x - target.x) < length) taken = true;
					if (!taken) break;
					target.y -= height + 6f;
				}
			}
			if (((Vector2)button.localPosition - target).sqrMagnitude > 0.25f)
				button.localPosition = new Vector3(target.x, target.y, button.localPosition.z);
			var where = target + " after " + names;
			if (where == _placedAt) return;
			_placedAt = where;
			IdleLog.Info($"Best in slot button placed at {where}(equipment {first}, pets {(Vector2)pets.localPosition}).");
		}

		private static void BuildButton() {
			EquipmentPanelManager manager = null;
			foreach (var found in Resources.FindObjectsOfTypeAll<EquipmentPanelManager>()) {
				if (found == null || !found.gameObject.scene.IsValid()) continue;
				manager = found;
				break;
			}
			if (manager == null) return;
			var holder = manager.transform.Find("Buttons");
			var pets = holder != null ? holder.Find("PetsButton") : null;
			var equipment = holder != null ? holder.Find("EquipmentButton") : null;
			if (pets == null || equipment == null) return;

			var old = holder.Find(ButtonName);
			if (old != null) Object.Destroy(old.gameObject);

			var clone = Object.Instantiate(pets.gameObject, holder);
			clone.name = ButtonName;
			for (var i = clone.transform.childCount - 1; i >= 0; i--)
				Object.DestroyImmediate(clone.transform.GetChild(i).gameObject);

			_placedAt = null;
			PlaceButton(clone.transform);

			_buttonImage = clone.GetComponent<Image>();
			if (_buttonImage != null) {
				_buttonImage.sprite = BestInSlotIcon.Sprite;
				_buttonImage.preserveAspect = true;
				_buttonImage.color = Color.white;
			}

			_buttonHover = clone.GetComponent<Main.HoverableInformationText>();
			if (_buttonHover != null) {
				try { _buttonHover.TextProvider = null; } catch { /* keeps the custom text */ }
				_buttonHover.SetCustomText("Best in slot");
			}

			var button = clone.GetComponent<Button>();
			if (button != null) {
				button.onClick = new Button.ButtonClickedEvent();
				button.onClick.AddListener((UnityAction)(() => {
					try { if (IsOpen) Hide(); else Show(); }
					catch (Exception e) { IdleLog.Error("Couldn't open the best in slot window.", e); }
				}));
			}

			// A small mark in the corner while something better is owned.
			var badge = NewRect("Badge", clone.transform);
			badge.anchorMin = badge.anchorMax = badge.pivot = new Vector2(1f, 1f);
			badge.anchoredPosition = new Vector2(4f, 4f);
			badge.sizeDelta = new Vector2(18f, 18f);
			var badgeImage = badge.gameObject.AddComponent<Image>();
			badgeImage.color = new Color(0.85f, 0.25f, 0.2f, 1f);
			badgeImage.raycastTarget = false;
			var mark = CraftCalculatorPopup.Text("Mark", badge, "!", 15, TextAlignmentOptions.Center);
			Stretch(mark.rectTransform);
			mark.fontStyle = FontStyles.Bold;
			_badge = badge.gameObject;
			_badge.SetActive(false);

			clone.SetActive(true);
			_button = clone;
			_nextCheck = 0f;
		}

		// Is the gear worn the best owned for what the player is doing right now?
		private static void CheckActiveTask() {
			var context = GearAdvisor.ForActiveTask();
			var advice = context != null ? GearAdvisor.Evaluate(context) : null;
			var swaps = advice != null ? advice.Swaps : 0;

			if (_badge != null && _badge.activeSelf != swaps > 0) _badge.SetActive(swaps > 0);
			if (_buttonImage != null) _buttonImage.color = swaps > 0 ? WarnColor : Color.white;
			if (_buttonHover == null) return;

			string text;
			if (context == null) text = "Best in slot\nNo task running.";
			else if (swaps == 0) text = "Best in slot\nYou wear the best gear you own for " + GearAdvisor.ModeName(context) + ".";
			else text = "Best in slot\n" + swaps + (swaps == 1 ? " slot" : " slots") +
			            " could be better for " + GearAdvisor.ModeName(context) + ". Click to see.";
			if (_buttonHover.CustomText != text) _buttonHover.SetCustomText(text);
		}

		#endregion

		#region The window

		public static void Show() {
			if (_root == null) Build();
			_contextChoice = null;      // open on the running task
			_shown = null;
			_root.SetActive(true);
			_root.transform.SetAsLastSibling();
			Refresh();
		}

		public static void Hide() {
			if (_root != null) _root.SetActive(false);
		}

		/// <summary>Opens the window on a skill's best gear.</summary>
		internal static void ShowFor(Scripts.Shared.Data.Content.Skills.Skill skill) {
			Show();
			_useLoadout = true;
			_contextChoice = GearMode.Skilling + ":" + skill;
			_shown = null;
			Refresh();
		}

		private static void BuildContexts() {
			Contexts.Clear();
			var active = GearAdvisor.ForActiveTask();
			if (active != null) Contexts.Add(active);
			foreach (var mode in new[] { GearMode.Melee, GearMode.Archery, GearMode.Magic })
				Contexts.Add(new GearContext { Mode = mode });
			foreach (var skill in GearAdvisor.SkillingSkills)
				Contexts.Add(new GearContext { Mode = GearMode.Skilling, Skill = skill });

			_contextIndex = 0;
			if (_contextChoice == null) {
				// Idle: start on the style of the weapon in hand.
				if (active == null) {
					var style = GearAdvisor.EquippedStyle();
					for (var i = 0; i < Contexts.Count; i++)
						if (Contexts[i].Mode == style) { _contextIndex = i; break; }
				}
				return;
			}
			for (var i = 0; i < Contexts.Count; i++) {
				var c = Contexts[i];
				if (c.Task == null && c.Mode + ":" + c.Skill == _contextChoice) { _contextIndex = i; break; }
			}
		}

		private static void Step(int by) {
			if (Contexts.Count == 0) return;
			_contextIndex = ((_contextIndex + by) % Contexts.Count + Contexts.Count) % Contexts.Count;
			var c = Contexts[_contextIndex];
			_contextChoice = c.Task != null ? null : c.Mode + ":" + c.Skill;
			_shown = null;
			Refresh();
		}

		private static GameObject _guide;

		// Walks the player through putting the best owned set for this skill into a skilling loadout.
		private static void StartGuide() {
			var context = Contexts[_contextIndex];
			if (context.Combat) return;
			var advice = GearAdvisor.Evaluate(context);
			if (advice == null) return;
			var set = new Dictionary<EquipmentSlot, Item>();
			foreach (var slot in advice.Slots)
				if (slot.Best != null && slot.Helps && string.IsNullOrEmpty(slot.Label) && slot.Slot != EquipmentSlot.None) set[slot.Slot] = slot.Best;
			if (set.Count == 0) return;
			LoadoutGuide.BeginSkilling(set, GearAdvisor.SkillName(context.Skill), TaskDatabase.GetTaskTypeFromSkill(context.Skill));
			Hide();
		}

		private static void Refresh() {
			_nextRefresh = Time.unscaledTime + 1.5f;
			try {
				BuildContexts();
				var context = Contexts[_contextIndex];
				if (_guide != null && _guide.activeSelf == context.Combat) _guide.SetActive(!context.Combat);
				ChooseCompared(context);
				var advice = GearAdvisor.Evaluate(context);

				var label = context.Task != null
					? "Current task: <b>" + (string.IsNullOrEmpty(context.TaskName) ? "" : context.TaskName + " - ") +
					  GearAdvisor.ModeName(context) + "</b>"
					: "<b>" + GearAdvisor.ModeName(context) + "</b>" +
					  (context.Combat ? " <color=" + Dim + ">(no particular monster)</color>" : "");
				if (advice == null) {
					_contextLabel.text = label;
					_summary.text = "The game isn't ready yet.";
					return;
				}

				// Only redraw when something changed.
				var signature = new StringBuilder(context.Key).Append('|').Append(advice.Summary);
				foreach (var slot in advice.Slots)
					signature.Append('|').Append((int)slot.Slot).Append(slot.Label)
						.Append(':').Append(slot.Current != null ? slot.Current.ItemId : -1)
						.Append(':').Append(slot.Best != null ? slot.Best.ItemId : -1)
						.Append(':').Append(slot.SwapNote).Append(':').Append(slot.CurrentNote)
						.Append(':').Append(slot.UpgradeText).Append(':').Append(slot.UpgradeNote);
				var key = signature.ToString();
				Fit(advice.Slots.Count);     // every time, the game window may have been resized
				if (key == _shown) return;
				_shown = key;

				_contextLabel.text = label;
				_summary.text = advice.Summary;
				for (var i = _rows.childCount - 1; i >= 0; i--) Object.Destroy(_rows.GetChild(i).gameObject);

				if (advice.Slots.Count == 0) {
					var none = CraftCalculatorPopup.Text("None", _rows,
						"<color=" + Dim + ">You own nothing that helps with this, and there is nothing to get at your level.</color>",
						18, TextAlignmentOptions.TopLeft);
					Stretch(none.rectTransform, ColSlot, 0, 20, 10);
					return;
				}
				for (var i = 0; i < advice.Slots.Count; i++) AddRow(i, advice.Slots[i]);
			} catch (Exception e) {
				if (_loggedWindowError) return;
				_loggedWindowError = true;
				IdleLog.Error("Best in slot: couldn't fill the window.", e);
			}
		}

		// As tall as its rows need, and shrunk when the game window is too small for it.
		private static void Fit(int rows) {
			if (_panel == null) return;
			rows = Mathf.Max(rows, 3);
			var height = FixedHeight + rows * RowHeight;
			_panel.sizeDelta = new Vector2(PanelWidth, height);
			_rows.sizeDelta = new Vector2(0, rows * RowHeight);
			var screen = _root.GetComponent<RectTransform>().rect;
			var scale = 1f;
			if (screen.height > 1f) scale = Mathf.Min(scale, (screen.height - 24f) / height);
			if (screen.width > 1f) scale = Mathf.Min(scale, (screen.width - 24f) / PanelWidth);
			_panel.localScale = Vector3.one * Mathf.Max(0.4f, scale);
		}

		private static void AddRow(int index, SlotAdvice slot) {
			var row = NewRect("Row" + index, _rows);
			row.anchorMin = new Vector2(0, 1); row.anchorMax = new Vector2(1, 1); row.pivot = new Vector2(0.5f, 1);
			row.anchoredPosition = new Vector2(0, -index * RowHeight);
			row.sizeDelta = new Vector2(0, RowHeight - 2f);
			if (index % 2 == 0) {
				var stripe = row.gameObject.AddComponent<Image>();
				stripe.color = RowColor;
				stripe.raycastTarget = false;
			}

			var name = CraftCalculatorPopup.Text("Slot", row, slot.Label ?? GearAdvisor.SlotName(slot.Slot), 17, TextAlignmentOptions.Left);
			Place(name.rectTransform, ColSlot, ColWorn - ColSlot - 6);
			name.color = new Color(0.72f, 0.75f, 0.82f, 1f);

			// What is worn.
			var worn = slot.Current != null ? GearAdvisor.ItemName(slot.Current) : "<color=" + Dim + ">Empty</color>";
			if (slot.CurrentNote != null) worn += Small(slot.CurrentNote, Good);
			Cell(row, ColWorn, ColBest - ColWorn, slot.Current, worn);

			// The best owned.
			if (!slot.Swap) Cell(row, ColBest, ColUpgrade - ColBest, null, "<color=" + Good + ">Best you own</color>");
			else if (slot.Best == null)
				Cell(row, ColBest, ColUpgrade - ColBest, null,
					"<color=" + Warn + ">Take it off</color>" + Small(slot.SwapNote, Dim));
			else
				Cell(row, ColBest, ColUpgrade - ColBest, slot.Best,
					"<color=" + Warn + ">" + GearAdvisor.ItemName(slot.Best) + "</color>" + Small(slot.SwapNote, Dim));

			// Something better to get.
			if (slot.Upgrade != null)
				Cell(row, ColUpgrade, PanelWidth - ColUpgrade - 16, slot.Upgrade,
					"<color=" + Info + ">" + slot.UpgradeText + "</color>" + Small(slot.UpgradeNote, Dim));
			else Cell(row, ColUpgrade, PanelWidth - ColUpgrade - 16, null, "<color=" + Dim + ">-</color>");
		}

		private static string Small(string note, string colour) =>
			string.IsNullOrEmpty(note) ? "" : "\n<size=13><color=" + colour + ">" + note + "</color></size>";

		private static void Cell(RectTransform row, float x, float width, Item item, string text) {
			var textX = x;
			Sprite sprite = null;
			if (item != null) {
				try { sprite = item.LoadSpriteFromResources(); } catch { /* no picture */ }
			}
			if (sprite != null) {
				var icon = NewRect("Icon", row);
				icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0, 0.5f);
				icon.anchoredPosition = new Vector2(x, 0);
				icon.sizeDelta = new Vector2(32, 32);
				var image = icon.gameObject.AddComponent<Image>();
				image.sprite = sprite;
				image.preserveAspect = true;
				image.raycastTarget = false;
				textX += 38;
			}
			var label = CraftCalculatorPopup.Text("Text", row, text, 16, TextAlignmentOptions.Left);
			Place(label.rectTransform, textX, width - (textX - x) - 6);
			label.richText = true;
			label.enableWordWrapping = false;
			label.overflowMode = TextOverflowModes.Ellipsis;
			label.lineSpacing = -20f;
		}

		private static void Place(RectTransform rect, float x, float width) {
			rect.anchorMin = new Vector2(0, 0); rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 0.5f);
			rect.anchoredPosition = new Vector2(x, 0);
			rect.sizeDelta = new Vector2(width, 0);
		}

		private static void Build() {
			_root = new GameObject("IdlePlusBestInSlot");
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
			dim.gameObject.AddComponent<Image>().color = DimColor;
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var rowCount = GearAdvisor.Slots.Length + 1;
			var panel = NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, FixedHeight + rowCount * RowHeight);
			_panel = panel;
			panel.gameObject.AddComponent<Image>().color = PanelColor;

			var header = NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = HeaderColor;
			var title = CraftCalculatorPopup.Text("Title", header, "Best in slot", 26, TextAlignmentOptions.Left);
			Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			var close = MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			// What the gear is judged for, with arrows to look at other skills and styles.
			var previous = MakeButton("Previous", panel, "<", () => Step(-1));
			TopLeft(previous, 20, -64, 44, 40);
			var next = MakeButton("Next", panel, ">", () => Step(1));
			TopLeft(next, 70, -64, 44, 40);
			_contextLabel = CraftCalculatorPopup.Text("Context", panel, "", 22, TextAlignmentOptions.Left);
			TopLeft(_contextLabel.rectTransform, 130, -64, PanelWidth - 20 - 200 - 12 - 200 - 12 - 130, 40);
			var guide = MakeButton("Guide", panel, "Loadout guide", StartGuide);
			TopLeft(guide, PanelWidth - 20 - 200 - 12 - 200, -64, 200, 40);
			guide.GetComponentInChildren<TextMeshProUGUI>().fontSize = 18;
			_guide = guide.gameObject;
			_contextLabel.richText = true;
			_contextLabel.enableWordWrapping = false;
			_contextLabel.overflowMode = TextOverflowModes.Ellipsis;
			var current = MakeButton("CurrentTask", panel, "Current task", () => {
				_contextChoice = null;
				_shown = null;
				Refresh();
			});
			TopLeft(current, PanelWidth - 20 - 200, -64, 200, 40);
			current.GetComponentInChildren<TextMeshProUGUI>().fontSize = 18;

			_summary = CraftCalculatorPopup.Text("Summary", panel, "", 18, TextAlignmentOptions.TopLeft);
			TopLeft(_summary.rectTransform, 20, -114, PanelWidth - 40, 56);
			_summary.richText = true;
			_summary.enableWordWrapping = true;

			Heading(panel, "Slot", ColSlot);
			var compare = MakeButton("Compare", panel, "Wearing", () => {
				_useLoadout = !_useLoadout;
				_shown = null;
				Refresh();
			});
			TopLeft(compare, ColWorn - 6, -172, 300, 28);
			_compareLabel = compare.GetComponentInChildren<TextMeshProUGUI>();
			_compareLabel.fontSize = 15;
			_compareLabel.alignment = TextAlignmentOptions.Left;
			_compareLabel.margin = new Vector4(6, 0, 6, 0);
			_compareLabel.enableWordWrapping = false;
			_compareLabel.overflowMode = TextOverflowModes.Ellipsis;
			Heading(panel, "Best you own", ColBest);
			Heading(panel, "Better, at your level", ColUpgrade);

			_rows = NewRect("Rows", panel);
			_rows.anchorMin = new Vector2(0, 1); _rows.anchorMax = new Vector2(1, 1); _rows.pivot = new Vector2(0.5f, 1);
			_rows.anchoredPosition = new Vector2(0, -204);
			_rows.sizeDelta = new Vector2(0, rowCount * RowHeight);

			var foot = CraftCalculatorPopup.Text("Foot", panel,
				"Idle Plus only shows this, it never equips anything for you. Skilling adds up the percentages of tools, " +
				"outfits, capes and enchantments. Combat is an estimate from the items' accuracy, strength and attack " +
				"speed; a weapon within 3% of the best is left alone.",
				14, TextAlignmentOptions.BottomLeft);
			foot.rectTransform.anchorMin = new Vector2(0, 0); foot.rectTransform.anchorMax = new Vector2(1, 0);
			foot.rectTransform.pivot = new Vector2(0.5f, 0);
			foot.rectTransform.offsetMin = new Vector2(20, 12);
			foot.rectTransform.offsetMax = new Vector2(-20, 58);
			foot.enableWordWrapping = true;
			foot.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		// The second column compares against what is worn, or against the skill's saved loadout:
		// the one it auto-equips, else the saved loadout nearest to it.
		private static bool _useLoadout;
		private static TextMeshProUGUI _compareLabel;

		private static void ChooseCompared(GearContext context) {
			KnownLoadouts.Loadout chosen = null;
			if (!context.Combat && context.Task == null) {
				var kind = TaskDatabase.GetTaskTypeFromSkill(context.Skill).ToString();
				if (KnownLoadouts.Assigned.TryGetValue(kind, out var named))
					foreach (var known in KnownLoadouts.Skilling.Values)
						if (string.Equals(known.Name, named, StringComparison.OrdinalIgnoreCase) && known.Items.Count > 0) { chosen = known; break; }
				if (chosen == null) {
					var plain = GearAdvisor.Evaluate(context);
					var most = 0;
					if (plain != null)
						foreach (var known in KnownLoadouts.Skilling.Values) {
							var has = 0;
							foreach (var slot in plain.Slots)
								if (slot.Best != null && slot.Helps && string.IsNullOrEmpty(slot.Label) && known.Items.Contains(slot.Best.ItemId)) has++;
							if (has > most) { most = has; chosen = known; }
						}
				}
			}
			if (_compareLabel != null)
				_compareLabel.text = chosen == null ? "Wearing"
					: _useLoadout ? "Loadout: " + chosen.Name + "  <color=#9AA3B2>(click: wearing)</color>"
					: "Wearing  <color=#9AA3B2>(click: loadout " + chosen.Name + ")</color>";
			if (chosen == null || !_useLoadout) return;
			var set = new Dictionary<EquipmentSlot, Item>();
			foreach (var id in chosen.Items)
				if (ItemDatabase.ItemList.TryGetValue(id, out var item) && item != null && item.EquipmentSlot != EquipmentSlot.None) set[item.EquipmentSlot] = item;
			context.Instead = set;
			context.InsteadName = chosen.Name;
		}

		private static void Heading(RectTransform panel, string text, float x) {
			var heading = CraftCalculatorPopup.Text("Heading", panel, text, 15, TextAlignmentOptions.Left);
			TopLeft(heading.rectTransform, x, -174, 320, 26);
			heading.fontStyle = FontStyles.Bold;
			heading.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		private static RectTransform NewRect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Stretch(RectTransform rect, float left = 0, float bottom = 0, float right = 0, float top = 0) {
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = new Vector2(left, bottom);
			rect.offsetMax = new Vector2(-right, -top);
		}

		private static void TopLeft(RectTransform rect, float x, float y, float width, float height) {
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = new Vector2(x, y);
			rect.sizeDelta = new Vector2(width, height);
		}

		private static RectTransform MakeButton(string name, Transform parent, string label, Action onClick) {
			var rect = NewRect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = NeutralButtonColor;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Best in slot button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 20, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
