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
	/// </summary>
	public static class PageBackgrounds {

		private const string DefaultName = "default";

		private static bool _started;
		private static bool _loggedError;
		private static Sprite _gameSprite;
		private static float _gameAspect;
		private static IntPtr _applied = IntPtr.Zero;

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
					wanted = pack.TryGetBackground(nav.ActiveContent.ToString().ToLowerInvariant())
					         ?? pack.TryGetBackground(DefaultName);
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

		private static void Apply(Image image, Sprite sprite, float aspect, bool isOurs) {
			image.sprite = sprite;
			// Keep the picture's own proportions so it's cropped, not stretched.
			var fitter = image.GetComponent<AspectRatioFitter>();
			if (fitter != null && aspect > 0) fitter.aspectRatio = aspect;
			_applied = isOurs ? sprite.Pointer : IntPtr.Zero;
		}
	}
}
