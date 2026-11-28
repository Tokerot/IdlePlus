using System.Diagnostics;
using System.IO;
using IdlePlus.Utilities;
using IdlePlus.Utilities.Atlas;
using IdlePlus.Utilities.Extensions;
using Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.TexturePack {
	public class TexturePack {
		
		private const string ItemsFolder = "items";
		private const string TasksFolder = "tasks";
		private const string MiscFolder = "misc";
		private const string BackgroundsFolder = "backgrounds";
		private static readonly string[] BackgroundExtensions = { ".png", ".jpg", ".jpeg" };
        
		public readonly string Path;
		public readonly PackMeta Meta;

		private Atlas _itemAtlas;
		private Atlas _taskAtlas;
		private Atlas _miscAtlas;

		// Wallpapers are big, so they're loaded one by one when first needed
		// instead of being packed into an atlas. A null entry means "no file".
		private readonly System.Collections.Generic.Dictionary<string, Sprite> _backgrounds =
			new System.Collections.Generic.Dictionary<string, Sprite>();

		/// <summary>If this pack has a <c>backgrounds</c> folder at all.</summary>
		public virtual bool HasBackgrounds { get; protected set; }

		public TexturePack(string path, PackMeta meta) {
			Path = path;
			Meta = meta;
		}

		public virtual void Load() {
			var watch = Stopwatch.StartNew();
            
			if (_itemAtlas == null) _itemAtlas = CreateAtlas(ItemsFolder);
			if (_taskAtlas == null) _taskAtlas = CreateAtlas(TasksFolder);
			if (_miscAtlas == null) _miscAtlas = CreateAtlas(MiscFolder);
			HasBackgrounds = Directory.Exists(System.IO.Path.Combine(Path, BackgroundsFolder));

			watch.Stop();
			var elapsed = watch.ElapsedMilliseconds;
			IdleLog.Info($"Loaded texture pack {Meta.Name} by {Meta.Author} in {elapsed}ms.");
		}

		public virtual void Unload() {
			_itemAtlas?.Destroy();
			_taskAtlas?.Destroy();
			_miscAtlas?.Destroy();
			_itemAtlas = null;
			_taskAtlas = null;
			_miscAtlas = null;
			_backgrounds.Clear();
		}

		/// <summary>Every combat picture in the pack as "category/name", lower case.</summary>
		public System.Collections.Generic.List<string> CombatFiles() {
			var result = new System.Collections.Generic.List<string>();
			var folder = System.IO.Path.Combine(Path, TasksFolder, "combat");
			if (!Directory.Exists(folder)) return result;
			foreach (var file in Directory.EnumerateFiles(folder, "*.png", SearchOption.AllDirectories)) {
				var relative = file.Substring(folder.Length + 1).Replace('\\', '/');
				result.Add(relative.Substring(0, relative.Length - 4).ToLowerInvariant());
			}
			return result;
		}
		
		// File names are matched without regard to upper or lower case, older
		// packs don't always follow the game's lower case names.
		public virtual Sprite TryGetItemSprite(string name) {
			return _itemAtlas?.TryGetSprite($@"{ItemsFolder}\{name}.png".ToLowerInvariant());
		}
		
		public void TryApplyItemSprite(string name, object obj) {
			TryApplySprite(TryGetItemSprite(name), obj, name);
		}

		public virtual Sprite TryGetCombatSprite(string category, string name) {
			return _taskAtlas?.TryGetSprite($@"{TasksFolder}\combat\{category}\{name}.png".ToLowerInvariant());
		}
		
		public void TryApplyCombatSprite(string category, string name, GameObject obj) {
			TryApplySprite(TryGetCombatSprite(category, name), obj, name);
		}

		/// <summary>
		/// The wallpaper for a screen, e.g. "woodcutting" or "default", or null
		/// if the pack doesn't have one.
		/// </summary>
		public virtual Sprite TryGetBackground(string name) {
			if (_backgrounds.TryGetValue(name, out var cached)) return cached;

			Sprite sprite = null;
			try {
				foreach (var extension in BackgroundExtensions) {
					var file = System.IO.Path.Combine(Path, BackgroundsFolder, name + extension);
					if (!File.Exists(file)) continue;

					var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
					tex.LoadImage(File.ReadAllBytes(file));
					tex.filterMode = FilterMode.Bilinear;
					tex.wrapMode = TextureWrapMode.Clamp;
					// Stop Unity from unloading it while no screen is showing it.
					tex.hideFlags = HideFlags.HideAndDontSave;

					sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
					sprite.hideFlags = HideFlags.HideAndDontSave;
					IdleLog.Info($"Loaded background '{name}' ({tex.width}x{tex.height}) from {Meta.Name}.");
					break;
				}
			} catch (System.Exception e) {
				IdleLog.Warn($"Couldn't load background '{name}' from {Meta.Name}: {e.Message}");
			}

			_backgrounds[name] = sprite;
			return sprite;
		}

		public virtual Sprite TryGetMiscSprite(string name) {
			return _miscAtlas?.TryGetSprite($@"{MiscFolder}\{name}.png".ToLowerInvariant());
		}
		
		public void TryApplyMiscSprite(string name, object obj) {
			TryApplySprite(TryGetMiscSprite(name), obj, name);
		}

		private Atlas CreateAtlas(string folder) {
			AtlasGenerator generator = null;

			if (!Directory.Exists(System.IO.Path.Combine(Path, folder))) return null;
			var i = 0;
			foreach (var filePath in Directory.EnumerateFiles(System.IO.Path.Combine(Path, folder), "*.png", 
				         SearchOption.AllDirectories)) {
				var relativePath = filePath.Substring(Path.Length + 1);
				i++;
				
				var bytes = File.ReadAllBytes(filePath);
				var tex = new Texture2D(2, 2);
				tex.LoadImage(bytes);
				tex.ignoreMipmapLimit = true;
				tex.filterMode = FilterMode.Point;
				tex.anisoLevel = 1;

				if (generator == null) generator = new AtlasGenerator();
				generator.AddTexture(tex, relativePath.Replace('/', '\\').ToLowerInvariant());
			}
			
			return generator?.Build();
		}
		
		private static void TryApplySprite(Sprite sprite, object obj, string name) {
			if (sprite == null) return;
			var image = TryGetImage(obj, name);
			if (image != null) image.sprite = sprite;
		}
        
		private static Image TryGetImage(object obj, string name) {
			switch (obj) {
				case Image img: return img;
				case GameObject go: return go.Use<Image>();
				case Transform tr: return tr.Use<Image>();
			}
			IdleLog.Warn($"Couldn't get Image component when trying to apply sprite {name}.");
			return null;
		}
	}
}