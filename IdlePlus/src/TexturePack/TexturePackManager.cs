using System;
using System.Collections.Generic;
using System.IO;
using IdlePlus.API.Event;
using IdlePlus.Utilities;
using UnityEngine;

namespace IdlePlus.TexturePack {

	/// <summary>
	/// Several texture packs can be active at once. They're kept in priority
	/// order: when two packs both have a picture for the same thing, the one
	/// higher in the list is used.
	/// </summary>
	public class TexturePackManager {

		public const int PackVersion = 1;
		private const string TexturePackFile = "texturepack.txt";
		private const string ActiveFile = "active.txt";

		public static TexturePackManager Instance;

		/// <summary>
		/// All active packs behind one object, or null when no pack is active.
		/// Asking it for a picture checks the packs in priority order.
		/// </summary>
		public static TexturePack CurrentPack { get; private set; }

		/// <summary>Every pack found in the texturepacks folder.</summary>
		public static IReadOnlyList<TexturePack> AllPacks => Instance._texturePacks;

		/// <summary>The active packs, highest priority first.</summary>
		public static IReadOnlyList<TexturePack> ActivePacks => Instance._active;

		private readonly List<TexturePack> _texturePacks = new List<TexturePack>();
		private List<TexturePack> _active = new List<TexturePack>();

		public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "texturepacks");

		public static void Load() {
			Instance = new TexturePackManager();

			try {
				Directory.CreateDirectory(Folder);
				var readmePath = Path.Combine(Folder, "README.txt");
				try { if (!File.Exists(readmePath)) File.WriteAllText(readmePath, "Place your texture packs here."); }
				catch (IOException) { /* another game window is writing it */ }

				// Packs dropped in as a .zip are unpacked first.
				foreach (var note in PackCatalog.UnpackLocalZips(Folder)) IdleLog.Info("Texture packs: " + note);

				foreach (var outer in Directory.GetDirectories(Folder)) {
					if (Path.GetFileName(outer).StartsWith(".")) continue; // a half-finished download
					// The pack may be in the folder itself or in a folder inside it.
					var directory = PackCatalog.FindPackFolder(outer);
					if (directory == null) continue;
					var meta = PackMeta.Load(directory, File.ReadAllLines(Path.Combine(directory, TexturePackFile)));
					if (meta == null) continue;
					// The same pack twice (a zip and a folder of it, say): keep the first.
					if (Instance._texturePacks.Exists(pack => pack.Meta.Name == meta.Name)) continue;
					Instance._texturePacks.Add(new TexturePack(directory, meta));
				}

				IdleLog.Info($"Found {Instance._texturePacks.Count} texture pack(s): " +
				             string.Join(", ", Instance._texturePacks.ConvertAll(pack => pack.Meta.Name)));
			} catch (Exception e) {
				IdleLog.Error("Couldn't read the texture packs folder.", e);
			}

			// Unity isn't ready for textures yet while the plugin loads, wait a frame.
			IdleTasks.Run(() => Activate(ReadActiveNames(), false));
		}

		/// <summary>The saved list of active pack names, highest priority first.</summary>
		private static List<string> ReadActiveNames() {
			var names = new List<string>();
			var text = SharedFiles.ReadAllText(Path.Combine(Folder, ActiveFile));
			if (text == null) return names;
			foreach (var line in text.Split('\n')) {
				var name = line.Trim();
				if (name.Length > 0 && !names.Contains(name)) names.Add(name);
			}
			return names;
		}

		/// <summary>
		/// A pack that was just downloaded isn't loaded until the game restarts.
		/// Put it at the top of the saved list so it is on when it does.
		/// </summary>
		public static void AddToActiveFile(string name) {
			try {
				var names = ReadActiveNames();
				if (names.Contains(name)) return;
				names.Insert(0, name);
				SharedFiles.WriteAllText(Path.Combine(Folder, ActiveFile), string.Join("\n", names));
			} catch (Exception e) {
				IdleLog.Warn("Couldn't turn the downloaded pack on: " + e.Message);
			}
		}

		/// <summary>Make these packs the active ones, in this order, and remember it.</summary>
		public static void SetActive(List<string> names) {
			try { SharedFiles.WriteAllText(Path.Combine(Folder, ActiveFile), string.Join("\n", names)); }
			catch (Exception e) { IdleLog.Warn("Couldn't save the active texture packs: " + e.Message); }
			Activate(names, true);
		}

		private static void Activate(List<string> names, bool log) {
			try {
				var next = new List<TexturePack>();
				foreach (var name in names) {
					var pack = Instance._texturePacks.Find(p => p.Meta.Name == name);
					if (pack == null) { IdleLog.Warn($"The texture pack '{name}' is no longer in the folder."); continue; }
					next.Add(pack);
				}

				foreach (var pack in Instance._active) if (!next.Contains(pack)) pack.Unload();
				foreach (var pack in next) if (!Instance._active.Contains(pack)) pack.Load();

				Instance._active = next;
				CurrentPack = next.Count == 0 ? null : new CombinedTexturePack(next);
				IdleLog.Info("Active texture packs, highest priority first: " +
				             (next.Count == 0 ? "none" : string.Join(" > ", next.ConvertAll(p => p.Meta.Name))));
				Events.IdlePlus.OnTexturepackLoaded.Call();
			} catch (Exception e) {
				IdleLog.Error("Couldn't activate the texture packs.", e);
			}
		}
	}

	/// <summary>Answers from the first active pack that has the picture.</summary>
	public class CombinedTexturePack : TexturePack {

		private readonly List<TexturePack> _packs;

		public CombinedTexturePack(List<TexturePack> packs) : base(null, null) {
			_packs = packs;
		}

		public override bool HasBackgrounds {
			get { foreach (var pack in _packs) if (pack.HasBackgrounds) return true; return false; }
			protected set { }
		}

		public override void Load() { }
		public override void Unload() { }

		public override Sprite TryGetItemSprite(string name) {
			foreach (var pack in _packs) { var sprite = pack.TryGetItemSprite(name); if (sprite != null) return sprite; }
			return null;
		}

		public override Sprite TryGetCombatSprite(string category, string name) {
			foreach (var pack in _packs) { var sprite = pack.TryGetCombatSprite(category, name); if (sprite != null) return sprite; }
			return null;
		}

		public override Sprite TryGetMiscSprite(string name) {
			foreach (var pack in _packs) { var sprite = pack.TryGetMiscSprite(name); if (sprite != null) return sprite; }
			return null;
		}

		public override Sprite TryGetBackground(string name) {
			foreach (var pack in _packs) {
				if (!pack.HasBackgrounds) continue;
				var sprite = pack.TryGetBackground(name);
				if (sprite != null) return sprite;
			}
			return null;
		}
	}
}
