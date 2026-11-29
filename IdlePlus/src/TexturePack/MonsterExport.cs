using System;
using System.Collections.Generic;
using System.IO;
using IdlePlus.Utilities;
using UnityEngine;

namespace IdlePlus.TexturePack {

	/// <summary>
	/// For people making texture packs: saves the game's own picture of every
	/// monster to a folder, laid out the way a pack's tasks/combat folder is,
	/// so there is something to start from.
	///
	/// Only runs when asked for, by putting an empty file called
	/// export-monsters.txt in plugins/IdlePlus/dev. While that file is there,
	/// the picture of each monster is saved as the game puts it on its card:
	/// open the combat areas you want. Delete the file to stop.
	/// </summary>
	public static class MonsterExport {

		private static string DevFolder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev");
		private static string Flag => Path.Combine(DevFolder, "export-monsters.txt");
		private static string Output => Path.Combine(DevFolder, "monsters");

		// The game's own pictures, as seen on the cards before any texture pack replaces them.
		private static readonly Dictionary<string, Sprite> Seen = new Dictionary<string, Sprite>();
		private static readonly HashSet<string> Saved = new HashSet<string>();
		private static float _nextTick;
		private static bool _on, _loggedError;
		private static int _reported;

		/// <summary>Called for every monster card when the game sets it up, before a pack changes its picture.</summary>
		public static void Remember(string category, string name, Sprite original) {
			if (original == null || string.IsNullOrEmpty(name)) return;
			if (string.IsNullOrEmpty(category)) category = "clan_boss";
			Seen[category + "/" + name] = original;
		}

		/// <summary>Called every frame, does its work every couple of seconds.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextTick) return;
			_nextTick = Time.unscaledTime + 2f;
			try {
				_on = File.Exists(Flag);
				if (!_on || Seen.Count == Saved.Count) return;
				foreach (var entry in Seen) {
					if (Saved.Contains(entry.Key) || entry.Value == null || entry.Value.texture == null) continue;
					var split = entry.Key.IndexOf('/');
					var folder = Path.Combine(Output, Safe(entry.Key.Substring(0, split)));
					Directory.CreateDirectory(folder);
					File.WriteAllBytes(Path.Combine(folder, Safe(entry.Key.Substring(split + 1)) + ".png"), Png(entry.Value));
					Saved.Add(entry.Key);
				}
				if (Saved.Count != _reported) {
					_reported = Saved.Count;
					IdleLog.Info($"Monster pictures: {Saved.Count} saved to plugins/IdlePlus/dev/monsters so far.");
				}
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Monster picture export failed.", e);
			}
		}

		private static string Safe(string name) {
			foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
			return name;
		}

		// The game's textures can't be read directly: draw the sheet to a temporary
		// surface and read the monster's part of it from there.
		private static byte[] Png(Sprite sprite) {
			var sheet = sprite.texture;
			var part = sprite.textureRect;
			int width = Mathf.Max(1, Mathf.RoundToInt(part.width)), height = Mathf.Max(1, Mathf.RoundToInt(part.height));
			var surface = RenderTexture.GetTemporary(sheet.width, sheet.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			var previous = RenderTexture.active;
			var picture = new Texture2D(width, height, TextureFormat.RGBA32, false);
			try {
				Graphics.Blit(sheet, surface);
				RenderTexture.active = surface;
				picture.ReadPixels(new Rect(part.x, part.y, width, height), 0, 0);
				picture.Apply(false, false);
				return ImageConversion.EncodeToPNG(picture);
			} finally {
				RenderTexture.active = previous;
				RenderTexture.ReleaseTemporary(surface);
				UnityEngine.Object.Destroy(picture);
			}
		}
	}
}
