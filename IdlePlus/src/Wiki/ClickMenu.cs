using System;
using System.Collections.Generic;
using Databases;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Wiki {

	/// <summary>
	/// The small menu a middle click opens at the pointer, listing what the mod
	/// can do with the thing clicked: its wiki page, its price history, adding
	/// it to the to-do list. Every entry only opens one of the mod's own
	/// windows or changes the mod's own list.
	/// </summary>
	public static class ClickMenu {

		private const float Width = 230f, RowHeight = 32f, TitleHeight = 30f, Pad = 6f;
		private const int MaxRows = 5;

		private static GameObject _root;
		private static RectTransform _panel;
		private static TextMeshProUGUI _title;
		private static readonly List<RectTransform> Rows = new List<RectTransform>();
		private static readonly List<TextMeshProUGUI> Labels = new List<TextMeshProUGUI>();
		private static readonly List<Action> Actions = new List<Action>();
		private static int _openedOn;

		public static bool IsOpen => _root != null && _root.activeSelf;

		public static void Hide() { if (_root != null) _root.SetActive(false); }

		/// <summary>Opens the menu at the pointer. Does nothing when there are no entries.</summary>
		public static void Show(string title, List<KeyValuePair<string, Action>> entries) {
			try {
				if (entries == null || entries.Count == 0) return;
				if (_root == null) Build();
				var scale = Mathf.Clamp(Screen.height / 1000f, 0.85f, 1.5f);
				_root.GetComponent<CanvasScaler>().scaleFactor = scale;
				_title.text = title ?? "";
				Actions.Clear();
				for (var i = 0; i < Rows.Count; i++) {
					var on = i < entries.Count;
					Rows[i].gameObject.SetActive(on);
					if (!on) continue;
					Labels[i].text = entries[i].Key;
					Actions.Add(entries[i].Value);
				}
				var count = Mathf.Min(entries.Count, Rows.Count);
				var height = Pad * 2 + TitleHeight + count * (RowHeight + 2);
				_panel.sizeDelta = new Vector2(Width, height);
				// At the pointer, opening down and to the right, kept on the screen.
				var x = Input.mousePosition.x / scale + 2;
				var y = Input.mousePosition.y / scale - 2;
				x = Mathf.Clamp(x, 4, Screen.width / scale - Width - 4);
				y = Mathf.Clamp(y, height + 4, Screen.height / scale - 4);
				_panel.anchoredPosition = new Vector2(x, y);
				_openedOn = Time.frameCount;
				_root.SetActive(true);
			} catch (Exception e) { IdleLog.Error("Middle click menu: could not open.", e); }
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (!IsOpen || Time.frameCount == _openedOn) return;
			if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) Hide();
		}

		private static void Pick(int index) {
			Hide();
			if (index < 0 || index >= Actions.Count) return;
			try { Actions[index]?.Invoke(); } catch (Exception e) { IdleLog.Error("Middle click menu: that entry failed.", e); }
		}

		private static void Build() {
			_root = new GameObject("IdlePlusClickMenu");
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30060;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
			_root.AddComponent<GraphicRaycaster>();

			// Anywhere else on the screen: a click there closes the menu.
			var away = LoadoutWindow.NewRect("Away", _root.transform);
			LoadoutWindow.Stretch(away);
			away.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
			var awayButton = away.gameObject.AddComponent<Button>();
			awayButton.transition = Selectable.Transition.None;
			awayButton.onClick.AddListener((UnityAction)Hide);

			_panel = LoadoutWindow.NewRect("Panel", _root.transform);
			_panel.anchorMin = _panel.anchorMax = Vector2.zero;
			_panel.pivot = new Vector2(0, 1);
			_panel.gameObject.AddComponent<Image>().color = new Color(0.09f, 0.11f, 0.15f, 0.98f);
			_panel.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;

			_title = CraftCalculatorPopup.Text("Title", _panel, "", 15, TextAlignmentOptions.Left);
			LoadoutWindow.TopLeft(_title.rectTransform, Pad + 6, -Pad, Width - Pad * 2 - 12, TitleHeight);
			_title.fontStyle = FontStyles.Bold;
			_title.enableWordWrapping = false;
			_title.overflowMode = TextOverflowModes.Ellipsis;
			_title.color = new Color(1f, 0.82f, 0.38f, 1f);
			_title.raycastTarget = false;

			for (var i = 0; i < MaxRows; i++) {
				var index = i;
				var row = LoadoutWindow.MakeButton("Row" + i, _panel, "", () => Pick(index));
				LoadoutWindow.TopLeft(row, Pad, -Pad - TitleHeight - i * (RowHeight + 2), Width - Pad * 2, RowHeight);
				var label = row.GetComponentInChildren<TextMeshProUGUI>(true);
				label.fontSize = 15;
				label.alignment = TextAlignmentOptions.Left;
				label.margin = new Vector4(10, 0, 6, 0);
				label.enableWordWrapping = false;
				Rows.Add(row);
				Labels.Add(label);
			}
			global::IdlePlus.Unity.PopupStyle.Register(_root);
		}
	}
}
