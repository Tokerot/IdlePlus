using System;
using System.Collections.Generic;
using IdlePlus.Utilities;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Theme {

	/// <summary>
	/// Some buttons aren't a flat colour but a picture drawn in the game's
	/// teal, like the sort buttons beside the inventory. Changing their colour
	/// property does nothing, so for those a recoloured copy of the picture is
	/// made and shown instead. The game's own picture is kept and put back when
	/// the theme is turned off.
	/// </summary>
	public static class ThemeSprites {

		private class Entry {
			public Image Image;
			public Sprite Original;
			public Sprite Themed;
		}

		private static readonly List<Entry> Entries = new List<Entry>();
		private static readonly Dictionary<int, Sprite> Cache = new Dictionary<int, Sprite>();

		private static Transform _container;
		private static string _key = "off";
		private static float _nextTick, _nextSearch;
		private static bool _loggedError;

		/// <summary>Called every frame, does its work a couple of times a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextTick) return;
			_nextTick = Time.unscaledTime + 0.4f;
			try { Update(); }
			catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Recolouring button pictures failed.", e);
			}
		}

		private static void Update() {
			if (_container == null) {
				Entries.Clear();
				if (Time.unscaledTime < _nextSearch) return;
				_nextSearch = Time.unscaledTime + 2f;
				foreach (var buttons in Resources.FindObjectsOfTypeAll<global::Inventory.InventorySortingButtons>()) {
					if (buttons == null || !buttons.gameObject.scene.IsValid()) continue;
					_container = buttons.transform;
					break;
				}
				if (_container == null) return;
				foreach (var image in _container.GetComponentsInChildren<Image>(true))
					Entries.Add(new Entry { Image = image });

				// The equipment / pets tab buttons beside the loadouts are the same kind of picture.
				var page = _container.parent != null ? _container.parent.parent : null;
				var tabs = page != null ? page.Find("InventoryEquipment/Buttons") : null;
				if (tabs != null)
					foreach (var image in tabs.GetComponentsInChildren<Image>(true))
						Entries.Add(new Entry { Image = image });
			}

			var key = ThemeManager.Active
				? ThemeManager.HueShift.ToString("R") + "|" + ThemeManager.Saturation.ToString("R")
				: "off";
			if (key != _key) {
				// Another theme: put the game's pictures back and forget our copies.
				_key = key;
				foreach (var entry in Entries) {
					if (entry.Image != null && entry.Themed != null && entry.Image.sprite != null &&
					    entry.Image.sprite.Pointer == entry.Themed.Pointer) entry.Image.sprite = entry.Original;
					entry.Themed = null;
				}
				foreach (var sprite in Cache.Values) {
					if (sprite == null) continue;
					var texture = sprite.texture;
					UnityEngine.Object.Destroy(sprite);
					if (texture != null) UnityEngine.Object.Destroy(texture);
				}
				Cache.Clear();
			}

			foreach (var entry in Entries) {
				if (entry.Image == null) { _container = null; return; }
				var current = entry.Image.sprite;
				if (current == null) continue;
				if (entry.Themed != null && current.Pointer == entry.Themed.Pointer) continue;

				// A picture we haven't seen on this button: it's the game's.
				entry.Original = current;
				entry.Themed = null;
				if (!ThemeManager.Active) continue;
				entry.Themed = Recoloured(current);
				if (entry.Themed != null) entry.Image.sprite = entry.Themed;
			}
		}

		private static Sprite Recoloured(Sprite source) {
			var id = source.GetInstanceID();
			if (Cache.TryGetValue(id, out var cached) && cached != null) return cached;

			var atlas = source.texture;
			if (atlas == null) return null;
			var full = source.rect;
			var part = source.textureRect;
			var offset = source.textureRectOffset;
			int width = Mathf.RoundToInt(full.width), height = Mathf.RoundToInt(full.height);
			int partWidth = Mathf.RoundToInt(part.width), partHeight = Mathf.RoundToInt(part.height);
			if (width < 1 || height < 1 || partWidth < 1 || partHeight < 1 || width > 1024 || height > 1024) return null;

			// The game's textures can't be read directly, draw the atlas to a
			// temporary surface and read the picture's pixels from that.
			var surface = RenderTexture.GetTemporary(atlas.width, atlas.height, 0, RenderTextureFormat.ARGB32,
				RenderTextureReadWrite.sRGB);
			var previous = RenderTexture.active;
			var piece = new Texture2D(partWidth, partHeight, TextureFormat.RGBA32, false);
			try {
				Graphics.Blit(atlas, surface);
				RenderTexture.active = surface;
				piece.ReadPixels(new Rect(part.x, part.y, partWidth, partHeight), 0, 0);
			} finally {
				RenderTexture.active = previous;
				RenderTexture.ReleaseTemporary(surface);
			}

			var from = piece.GetPixels32();
			var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
			var to = new Color32[width * height];
			int offsetX = Mathf.RoundToInt(offset.x), offsetY = Mathf.RoundToInt(offset.y);
			float shift = ThemeManager.HueShift, saturation = ThemeManager.Saturation;
			for (var y = 0; y < partHeight; y++) {
				var targetY = y + offsetY;
				if (targetY < 0 || targetY >= height) continue;
				for (var x = 0; x < partWidth; x++) {
					var targetX = x + offsetX;
					if (targetX < 0 || targetX >= width) continue;
					var pixel = from[y * partWidth + x];
					if (pixel.a != 0) pixel = ThemeManager.Transform(pixel, shift, saturation);
					to[targetY * width + targetX] = pixel;
				}
			}
			UnityEngine.Object.Destroy(piece);

			result.SetPixels32(to);
			result.filterMode = atlas.filterMode;
			result.wrapMode = TextureWrapMode.Clamp;
			result.Apply(false, false);
			result.hideFlags = HideFlags.HideAndDontSave;

			var pivot = new Vector2(source.pivot.x / width, source.pivot.y / height);
			var sprite = Sprite.Create(result, new Rect(0, 0, width, height), pivot, source.pixelsPerUnit, 0,
				SpriteMeshType.FullRect, source.border);
			sprite.name = source.name + " (themed)";
			sprite.hideFlags = HideFlags.HideAndDontSave;
			Cache[id] = sprite;
			return sprite;
		}
	}
}
