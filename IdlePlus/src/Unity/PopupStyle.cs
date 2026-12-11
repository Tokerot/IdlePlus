using System;
using System.Collections.Generic;
using IdlePlus.Utilities;
using Popups;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Unity {

	/// <summary>
	/// Gives the mod's windows the look of the game's own popups. The rounded
	/// panel and the buttons are copies of the pieces of the game's confirmation
	/// popup, so they follow whatever the game (or a theme) makes them look like.
	/// A window only has to register itself; anything it adds later is dressed
	/// the next frame. If the game's popup can't be found, the windows keep
	/// their plain look.
	/// </summary>
	public static class PopupStyle {

		private const string SkinName = "IdlePlusSkin";
		private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

		private static readonly List<GameObject> Roots = new List<GameObject>();

		private static GameObject _holder, _panel, _button, _decline, _close;
		private static Color _primary, _neutral, _danger;
		private static bool _declineIsRed;
		private static float _nextCapture;
		private static bool _loggedError;

		/// <summary>A window's root; its child called "Panel" is the part that gets dressed.</summary>
		public static void Register(GameObject root) {
			if (root != null && !Roots.Contains(root)) Roots.Add(root);
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				for (var i = Roots.Count - 1; i >= 0; i--) {
					var root = Roots[i];
					if (root == null) { Roots.RemoveAt(i); continue; }
					if (!root.activeSelf) continue;
					var panel = root.transform.Find("Panel");
					if (panel != null) Apply(panel);
				}
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Couldn't give a window the game's look.", e);
			}
		}

		#region The game's pieces

		private static bool Capture() {
			if (_panel != null && _button != null) return true;
			if (Time.unscaledTime < _nextCapture) return false;
			_nextCapture = Time.unscaledTime + 2f;

			ConfirmationPopup source = null;
			foreach (var found in Resources.FindObjectsOfTypeAll<ConfirmationPopup>()) {
				if (found == null || !found.gameObject.scene.IsValid()) continue;
				source = found;
				break;
			}
			if (source == null || source._confirmButton == null) return false;

			if (_holder == null) {
				_holder = new GameObject("IdlePlusPopupStyle");
				_holder.SetActive(false);
				Object.DontDestroyOnLoad(_holder);
			}
			if (_panel != null) Object.Destroy(_panel);
			if (_button != null) Object.Destroy(_button);
			if (_decline != null) Object.Destroy(_decline);
			if (_close != null) Object.Destroy(_close);

			_panel = Template(source.gameObject, false);
			_button = Template(source._confirmButton.gameObject, false);
			_decline = source._declineButton != null ? Template(source._declineButton.gameObject, false) : null;
			_close = source._closeButton != null ? Template(source._closeButton.gameObject, true) : null;

			var confirm = _button.GetComponent<Graphic>();
			if (_panel.GetComponent<Graphic>() == null || confirm == null) {
				Object.Destroy(_panel); _panel = null;
				Object.Destroy(_button); _button = null;
				return false;
			}
			_primary = confirm.color;
			var declineGraphic = _decline != null ? _decline.GetComponent<Graphic>() : null;
			var decline = declineGraphic != null ? declineGraphic.color : new Color(0.70f, 0.22f, 0.22f, 1f);
			_declineIsRed = declineGraphic != null && decline.r > decline.g * 1.3f && decline.r > decline.b * 1.3f;
			if (_declineIsRed || declineGraphic == null) {
				// Cancel is the red one, so plain buttons get a quieter shade of the confirm colour.
				Color.RGBToHSV(_primary, out var h, out var s, out var v);
				_neutral = Color.HSVToRGB(h, s * 0.45f, v * 0.62f);
				_neutral.a = 1f;
				_danger = decline;
			} else {
				_neutral = decline;
				_danger = new Color(0.70f, 0.22f, 0.22f, 1f);
			}
			IdleLog.Info($"Popup look taken from the game: confirm {_primary}, cancel {decline} " +
			             $"({(declineGraphic == null ? "not found" : _declineIsRed ? "red" : "not red")}).");
			{
			}
			return true;
		}

		// A copy with only what draws it left: no behaviour of the game's comes along.
		private static GameObject Template(GameObject source, bool keepChildren) {
			var copy = Object.Instantiate(source, _holder.transform);
			copy.name = SkinName;
			if (!keepChildren)
				for (var i = copy.transform.childCount - 1; i >= 0; i--)
					Object.DestroyImmediate(copy.transform.GetChild(i).gameObject);
			foreach (var part in copy.GetComponentsInChildren<Transform>(true)) {
				var components = part.GetComponents<Component>();
				for (var i = components.Length - 1; i >= 0; i--) {
					var component = components[i];
					if (component == null) continue;
					var type = component.GetIl2CppType().Name;
					if (type == "RectTransform" || type == "CanvasRenderer" || type == "ProceduralImage" ||
					    type == "Image" || type.EndsWith("Modifier")) continue;
					Object.DestroyImmediate(component);
				}
			}
			foreach (var graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
			copy.SetActive(true);
			return copy;
		}

		private static Graphic AddSkin(Transform target, GameObject template) {
			var skin = Object.Instantiate(template, target);
			skin.name = SkinName;
			var rect = skin.GetComponent<RectTransform>();
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.offsetMin = rect.offsetMax = Vector2.zero;
			rect.localScale = Vector3.one;
			rect.localRotation = Quaternion.identity;
			skin.transform.SetAsFirstSibling();
			skin.AddComponent<LayoutElement>().ignoreLayout = true;
			skin.SetActive(true);
			return skin.GetComponent<Graphic>();
		}

		#endregion

		/// <summary>Gives one box the game's rounded panel, for things that aren't a whole window.</summary>
		public static void Dress(Transform box) {
			try {
				if (box == null || box.Find(SkinName) != null || !Capture()) return;
				AddSkin(box, _panel);
				var flat = box.GetComponent<Image>();
				if (flat != null) flat.color = Clear;
			} catch { /* keeps its plain look */ }
		}

		private static void Apply(Transform panel) {
			if (!Capture()) return;

			if (panel.Find(SkinName) == null) {
				AddSkin(panel, _panel);
				// The flat picture stays as the click-catcher, it just no longer shows.
				var flat = panel.GetComponent<Image>();
				if (flat != null) flat.color = Clear;
				// The game's popups have no title bar, the title sits on the panel.
				var header = panel.Find("Header");
				var bar = header != null ? header.GetComponent<Image>() : null;
				if (bar != null) bar.color = Clear;
			}
			Buttons(panel);
		}

		/// <summary>Gives the plain buttons under something the look of the game's own buttons.</summary>
		public static void DressButtons(Transform under) {
			try { if (under != null && Capture()) Buttons(under); } catch { /* they keep their plain look */ }
		}

		private static void Buttons(Transform panel) {
			foreach (var button in panel.GetComponentsInChildren<Button>(true)) {
				if (button == null) continue;
				var at = button.transform;
				var flat = at.GetComponent<Image>();
				if (flat == null || flat.sprite != null) continue;   // an icon, not a plain box
				var colour = flat.color;
				if (colour.a < 0.05f) continue;                      // dressed already, nothing changed

				var skinAt = at.Find(SkinName);
				var skin = skinAt != null ? skinAt.GetComponent<Graphic>() : null;
				var label = at.GetComponentInChildren<TextMeshProUGUI>(true);
				var isClose = _close != null && label != null && label.text == "X";

				// What the window's own colour said about the button: go ahead, careful, or plain.
				var danger = colour.r > colour.g + 0.12f && colour.r > colour.b + 0.12f;
				var primary = !danger && colour.g > colour.r + 0.08f && colour.g > colour.b;

				if (skin == null) {
					var template = isClose ? _close : danger && _declineIsRed && _decline != null ? _decline : _button;
					skin = AddSkin(at, template);
					if (isClose) label.enabled = false;
				}
				if (skin != null && !isClose) skin.color = danger ? _danger : primary ? _primary : _neutral;
				flat.color = Clear;
				if (skin != null) button.targetGraphic = skin;
			}
		}
	}
}
