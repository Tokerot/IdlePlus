using System;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Puts the mod's look-and-feel controls where people expect them: in the
	/// Graphics part of the game's own settings (General tab). Two sliders for
	/// how solid task cards and other panels are, and a button for the colour
	/// theme. They are copies of the game's own brightness slider and button,
	/// so they look and behave like the rest of the panel.
	/// </summary>
	public static class GraphicsSettingsControls {

		private const string SettingsPopupPath = "PopupManager/Canvas/HardPopups/SettingsPopup2";
		private const string ContentPath = "Panels/GeneralSection/Graphics/Scroll/Content";
		private const string Prefix = "IdlePlus";

		private static float _nextTick;
		private static bool _loggedError;
		private static Slider _cards, _panels, _notices;
		private static TextMeshProUGUI _cardsLabel, _panelsLabel, _noticesLabel;

		/// <summary>Called every frame, does its work a few times a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextTick) return;
			_nextTick = Time.unscaledTime + 0.1f;
			try { Update(); }
			catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Couldn't add the Idle Plus controls to the graphics settings.", e);
			}
		}

		private static void Update() {
			if (_cards == null || _panels == null) {
				// Only look while the settings window is open.
				var popup = GameObject.Find(SettingsPopupPath);
				if (popup == null) return;
				var content = popup.transform.Find(ContentPath);
				if (content == null) return;
				Build(content);
				if (_cards == null || _panels == null) return;
			}

			// The sliders are read here rather than through their change event.
			if (!_cards.gameObject.activeInHierarchy) return;
			var cards = Mathf.RoundToInt(_cards.value);
			var panels = Mathf.RoundToInt(_panels.value);
			var notices = _notices != null ? Mathf.RoundToInt(_notices.value) : Opacity.Notices;
			if (cards != Opacity.Cards || panels != Opacity.Panels || notices != Opacity.Notices) Opacity.Set(cards, panels, notices);
			SetLabel(_noticesLabel, "Item, experience and level-up notices", notices);
			SetLabel(_cardsLabel, "Task card background", cards);
			SetLabel(_panelsLabel, "Panel background", panels);
		}

		private static void SetLabel(TextMeshProUGUI label, string what, int percent) {
			if (label == null) return;
			var text = what + ": " + percent + "%  <size=75%><color=#a0a0a0>(Idle Plus)</color></size>";
			if (label.text != text) label.text = text;
		}

		private static void Build(Transform content) {
			var labelSource = content.Find("BrightnessText");
			var sliderSource = content.Find("BrightnessSlider");
			var buttonSource = content.Find("ResetResolutionButton");
			if (labelSource == null || sliderSource == null) return;

			// Leftovers from an earlier build of these controls.
			for (var i = content.childCount - 1; i >= 0; i--)
				if (content.GetChild(i).name.StartsWith(Prefix)) UnityEngine.Object.DestroyImmediate(content.GetChild(i).gameObject);

			// Straight after the brightness slider.
			var index = sliderSource.GetSiblingIndex() + 1;
			_cardsLabel = Label(labelSource, content, Prefix + "CardsText", ref index);
			_cards = MakeSlider(sliderSource, content, Prefix + "CardsSlider", Opacity.Cards, ref index);
			_panelsLabel = Label(labelSource, content, Prefix + "PanelsText", ref index);
			_panels = MakeSlider(sliderSource, content, Prefix + "PanelsSlider", Opacity.Panels, ref index);
			_noticesLabel = Label(labelSource, content, Prefix + "NoticesText", ref index);
			_notices = MakeSlider(sliderSource, content, Prefix + "NoticesSlider", Opacity.Notices, ref index);

			if (buttonSource != null) {
				var button = UnityEngine.Object.Instantiate(buttonSource.gameObject, content, false);
				button.name = Prefix + "ThemeButton";
				button.transform.SetSiblingIndex(index++);
				foreach (var localization in button.GetComponentsInChildren<global::LocalizationText>(true))
					UnityEngine.Object.DestroyImmediate(localization);
				var text = button.GetComponentInChildren<TextMeshProUGUI>(true);
				if (text != null) text.text = "Colour theme... (Idle Plus)";
				var click = button.GetComponent<Button>();
				if (click != null) {
					// Drop the copied button's own action (it reset the resolution).
					click.onClick = new Button.ButtonClickedEvent();
					click.onClick.AddListener((UnityAction)(() => {
						try { global::IdlePlus.Theme.ThemePicker.Show(); }
						catch (Exception e) { IdleLog.Error("Couldn't open the colour theme window.", e); }
					}));
				}
			}
			IdleLog.Info("Idle Plus sliders and theme button added to the graphics settings.");
		}

		private static TextMeshProUGUI Label(Transform source, Transform content, string name, ref int index) {
			var obj = UnityEngine.Object.Instantiate(source.gameObject, content, false);
			obj.name = name;
			obj.transform.SetSiblingIndex(index++);
			foreach (var localization in obj.GetComponentsInChildren<global::LocalizationText>(true))
				UnityEngine.Object.DestroyImmediate(localization);
			var text = obj.GetComponent<TextMeshProUGUI>();
			if (text != null) text.richText = true;
			return text;
		}

		private static Slider MakeSlider(Transform source, Transform content, string name, int value, ref int index) {
			var obj = UnityEngine.Object.Instantiate(source.gameObject, content, false);
			obj.name = name;
			obj.transform.SetSiblingIndex(index++);
			var slider = obj.GetComponent<Slider>();
			// Drop the copied slider's own action (it changed the brightness).
			slider.onValueChanged = new Slider.SliderEvent();
			slider.minValue = 0;
			slider.maxValue = 100;
			slider.wholeNumbers = true;
			slider.value = value;
			return slider;
		}
	}
}
