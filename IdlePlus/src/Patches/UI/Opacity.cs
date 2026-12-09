using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using IdlePlus.Utilities;
using Navigation;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UI.ProceduralImage;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// How solid the game's boxes are drawn, so more of a wallpaper shows
	/// through. Two values, each 0 to 100 percent: one for the task cards and
	/// one for the other panels on a page (inventory, markets, clan, profile,
	/// the header of a skill page...). 100 leaves the game exactly as it is.
	/// </summary>
	public static class Opacity {

		private static int _cards = -1, _panels = 100, _notices = 100;
		private static float _saveAt = -1f;

		private static string SaveFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "opacity.txt");

		/// <summary>Raised when either value changes.</summary>
		public static event Action Changed;

		public static int Cards { get { Load(); return _cards; } }
		public static int Panels { get { Load(); return _panels; } }
		public static int Notices { get { Load(); return _notices; } }
		public static float CardFactor => Cards / 100f;
		public static float PanelFactor => Panels / 100f;

		private static void Load() {
			if (_cards >= 0) return;
			_cards = 100;
			try {
				var text = SharedFiles.ReadAllText(SaveFile);
				if (text == null) return;
				foreach (var line in text.Split('\n')) {
					var split = line.IndexOf('=');
					if (split <= 0) continue;
					if (!int.TryParse(line.Substring(split + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) continue;
					value = Mathf.Clamp(value, 0, 100);
					if (line.Substring(0, split).Trim() == "cards") _cards = value;
					else if (line.Substring(0, split).Trim() == "panels") _panels = value;
					else if (line.Substring(0, split).Trim() == "notices") _notices = value;
				}
			} catch (Exception e) {
				IdleLog.Warn("Couldn't load the transparency settings: " + e.Message);
			}
		}

		public static void Set(int cards, int panels, int notices) {
			Load();
			notices = Mathf.Clamp(notices, 0, 100);
			if (notices != _notices) { _notices = notices; _saveAt = Time.unscaledTime + 0.6f; }
			cards = Mathf.Clamp(cards, 0, 100);
			panels = Mathf.Clamp(panels, 0, 100);
			if (cards == _cards && panels == _panels) return;
			_cards = cards;
			_panels = panels;
			// A slider being dragged changes many times a second: save once it rests.
			_saveAt = Time.unscaledTime + 0.6f;
			try { Changed?.Invoke(); }
			catch (Exception e) { IdleLog.Error("Applying the transparency failed.", e); }
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (_saveAt >= 0 && Time.unscaledTime >= _saveAt) {
				_saveAt = -1f;
				try { SharedFiles.WriteAllText(SaveFile, "cards=" + _cards + "\npanels=" + _panels + "\nnotices=" + _notices); }
				catch (Exception e) { IdleLog.Warn("Couldn't save the transparency settings: " + e.Message); }
			}
			PanelOpacity.Tick();
			SmallTouches.Notices();
		}
	}

	/// <summary>
	/// Applies the "other panels" value: the rounded boxes that sit behind a
	/// page's content. Buttons, item slots, task cards, progress bars and
	/// anything else you click or read a value from are left alone.
	/// </summary>
	public static class PanelOpacity {

		private class Panel {
			public Image Image;
			public float Original;
		}

		// Boxes we decided about, by id. A null entry means "not a background panel".
		private static readonly Dictionary<int, Panel> Known = new Dictionary<int, Panel>();
		private static float _nextScan, _burstUntil;
		private static bool _subscribed, _touched, _loggedError;
		private static Transform _pages;

		private static readonly string[] SkipNames = {
			"fill", "progress", "handle", "slider", "bar", "indicator", "notification", "badge", "amount", "border",
			"outline", "divider", "line", "icon", "highlight", "selected", "glow", "splat", "checkmark", "toggle"
		};

		public static void Tick() {
			if (!_subscribed) {
				_subscribed = true;
				Opacity.Changed += () => _nextScan = 0;
			}
			// A click usually opens a page or a tab: look again straight away and a few
			// more times while the new page settles, so it never shows solid first.
			if (Input.GetMouseButtonUp(0) || Input.GetMouseButtonDown(0)) {
				_burstUntil = Time.unscaledTime + 0.6f;
				_nextScan = 0;
			}
			if (Time.unscaledTime < _nextScan) return;
			_nextScan = Time.unscaledTime + (Time.unscaledTime < _burstUntil ? 0.03f : 0.75f);
			try { Scan(); }
			catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Panel transparency failed.", e);
			}
		}

		private static void Scan() {
			var factor = Opacity.PanelFactor;
			// Never used and nothing to change: don't look at anything.
			if (factor >= 0.999f && !_touched) return;

			if (_pages == null) {
				Known.Clear();
				var nav = NavigationManager.Instance;
				if (nav == null || nav.transform.parent == null) return;
				_pages = nav.transform.parent.Find("PageCanvas");
				if (_pages == null) return;
			}
			_touched = true;

			// Only what is on screen now; other pages are done when they are opened.
			foreach (var image in _pages.GetComponentsInChildren<Image>(false)) {
				if (image == null) continue;
				var id = image.GetInstanceID();
				if (!Known.TryGetValue(id, out var panel)) {
					// Not laid out yet (a page that was just opened): its size isn't known, ask again next time.
					var rect = image.rectTransform.rect;
					if (rect.width < 1f || rect.height < 1f) continue;
					panel = IsBackground(image) ? new Panel { Image = image, Original = image.color.a } : null;
					Known[id] = panel;
				}
				if (panel == null) continue;

				var wanted = panel.Original * factor;
				var color = image.color;
				if (Mathf.Abs(color.a - wanted) < 0.002f) continue;
				color.a = wanted;
				image.color = color;
			}
			if (Known.Count > 20000) Known.Clear();
		}

		private static bool IsBackground(Image image) {
			// The game draws its boxes two ways: as a rounded "procedural" box, or as a plain
			// image that is empty or a stretchable frame. A plain image showing a picture
			// (an icon, a portrait) is not a box.
			if (image.TryCast<ProceduralImage>() == null) {
				var sprite = image.sprite;
				if (sprite != null && image.type == Image.Type.Simple && sprite.border.sqrMagnitude < 0.01f) return false;
			}

			// Fully see-through already, or tiny: not a box worth fading.
			if (image.color.a < 0.05f) return false;
			var rect = image.rectTransform.rect;
			if (rect.width < 140f || rect.height < 70f) return false;

			var name = image.gameObject.name.ToLowerInvariant();
			foreach (var skip in SkipNames) if (name.Contains(skip)) return false;

			// A mask draws its children through its own picture: fading it would hide them.
			if (image.GetComponent<Mask>() != null) return false;

			// Nothing you click, and nothing inside something you click or inside a task card.
			for (var current = image.transform; current != null && current != _pages; current = current.parent) {
				if (current.GetComponent<Selectable>() != null) return false;
				if (current.GetComponent<global::Tasks.UITask>() != null) return false;
			}
			return true;
		}
	}
}
