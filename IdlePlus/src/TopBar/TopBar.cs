using System;
using System.Collections.Generic;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Player;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.TopBar {

	/// <summary>
	/// A thin bar across the top of the game's window that holds the mod's own
	/// things: the account tabs, the to-do list and shortcuts to its windows.
	/// The game's screen is moved down by the bar's height so nothing of it is
	/// covered. Every button only opens a window or changes a setting of the mod.
	/// </summary>
	public static class TopBar {

		private const float Height = 30f;

		private static GameObject _root;
		private static Canvas _canvas;
		private static CanvasScaler _scaler;
		private static TextMeshProUGUI _todo;
		private static Image _shade;
		private static Graphic _gameHeader;
		private static float _next;
		private static bool _told;

		/// <summary>Whether the bar is showing, and how tall it is in screen pixels.</summary>
		public static bool Active { get; private set; }
		public static float Pixels { get; private set; }

		public static void Tick() {
			try {
				var data = PlayerData.Instance;
				var show = ModSettings.Features.TopBar.Value && data != null && !string.IsNullOrEmpty(data.Username);
				if (!show) {
					if (Active) { Active = false; Pixels = 0; if (_root != null) _root.SetActive(false); Restore(); }
					return;
				}
				if (_root == null) Build();
				if (!_root.activeSelf) _root.SetActive(true);
				Active = true;
				if (Time.unscaledTime < _next) return;
				_next = Time.unscaledTime + 0.4f;

				var scale = Mathf.Clamp(Screen.height / 1000f, 0.85f, 1.5f);
				if (Mathf.Abs(_scaler.scaleFactor - scale) > 0.001f) _scaler.scaleFactor = scale;
				Pixels = Height * scale;
				Shift(Pixels);

				// The same shade the game puts behind its own row of buttons.
				if (_gameHeader == null) {
					var header = GameObject.Find("GameCanvas/UISafeArea/HeaderPanel");
					if (header != null) _gameHeader = header.GetComponent<Graphic>();
				}
				if (_gameHeader != null && _shade != null && _shade.color != _gameHeader.color) _shade.color = _gameHeader.color;

				// The bar's buttons, and the account tabs resting on it, take the game's own button look.
				global::IdlePlus.Unity.PopupStyle.DressButtons(_root.transform);
				var tabs = GameObject.Find("IdlePlusTabs");
				var strip = tabs != null ? tabs.transform.Find("Strip") : null;
				if (strip != null) {
					var behind = strip.GetComponent<Image>();
					if (behind != null && behind.color.a > 0.01f) behind.color = new Color(0f, 0f, 0f, 0f);
					global::IdlePlus.Unity.PopupStyle.DressButtons(strip);
				}

				_todo.text = global::IdlePlus.Todo.TodoList.Enabled ? global::IdlePlus.Todo.TodoList.Summary : "";
				_todo.transform.parent.gameObject.SetActive(global::IdlePlus.Todo.TodoList.Enabled);
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Top bar failed.", e);
			}
		}

		#region Moving the game's screen down

		private class Moved {
			public RectTransform Rect;
			public bool Top;
			public float Delta, Expect;
		}

		private static readonly Dictionary<IntPtr, Moved> MovedOnes = new Dictionary<IntPtr, Moved>();
		private static readonly List<IntPtr> Gone = new List<IntPtr>();

		private static float Read(Moved moved) => moved.Top ? moved.Rect.anchoredPosition.y : moved.Rect.offsetMax.y;

		private static void Write(Moved moved, float value) {
			if (moved.Top) { var at = moved.Rect.anchoredPosition; moved.Rect.anchoredPosition = new Vector2(at.x, value); }
			else { var max = moved.Rect.offsetMax; moved.Rect.offsetMax = new Vector2(max.x, value); }
			moved.Expect = value;
		}

		// Everything of the game's that reaches the top edge of the window is brought down by the
		// bar's height: what fills the screen is made shorter, what hangs from the top is lowered.
		private static void Shift(float pixels) {
			foreach (var canvas in Resources.FindObjectsOfTypeAll<Canvas>()) {
				if (canvas == null || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
				var on = canvas.gameObject;
				// The game's backdrop stays where it is, so it shows behind the bar.
				if (!on.scene.IsValid() || !on.activeInHierarchy || on.name.StartsWith("IdlePlus") || on.name == "BackgroundCanvas") continue;
				var scale = canvas.scaleFactor;
				if (scale < 0.01f) continue;
				var want = pixels / scale;
				var root = canvas.transform;
				for (var i = 0; i < root.childCount; i++) {
					var rect = root.GetChild(i).TryCast<RectTransform>();
					if (rect == null || rect.anchorMax.y < 0.999f) continue;
					if (!MovedOnes.TryGetValue(rect.Pointer, out var moved)) {
						moved = new Moved { Rect = rect };
						MovedOnes[rect.Pointer] = moved;
					}
					moved.Top = rect.anchorMin.y >= 0.999f;
					var now = Read(moved);
					// The game put it back where it wants it: start again from there.
					if (moved.Delta != 0 && Mathf.Abs(now - moved.Expect) > 0.01f) moved.Delta = 0;
					if (Mathf.Abs(moved.Delta - want) < 0.01f) continue;
					Write(moved, now + moved.Delta - want);
					moved.Delta = want;
				}
			}
			Gone.Clear();
			foreach (var pair in MovedOnes) if (pair.Value.Rect == null) Gone.Add(pair.Key);
			foreach (var key in Gone) MovedOnes.Remove(key);
		}

		private static void Restore() {
			foreach (var moved in MovedOnes.Values) {
				try {
					if (moved.Rect == null || moved.Delta == 0) continue;
					var now = Read(moved);
					if (Mathf.Abs(now - moved.Expect) <= 0.01f) Write(moved, now + moved.Delta);
				} catch { /* it went away */ }
			}
			MovedOnes.Clear();
		}

		#endregion

		private static TextMeshProUGUI Button(Transform parent, string label, float width, Action press) {
			var on = new GameObject(label);
			var rect = on.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			var image = on.AddComponent<Image>();
			image.color = new Color(0.20f, 0.50f, 0.30f, 1f);   // read as "the game's main button colour" when dressed
			var button = on.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { press(); } catch (Exception e) { IdleLog.Error($"Top bar: '{label}' failed.", e); }
			}));
			var size = on.AddComponent<LayoutElement>();
			size.preferredWidth = width;
			size.preferredHeight = Height - 6;
			var text = CraftCalculatorPopup.Text("Label", rect, label, 14, TextAlignmentOptions.Center);
			text.rectTransform.anchorMin = Vector2.zero; text.rectTransform.anchorMax = Vector2.one;
			text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
			text.enableWordWrapping = false;
			text.richText = true;
			text.raycastTarget = false;
			return text;
		}

		private static void Build() {
			_root = new GameObject("IdlePlusTopBar");
			Object.DontDestroyOnLoad(_root);
			_canvas = _root.AddComponent<Canvas>();
			_canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			_canvas.sortingOrder = 29980;
			_scaler = _root.AddComponent<CanvasScaler>();
			_scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
			_scaler.scaleFactor = Mathf.Clamp(Screen.height / 1000f, 0.85f, 1.5f);
			_root.AddComponent<GraphicRaycaster>();

			var bar = new GameObject("Bar").AddComponent<RectTransform>();
			bar.SetParent(_root.transform, false);
			bar.anchorMin = new Vector2(0, 1); bar.anchorMax = new Vector2(1, 1); bar.pivot = new Vector2(0.5f, 1);
			bar.anchoredPosition = Vector2.zero;
			bar.sizeDelta = new Vector2(0, Height);
			// Shaded like the game's own row of buttons underneath; the colour is copied from it.
			_shade = bar.gameObject.AddComponent<Image>();
			_shade.color = new Color(0f, 0f, 0f, 0f);
			_shade.raycastTarget = false;

			var buttons = new GameObject("Buttons").AddComponent<RectTransform>();
			buttons.SetParent(bar, false);
			buttons.anchorMin = buttons.anchorMax = buttons.pivot = new Vector2(1, 0.5f);
			buttons.anchoredPosition = new Vector2(-6, 0);
			var row = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
			row.spacing = 4;
			row.childAlignment = TextAnchor.MiddleRight;
			row.childControlWidth = row.childControlHeight = true;
			row.childForceExpandWidth = row.childForceExpandHeight = false;
			var fitter = buttons.gameObject.AddComponent<ContentSizeFitter>();
			fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			Button(buttons, "Wiki", 54, () => global::IdlePlus.Wiki.WikiWindow.Open("Main Page"));
			Button(buttons, "Profit", 60, global::IdlePlus.Profit.ProfitFinder.Show);
			Button(buttons, "Market", 64, global::IdlePlus.Market.MarketOpportunities.Show);
			Button(buttons, "Planner", 68, global::IdlePlus.Planner.PlannerWindow.Show);
			Button(buttons, "Gear", 52, global::IdlePlus.BestInSlot.BestInSlotWindow.Show);
			Button(buttons, "Loadouts", 78, global::IdlePlus.BestInSlot.LoadoutWindow.Show);
			Button(buttons, "Clan XP", 70, global::IdlePlus.Clan.ClanExperience.Show);
			Button(buttons, "Watchlist", 78, global::IdlePlus.Market.Watchlist.Show);
			Button(buttons, "Colours", 70, global::IdlePlus.Theme.ThemePicker.Show);
			_todo = Button(buttons, "To-do", 150, global::IdlePlus.Todo.TodoList.ToggleOpen);
		}
	}
}
