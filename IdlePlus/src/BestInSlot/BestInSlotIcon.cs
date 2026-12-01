using System;
using UnityEngine;

namespace IdlePlus.BestInSlot {

	/// <summary>The button's icon, a small drawing kept inside the mod.</summary>
	public static class BestInSlotIcon {

		private static Sprite _sprite;

		public static Sprite Sprite {
			get {
				if (_sprite != null) return _sprite;
				var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
				texture.LoadImage(Convert.FromBase64String(Png));
				texture.hideFlags = HideFlags.HideAndDontSave;
				_sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
				_sprite.hideFlags = HideFlags.HideAndDontSave;
				return _sprite;
			}
		}

		private const string Png =
			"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";
	}
}
