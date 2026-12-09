using System;
using System.Collections.Generic;
using Databases;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using Popups;
using Scripts.Shared.Data.Content.Skills;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// Opened from the "Best loadouts" button on the game's Loadouts popup: for every skill, the
	/// best gear the player owns, which of their loadouts already holds it, and a guide to make
	/// one. It only shows things; the player makes and saves the loadout.
	/// </summary>
	public static class SkillLoadoutWindow {

		private const float PanelWidth = 1240, RowHeight = 44, Top = 112;
		private const string Dim = "#9AA3B2", Good = "#7CD67C", Warn = "#F0B44C";

		private static GameObject _root;
		private static RectTransform _rows;
		private static TextMeshProUGUI _summary;

		public static bool IsOpen => _root != null && _root.activeSelf;

		public static void Hide() { if (_root != null) _root.SetActive(false); }

		public static void Show() {
			try {
				if (_root == null) Build();
				_root.SetActive(true);
				_root.transform.SetAsLastSibling();
				Fill();
			} catch (Exception e) { IdleLog.Error("Best loadouts for skills could not be shown.", e); }
		}

		private static void Build() {
			_root = new GameObject("IdlePlusSkillLoadouts");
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

			var dim = LoadoutWindow.NewRect("Dim", _root.transform);
			LoadoutWindow.Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var height = Top + GearAdvisor.SkillingSkills.Length * RowHeight + 20;
			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, height);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			var title = CraftCalculatorPopup.Text("Title", header, "Best loadouts for skills", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			var close = LoadoutWindow.MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			_summary = CraftCalculatorPopup.Text("Summary", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(_summary.rectTransform, 20, -64, PanelWidth - 40, 44);
			_summary.richText = true;
			_summary.enableWordWrapping = true;

			_rows = LoadoutWindow.NewRect("Rows", panel);
			LoadoutWindow.Stretch(_rows);
		}

		private static Dictionary<EquipmentSlot, Item> BestSet(Skill skill) {
			var set = new Dictionary<EquipmentSlot, Item>();
			var advice = GearAdvisor.Evaluate(new GearContext { Mode = GearMode.Skilling, Skill = skill });
			if (advice == null) return set;
			foreach (var slot in advice.Slots)
				if (slot.Best != null && slot.Helps && string.IsNullOrEmpty(slot.Label) && slot.Slot != EquipmentSlot.None) set[slot.Slot] = slot.Best;
			return set;
		}

		private static void Fill() {
			for (var i = _rows.childCount - 1; i >= 0; i--) Object.Destroy(_rows.GetChild(i).gameObject);

			// The player's loadouts as last seen: the game only loads each one when it is chosen.
			KnownLoadouts.Tick();
			var names = new List<string>();
			var contents = new List<HashSet<int>>();
			foreach (var pair in KnownLoadouts.Skilling) {
				if (pair.Value.Items.Count == 0) continue;
				names.Add(pair.Value.Name);
				contents.Add(pair.Value.Items);
			}
			var unseen = Math.Max(0, KnownLoadouts.SkillingListed - KnownLoadouts.Skilling.Count);
			_summary.text = $"<color={Dim}>The best gear you own for each skill, and whether one of your loadouts already holds it. " +
			                (unseen > 0 ? $"<color={Warn}>{unseen} of your {KnownLoadouts.SkillingListed} loadouts haven't been seen yet: choose each once in the list and it is remembered from then on.</color> "
				                : $"All {KnownLoadouts.SkillingListed} loadouts are known. ") +
			                (KnownLoadouts.Assigned.Count == 0 ? "Open \"Configure for tasks\" once to see what each skill auto-equips." : "") + "</color>";

			var y = -Top;
			foreach (var skill in GearAdvisor.SkillingSkills) {
				var chosen = skill;
				var set = BestSet(skill);
				var row = LoadoutWindow.NewRect("Row", _rows);
				LoadoutWindow.TopLeft(row, 20, y, PanelWidth - 40, RowHeight - 4);
				row.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.04f);
				y -= RowHeight;

				var name = CraftCalculatorPopup.Text("Skill", row, "<b>" + GearAdvisor.SkillName(skill) + "</b>", 19, TextAlignmentOptions.Left);
				LoadoutWindow.TopLeft(name.rectTransform, 12, 0, 160, RowHeight - 4);
				name.richText = true;

				var parts = new List<string>();
				foreach (var item in set.Values) parts.Add(GearAdvisor.ItemName(item));
				var gear = CraftCalculatorPopup.Text("Gear", row, set.Count == 0 ? $"<color={Dim}>nothing you own helps</color>" : string.Join(", ", parts), 16, TextAlignmentOptions.Left);
				LoadoutWindow.TopLeft(gear.rectTransform, 176, 0, 400, RowHeight - 4);
				gear.richText = true;
				gear.enableWordWrapping = false;
				gear.overflowMode = TextOverflowModes.Ellipsis;

				string state = "";
				if (set.Count > 0) {
					int best = -1, most = 0;
					for (var i = 0; i < contents.Count; i++) {
						var have = 0;
						var anyBelt = false;
						foreach (var id in contents[i])
							if (ItemDatabase.ItemList.TryGetValue(id, out var held) && held != null && held.EquipmentSlot == EquipmentSlot.Belt) anyBelt = true;
						foreach (var item in set.Values)
							if (contents[i].Contains(item.ItemId) || (anyBelt && item.EquipmentSlot == EquipmentSlot.Belt)) have++;
						if (have > most) { most = have; best = i; }
					}
					if (best >= 0 && most == set.Count) state = $"<color={Good}>\"{names[best]}\" has all {set.Count}</color>";
					else if (best >= 0) state = $"<color={Warn}>closest: \"{names[best]}\", {most} of {set.Count}</color>";
					else state = $"<color={Warn}>no known loadout has any of it</color>";
				}
				if (KnownLoadouts.Assigned.TryGetValue(TaskDatabase.GetTaskTypeFromSkill(skill).ToString(), out var equips) && !string.IsNullOrEmpty(equips))
					state += $"<color={Dim}>{(state.Length > 0 ? "  |  " : "")}auto-equips {equips}</color>";
				var match = CraftCalculatorPopup.Text("Match", row, state, 16, TextAlignmentOptions.Left);
				LoadoutWindow.TopLeft(match.rectTransform, 588, 0, 392, RowHeight - 4);
				match.richText = true;
				match.enableWordWrapping = false;
				match.overflowMode = TextOverflowModes.Ellipsis;

				var details = LoadoutWindow.MakeButton("Details", row, "Details", () => { Hide(); BestInSlotWindow.ShowFor(chosen); });
				LoadoutWindow.TopLeft(details, 990, -3, 100, RowHeight - 10);
				details.GetComponentInChildren<TextMeshProUGUI>().fontSize = 17;
				if (set.Count == 0) continue;
				var guide = LoadoutWindow.MakeButton("Guide", row, "Guide", () => {
					var now = BestSet(chosen);
					if (now.Count == 0) return;
					Hide();
					LoadoutGuide.BeginSkilling(now, GearAdvisor.SkillName(chosen), TaskDatabase.GetTaskTypeFromSkill(chosen));
				});
				LoadoutWindow.TopLeft(guide, 1098, -3, 92, RowHeight - 10);
				guide.GetComponentInChildren<TextMeshProUGUI>().fontSize = 17;
			}
		}
	}
}
