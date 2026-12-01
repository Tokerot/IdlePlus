using System;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Theme {

	/// <summary>
	/// The colour wheel for the custom theme. The angle picks the colour that
	/// replaces the game's teal, the distance from the centre how strong it is
	/// (the centre is grey).
	/// </summary>
	public static class ThemePicker {

		private const int WheelSize = 256;
		private const float WheelDisplay = 320f;

		// The game's own main colours, used for the preview.
		private static readonly Color SampleButton = new Color(0.18f, 0.80f, 0.65f, 1f);
		private static readonly Color SamplePanel = new Color(0.12f, 0.54f, 0.46f, 1f);
		private static readonly Color SampleBackground = new Color(0.055f, 0.165f, 0.21f, 1f);

		private static GameObject _root;
		private static RectTransform _wheel;
		private static RectTransform _marker;
		private static Image _previewButton, _previewPanel, _previewBackground;
		private static TextMeshProUGUI _info;
		private static IdleTasks.IdleTask _tick;

		private static float _hue;
		private static float _saturation;

		public static bool IsOpen => _root != null && _root.activeSelf;

		public static void Show() {
			try {
				if (_root == null) Build();
				_hue = ThemeManager.CustomHue;
				_saturation = ThemeManager.CustomSaturation;
				_root.SetActive(true);
				_root.transform.SetAsLastSibling();
				Refresh();
				if (_tick == null) _tick = IdleTasks.Repeat(0f, 0f, task => Tick());
			} catch (Exception e) {
				IdleLog.Error("Couldn't open the colour wheel.", e);
			}
		}

		public static void Hide() {
			if (_root != null) _root.SetActive(false);
			_tick?.Cancel();
			_tick = null;
		}

		/// <summary>Adds the button that opens the wheel to the Idle Plus settings tab.</summary>
		public static void AddOpenButton(Transform parent) {
			var button = MakeButton("IdlePlusThemeWheelButton", parent, "Custom theme colour...",
				new Color(0.25f, 0.28f, 0.35f, 1f), Show);
			button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
			button.anchoredPosition = new Vector2(20, -18);
			button.sizeDelta = new Vector2(280, 42);
		}

		private static void Tick() {
			try {
				if (!IsOpen) return;
				if (Input.GetKeyDown(KeyCode.Escape)) { Hide(); return; }
				if (!Input.GetMouseButton(0)) return;

				var mouse = Input.mousePosition;
				if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_wheel, new Vector2(mouse.x, mouse.y), null, out var local))
					return;

				// The wheel's pivot is its centre, so this is the offset from the middle.
				var radius = WheelDisplay / 2f;
				var distance = local.magnitude;
				if (distance > radius + 12f) return;

				_hue = Mathf.Repeat(Mathf.Atan2(local.y, local.x) / (2f * Mathf.PI), 1f);
				_saturation = Mathf.Clamp01(distance / radius);
				Refresh();
			} catch (Exception e) {
				IdleLog.Error("Colour wheel failed.", e);
				Hide();
			}
		}

		private static void Refresh() {
			var shift = Mathf.Repeat(_hue - ThemeManager.BaseHue, 1f);
			_previewButton.color = ThemeManager.Transform(SampleButton, shift, _saturation);
			_previewPanel.color = ThemeManager.Transform(SamplePanel, shift, _saturation);
			_previewBackground.color = ThemeManager.Transform(SampleBackground, shift, _saturation);

			var radius = WheelDisplay / 2f * _saturation;
			var angle = _hue * 2f * Mathf.PI;
			_marker.anchoredPosition = new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
			_info.text = $"Hue {Mathf.RoundToInt(_hue * 360f)}°, strength {Mathf.RoundToInt(_saturation * 100f)}%";
		}

		private static void Apply() {
			ThemeManager.SetCustom(_hue, _saturation);
			// Make "Custom" the selected theme so the colour is actually used and remembered.
			var setting = ModSettings.UI.ColorTheme;
			if (setting.Value != ThemeManager.CustomIndex) {
				setting.Set(ThemeManager.CustomIndex);
				ModSettings.Save();
			} else {
				ThemeManager.UsePreset(ThemeManager.CustomIndex);
			}
			Hide();
		}

		private static void UseDefault() {
			var setting = ModSettings.UI.ColorTheme;
			setting.Set(0);
			ModSettings.Save();
			Hide();
		}

		#region UI

		private static void Build() {
			_root = new GameObject("IdlePlusThemePicker");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			// Neutral greys throughout, so the picker itself never gets recoloured.
			var dim = Rect("Dim", _root.transform);
			Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.55f);

			var panel = Rect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(760, 520);
			panel.gameObject.AddComponent<Image>().color = new Color(0.11f, 0.11f, 0.12f, 0.98f);

			var title = CraftCalculatorPopup.Text("Title", panel, "Custom theme colour", 28, TextAlignmentOptions.Left);
			TopLeft(title.rectTransform, 24, -16, 500, 40);
			title.fontStyle = FontStyles.Bold;

			var hint = CraftCalculatorPopup.Text("Hint", panel,
				"Click or drag on the wheel. Around the wheel picks the colour, towards the middle makes it greyer.",
				17, TextAlignmentOptions.TopLeft);
			TopLeft(hint.rectTransform, 24, -58, 712, 50);
			hint.enableWordWrapping = true;
			hint.color = new Color(0.7f, 0.7f, 0.7f, 1f);

			// The wheel.
			_wheel = Rect("Wheel", panel);
			_wheel.anchorMin = _wheel.anchorMax = new Vector2(0, 1);
			_wheel.pivot = new Vector2(0.5f, 0.5f);
			_wheel.anchoredPosition = new Vector2(24 + WheelDisplay / 2f, -118 - WheelDisplay / 2f);
			_wheel.sizeDelta = new Vector2(WheelDisplay, WheelDisplay);
			var wheelImage = _wheel.gameObject.AddComponent<Image>();
			wheelImage.sprite = CreateWheelSprite();
			wheelImage.color = Color.white;

			_marker = Rect("Marker", _wheel);
			_marker.anchorMin = _marker.anchorMax = _marker.pivot = new Vector2(0.5f, 0.5f);
			_marker.sizeDelta = new Vector2(16, 16);
			var markerImage = _marker.gameObject.AddComponent<Image>();
			markerImage.color = Color.white;
			markerImage.raycastTarget = false;
			var markerInner = Rect("Inner", _marker);
			Stretch(markerInner, 3, 3, 3, 3);
			var innerImage = markerInner.gameObject.AddComponent<Image>();
			innerImage.color = Color.black;
			innerImage.raycastTarget = false;

			// Preview.
			var previewLabel = CraftCalculatorPopup.Text("PreviewLabel", panel, "Preview", 20, TextAlignmentOptions.Left);
			TopLeft(previewLabel.rectTransform, 390, -118, 340, 30);

			_previewBackground = Swatch(panel, 390, -152, 346, 180);
			_previewPanel = Swatch(_previewBackground.rectTransform, 16, -16, 314, 96);
			_previewButton = Swatch(_previewBackground.rectTransform, 16, -124, 150, 40);
			var sampleText = CraftCalculatorPopup.Text("Sample", _previewPanel.rectTransform, "Panel", 20, TextAlignmentOptions.Center);
			Stretch(sampleText.rectTransform);
			var buttonText = CraftCalculatorPopup.Text("Sample", _previewButton.rectTransform, "Button", 18, TextAlignmentOptions.Center);
			Stretch(buttonText.rectTransform);

			_info = CraftCalculatorPopup.Text("Info", panel, "", 18, TextAlignmentOptions.Left);
			TopLeft(_info.rectTransform, 390, -340, 346, 30);
			_info.color = new Color(0.7f, 0.7f, 0.7f, 1f);

			var apply = MakeButton("Apply", panel, "Use this colour", new Color(0.30f, 0.30f, 0.33f, 1f), Apply);
			TopLeft(apply, 390, -384, 346, 46);
			var reset = MakeButton("Default", panel, "Game default", new Color(0.22f, 0.22f, 0.24f, 1f), UseDefault);
			TopLeft(reset, 390, -438, 168, 44);
			var close = MakeButton("Close", panel, "Cancel", new Color(0.22f, 0.22f, 0.24f, 1f), Hide);
			TopLeft(close, 568, -438, 168, 44);
		}

		private static Sprite CreateWheelSprite() {
			var texture = new Texture2D(WheelSize, WheelSize, TextureFormat.RGBA32, false);
			var half = WheelSize / 2f;
			for (var y = 0; y < WheelSize; y++) {
				for (var x = 0; x < WheelSize; x++) {
					var dx = x + 0.5f - half;
					var dy = y + 0.5f - half;
					var distance = Mathf.Sqrt(dx * dx + dy * dy) / half;
					if (distance > 1f) {
						texture.SetPixel(x, y, new Color(0, 0, 0, 0));
						continue;
					}
					var hue = Mathf.Repeat(Mathf.Atan2(dy, dx) / (2f * Mathf.PI), 1f);
					// Soften the rim so the circle doesn't look jagged.
					var color = Color.HSVToRGB(hue, distance, 0.9f);
					color.a = Mathf.Clamp01((1f - distance) * half);
					texture.SetPixel(x, y, color);
				}
			}
			texture.Apply();
			texture.wrapMode = TextureWrapMode.Clamp;
			texture.hideFlags = HideFlags.HideAndDontSave;
			var sprite = Sprite.Create(texture, new Rect(0, 0, WheelSize, WheelSize), new Vector2(0.5f, 0.5f), 100f);
			sprite.hideFlags = HideFlags.HideAndDontSave;
			return sprite;
		}

		private static Image Swatch(Transform parent, float x, float y, float width, float height) {
			var rect = Rect("Swatch", parent);
			TopLeft(rect, x, y, width, height);
			var image = rect.gameObject.AddComponent<Image>();
			image.raycastTarget = false;
			return image;
		}

		private static RectTransform Rect(string name, Transform parent) {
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

		private static RectTransform MakeButton(string name, Transform parent, string label, Color color, Action onClick) {
			var rect = Rect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Theme picker button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 19, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
