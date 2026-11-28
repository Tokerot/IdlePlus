using System;
using IdlePlus.Attributes;
using IdlePlus.TexturePack;
using IdlePlus.Utilities;
using Navigation;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Lets a texture pack give every screen (each skill, the inventory, the
	/// market and so on) its own wallpaper. The game has a single background
	/// image for all of them; while the normal game background is showing we
	/// swap its picture for the one that belongs to the open screen.
	///
	/// Files go in the pack's <c>backgrounds</c> folder, named after the screen
	/// (<c>woodcutting.png</c>, <c>brewing.jpg</c>, ...), with <c>default</c>
	/// used for screens that have no picture of their own.
	///
	/// A screen with tabs (the combat areas, the smithing materials, the three
	/// raids...) can have a picture per tab: <c>screen_tab</c>, where tab is the
	/// tab's English name (<c>combat_haunted_graveyard.jpg</c>,
	/// <c>smithing_bronze.jpg</c>) or its number (<c>cooking_tab2.jpg</c>). A tab
	/// without a picture uses the screen's.
	/// </summary>
	public static class PageBackgrounds {

		private const string DefaultName = "default";

		private static bool _started;
		private static bool _loggedError;
		private static Sprite _gameSprite;
		private static float _gameAspect;
		private static IntPtr _applied = IntPtr.Zero;

		// The tab managers that sit on a screen (not the ones inside popups).
		private static readonly System.Collections.Generic.List<global::Buttons.GenericPanelManager> TabManagers =
			new System.Collections.Generic.List<global::Buttons.GenericPanelManager>();
		private static float _nextManagerSearch;
		private static readonly System.Collections.Generic.HashSet<string> LoggedTabs =
			new System.Collections.Generic.HashSet<string>();
		private static readonly System.Collections.Generic.List<string> Names = new System.Collections.Generic.List<string>();

		[InitializeOnce(OnSceneLoad = "*")]
		private static void InitializeOnce() {
			if (_started) return;
			_started = true;
			// Cheap check a few times a second; it only does work when the screen changed.
			IdleTasks.Repeat(1f, 0.1f, task => Tick());
		}

		private static void Tick() {
			try {
				var manager = GameBackgroundManager.Instance;
				if (manager == null || manager._image == null) return;
				var image = manager._image;
				var pack = TexturePackManager.CurrentPack;

				// Only touch the normal game background, never raids, bosses, minigames or the lobby.
				var active = manager.ActiveBackground;
				var nav = NavigationManager.Instance;
				var inGame = active != null && active.Type == BackgroundType.Game && nav != null;

				Sprite wanted = null;
				if (inGame && pack != null && pack.HasBackgrounds) {
					var screen = nav.ActiveContent.ToString().ToLowerInvariant();
					// The open tab's own picture first, then the screen's, then the default.
					TabNames(screen);
					foreach (var name in Names) {
						wanted = pack.TryGetBackground(name);
						if (wanted != null) break;
					}
					if (wanted == null) wanted = pack.TryGetBackground(screen) ?? pack.TryGetBackground(DefaultName);
				}

				var current = image.sprite;
				var currentPtr = current != null ? current.Pointer : IntPtr.Zero;
				var ours = _applied != IntPtr.Zero && currentPtr == _applied;

				if (wanted == null) {
					// Nothing of ours belongs here: hand the game its own picture back.
					if (ours && inGame && _gameSprite != null) Apply(image, _gameSprite, _gameAspect, false);
					if (!ours) _applied = IntPtr.Zero;
					return;
				}

				if (currentPtr == wanted.Pointer) return;

				// Remember the game's own picture the first time we replace it.
				if (!ours && current != null) {
					_gameSprite = current;
					var fitter = image.GetComponent<AspectRatioFitter>();
					_gameAspect = fitter != null ? fitter.aspectRatio : 0;
				}

				Apply(image, wanted, wanted.rect.width / Math.Max(1f, wanted.rect.height), true);
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Per screen backgrounds failed.", e);
			}
		}

		/// <summary>Fills <see cref="Names"/> with the file names the open tab of this screen may use.</summary>
		private static void TabNames(string screen) {
			Names.Clear();
			try {
				var manager = ActiveTabManager();
				if (manager == null) return;

				// The raids screen: one picture per raid.
				var raids = manager.GetComponent<global::Navigation.RaidsContentPage>();
				if (raids != null) {
					var raid = raids.GetCurrentlySelectedRaidType().ToString();
					if (raid != "None") Names.Add(screen + "_" + Clean(raid));
				}

				var index = manager.GetIndexOfActivePanel();
				if (index < 0) return;
				var buttons = manager._buttons;
				if (buttons != null && index < buttons.Length && buttons[index] != null) {
					var label = buttons[index].GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
					var text = label != null ? Clean(label.text) : "";
					if (text.Length > 0) Names.Add(screen + "_" + text);
				}
				Names.Add(screen + "_tab" + (index + 1));

				// Say once which names a tab answers to, for people making packs.
				var key = string.Join(", ", Names);
				if (LoggedTabs.Add(key)) IdleLog.Info("Wallpaper names for this tab: " + key);
			} catch (Exception) {
				// A screen we can't read the tabs of just uses its own picture.
			}
		}

		private static global::Buttons.GenericPanelManager ActiveTabManager() {
			for (var i = TabManagers.Count - 1; i >= 0; i--) {
				if (TabManagers[i] == null) { TabManagers.RemoveAt(i); continue; }
				if (TabManagers[i].gameObject.activeInHierarchy) return TabManagers[i];
			}
			if (Time.unscaledTime < _nextManagerSearch) return null;
			_nextManagerSearch = Time.unscaledTime + 3f;
			TabManagers.Clear();
			foreach (var manager in Resources.FindObjectsOfTypeAll<global::Buttons.GenericPanelManager>()) {
				if (manager == null || !manager.gameObject.scene.IsValid()) continue;
				if (manager.GetComponent<global::Main.ContentPage>() == null) continue;
				TabManagers.Add(manager);
			}
			foreach (var manager in TabManagers) if (manager.gameObject.activeInHierarchy) return manager;
			return null;
		}

		// "Haunted Graveyard" -> "haunted_graveyard"; colour codes and the like are dropped.
		private static string Clean(string text) {
			if (string.IsNullOrEmpty(text)) return "";
			text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", "");
			var result = new System.Text.StringBuilder();
			foreach (var c in text.Trim().ToLowerInvariant()) {
				if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') result.Append(c);
				else if (result.Length > 0 && result[result.Length - 1] != '_') result.Append('_');
			}
			return result.ToString().Trim('_');
		}

		private static void Apply(Image image, Sprite sprite, float aspect, bool isOurs) {
			image.sprite = sprite;
			// Keep the picture's own proportions so it's cropped, not stretched.
			var fitter = image.GetComponent<AspectRatioFitter>();
			if (fitter != null && aspect > 0) fitter.aspectRatio = aspect;
			_applied = isOurs ? sprite.Pointer : IntPtr.Zero;
		}
	}
}
