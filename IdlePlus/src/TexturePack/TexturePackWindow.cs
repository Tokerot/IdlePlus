using System;
using System.Collections.Generic;
using Databases;
using IdlePlus.Attributes;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.TexturePack {

	/// <summary>
	/// The window for choosing which texture packs are on and in what order.
	/// The list is in priority order: where packs overlap, the higher one wins.
	/// </summary>
	public static class TexturePackWindow {

		private class Row {
			public TexturePack Pack;
			public bool On;
		}

		private static readonly Color PanelColor = new Color(0.11f, 0.11f, 0.12f, 0.98f);
		private static readonly Color RowColor = new Color(0.17f, 0.17f, 0.19f, 1f);
		private static readonly Color ButtonColor = new Color(0.27f, 0.27f, 0.30f, 1f);
		private static readonly Color OnColor = new Color(0.20f, 0.42f, 0.24f, 1f);
		private static readonly Color OffColor = new Color(0.36f, 0.20f, 0.20f, 1f);

		private static GameObject _root;
		private static RectTransform _list;
		private static readonly List<Row> Rows = new List<Row>();

		// Packs that can be downloaded from the mod's GitHub page.
		private static List<CatalogPack> _catalog;
		private static bool _fetching;
		private static string _catalogNote = "";
		private static readonly Dictionary<string, string> DownloadNotes = new Dictionary<string, string>();
		private static readonly HashSet<string> Busy = new HashSet<string>();

		// What each pack's compatibility check found, by pack name.
		private static readonly Dictionary<string, string> Reports = new Dictionary<string, string>();

		public static void AddOpenButton(Transform parent) {
			var button = MakeButton("IdlePlusTexturePacksButton", parent, "Texture packs...", ButtonColor, Show);
			button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
			button.anchoredPosition = new Vector2(312, -18);
			button.sizeDelta = new Vector2(220, 42);
		}

		public static void Show() {
			try {
				if (_root == null) Build();

				// Active packs first, in their order, then the rest.
				Rows.Clear();
				foreach (var pack in TexturePackManager.ActivePacks) Rows.Add(new Row { Pack = pack, On = true });
				foreach (var pack in TexturePackManager.AllPacks)
					if (!Rows.Exists(row => row.Pack == pack)) Rows.Add(new Row { Pack = pack, On = false });

				Rebuild();
				_root.SetActive(true);
				_root.transform.SetAsLastSibling();
				FetchCatalog();
			} catch (Exception e) {
				IdleLog.Error("Couldn't open the texture pack window.", e);
			}
		}

		private static void Hide() {
			if (_root != null) _root.SetActive(false);
		}

		private static void Save() {
			var names = new List<string>();
			foreach (var row in Rows) if (row.On) names.Add(row.Pack.Meta.Name);
			TexturePackManager.SetActive(names);
			CheckCompatibility();
			Hide();
		}

		#region Downloads

		// Ask GitHub which packs can be downloaded. Once per session is enough.
		private static void FetchCatalog() {
			if (_catalog != null || _fetching) return;
			_fetching = true;
			System.Threading.Tasks.Task.Run(async () => {
				List<CatalogPack> list = null;
				var note = "";
				try { list = await PackCatalog.Fetch().ConfigureAwait(false); }
				catch (Exception e) { note = "Couldn't get the list of downloadable packs: " + (e.InnerException?.Message ?? e.Message); }
				MainThread.Post(() => {
					_fetching = false;
					_catalog = list;
					_catalogNote = note;
					if (note.Length > 0) IdleLog.Info(note);
					if (_root != null && _root.activeSelf) Rebuild();
				});
			});
		}

		// The packs in the list that aren't installed, or are installed in an older version.
		private static List<CatalogPack> Downloadable(out Dictionary<string, int> installed) {
			var result = new List<CatalogPack>();
			installed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			if (_catalog == null) return result;
			try { installed = PackCatalog.Installed(TexturePackManager.Folder); } catch { /* treat as none */ }
			foreach (var pack in _catalog) {
				var have = installed.TryGetValue(pack.Name, out var version);
				if (!have || version < pack.Version || DownloadNotes.ContainsKey(pack.Name)) result.Add(pack);
			}
			return result;
		}

		private static void Download(CatalogPack pack) {
			if (!Busy.Add(pack.Name)) return;
			DownloadNotes[pack.Name] = "Downloading...";
			Rebuild();
			var folder = TexturePackManager.Folder;
			System.Threading.Tasks.Task.Run(async () => {
				string note;
				try {
					var zip = await PackCatalog.Download(pack).ConfigureAwait(false);
					PackCatalog.Install(zip, folder, pack);
					TexturePackManager.AddToActiveFile(pack.Name);
					note = "<color=#7bd88f>Installed. Restart the game to use it.</color>";
					IdleLog.Info($"Texture pack {pack.Name} (version {pack.Version}) downloaded and installed.");
				} catch (Exception e) {
					note = "<color=#FF7675>Failed: " + Plain(e.InnerException?.Message ?? e.Message) + "</color>";
					IdleLog.Error($"Couldn't download the texture pack {pack.Name}.", e);
				}
				MainThread.Post(() => {
					Busy.Remove(pack.Name);
					DownloadNotes[pack.Name] = note;
					if (_root != null && _root.activeSelf) Rebuild();
				});
			});
		}

		private static void OpenFolder() {
			var folder = TexturePackManager.Folder;
			System.IO.Directory.CreateDirectory(folder);
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = false });
		}

		private static string Megabytes(long bytes) =>
			bytes <= 0 ? "" : (bytes / 1048576.0).ToString(bytes < 10485760 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " MB";

		#endregion

		#region Compatibility

		/// <summary>
		/// After login the game's monster list is known: check every active
		/// pack's combat pictures against it, so pictures made for monsters
		/// that were renamed or removed since the pack was made show up.
		/// </summary>
		[Initialize]
		private static void CheckCompatibility() {
			try {
				var known = new HashSet<string>();
				var tasks = TaskDatabase.Tasks;
				if (tasks == null) return;
				foreach (var byType in tasks) {
					if (byType.Value == null) continue;
					foreach (var entry in byType.Value) {
						var task = entry.Value;
						if (task == null || string.IsNullOrEmpty(task.Name)) continue;
						var category = task.IdentifiableType;
						if (string.IsNullOrEmpty(category)) category = "clan_boss";
						known.Add((category + "/" + task.Name).ToLowerInvariant());
					}
				}
				if (known.Count == 0) return;

				foreach (var pack in TexturePackManager.ActivePacks) {
					var files = pack.CombatFiles();
					if (files.Count == 0) { Reports.Remove(pack.Meta.Name); continue; }
					var unmatched = files.FindAll(file => !known.Contains(file));
					Reports[pack.Meta.Name] = unmatched.Count == 0
						? $"all {files.Count} monster pictures match the current game"
						: $"{files.Count - unmatched.Count} of {files.Count} monster pictures match the current game";
					IdleLog.Info($"Texture pack {pack.Meta.Name}: {Reports[pack.Meta.Name]}." +
					             (unmatched.Count > 0 ? " Not used: " + string.Join(", ", unmatched) : ""));
				}
			} catch (Exception e) {
				IdleLog.Warn("Couldn't check texture pack compatibility: " + e.Message);
			}
		}

		#endregion

		#region UI

		private static void Rebuild() {
			for (var i = _list.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(_list.GetChild(i).gameObject);

			const float height = 58, gap = 6;
			var downloadable = Downloadable(out var installed);
			// Seven rows fit; what can be downloaded takes its share, with one row's worth for the heading.
			var room = downloadable.Count > 0 ? Math.Max(2, 6 - Math.Min(downloadable.Count, 4)) : 7;
			var shown = Math.Min(Rows.Count, room);

			if (Rows.Count == 0) {
				var none = CraftCalculatorPopup.Text("None", _list,
					"No texture packs installed. Download one below, or put a pack folder or .zip in the texture packs " +
					"folder and restart the game.", 18, TextAlignmentOptions.TopLeft);
				TopLeft(none.rectTransform, 0, 0, 712, 60);
				none.enableWordWrapping = true;
				shown = 1;
			}

			// What can be downloaded.
			var y = -shown * (height + gap);
			var noteText = _fetching ? "Looking for packs to download..." : _catalogNote;
			if (downloadable.Count > 0 || noteText.Length > 0) {
				var heading = CraftCalculatorPopup.Text("Heading", _list,
					downloadable.Count > 0 ? "Available to download" : Plain(noteText), 18, TextAlignmentOptions.Left);
				TopLeft(heading.rectTransform, 0, y - 6, 712, 28);
				heading.color = new Color(0.7f, 0.7f, 0.7f, 1f);
				y -= 40;
			}
			for (var i = 0; i < downloadable.Count && i < 7 - shown - 1 + (Rows.Count == 0 ? 0 : 0); i++) {
				var pack = downloadable[i];
				var rect = Rect("Download" + i, _list);
				TopLeft(rect, 0, y - i * (height + gap), 712, height);
				rect.gameObject.AddComponent<Image>().color = RowColor;

				var title = Plain(pack.Name) + "  <size=75%><color=#a0a0a0>by " + Plain(pack.Author) + "</color></size>";
				var name = CraftCalculatorPopup.Text("Name", rect, title, 20, TextAlignmentOptions.Left);
				TopLeft(name.rectTransform, 14, -4, 520, 30);
				name.enableWordWrapping = false;
				name.overflowMode = TextOverflowModes.Ellipsis;

				var update = installed.TryGetValue(pack.Name, out var have);
				if (!DownloadNotes.TryGetValue(pack.Name, out var note))
					note = (update ? "Update available. " : "") + Plain(pack.Description) +
					       (pack.Size > 0 ? "  (" + Megabytes(pack.Size) + ")" : "");
				var detail = CraftCalculatorPopup.Text("Detail", rect, note, 15, TextAlignmentOptions.Left);
				TopLeft(detail.rectTransform, 14, -32, 540, 22);
				detail.color = new Color(0.65f, 0.65f, 0.65f, 1f);
				detail.richText = true;
				detail.enableWordWrapping = false;
				detail.overflowMode = TextOverflowModes.Ellipsis;

				// Nothing left to do once it is installed and up to date.
				var done = update && have >= pack.Version;
				if (!done && !Busy.Contains(pack.Name)) {
					var button = MakeButton("Get", rect, update ? "Update" : "Download", OnColor, () => Download(pack));
					TopLeft(button, 564, -10, 140, 38);
				}
			}

			if (Rows.Count == 0) return;
			for (var i = 0; i < shown; i++) {
				var index = i;
				var row = Rows[i];

				var rect = Rect("Row" + i, _list);
				TopLeft(rect, 0, -i * (height + gap), 712, height);
				rect.gameObject.AddComponent<Image>().color = RowColor;

				// Pack names are other people's text, don't let it be read as formatting.
				var title = Plain(row.Pack.Meta.Name) + "  <size=75%><color=#a0a0a0>by " + Plain(row.Pack.Meta.Author) + "</color></size>";
				var name = CraftCalculatorPopup.Text("Name", rect, (i + 1) + ".  " + title, 20, TextAlignmentOptions.Left);
				TopLeft(name.rectTransform, 14, -4, 420, 30);
				name.enableWordWrapping = false;
				name.overflowMode = TextOverflowModes.Ellipsis;

				Reports.TryGetValue(row.Pack.Meta.Name, out var report);
				var detail = CraftCalculatorPopup.Text("Detail", rect, report ?? (row.On ? "" : "off"), 15, TextAlignmentOptions.Left);
				TopLeft(detail.rectTransform, 14, -32, 420, 22);
				detail.color = new Color(0.65f, 0.65f, 0.65f, 1f);
				detail.enableWordWrapping = false;
				detail.overflowMode = TextOverflowModes.Ellipsis;

				var toggle = MakeButton("Toggle", rect, row.On ? "On" : "Off", row.On ? OnColor : OffColor, () => {
					row.On = !row.On;
					Rebuild();
				});
				TopLeft(toggle, 446, -10, 80, 38);

				var up = MakeButton("Up", rect, "Up", ButtonColor, () => Move(index, -1));
				TopLeft(up, 536, -10, 80, 38);
				up.GetComponent<Button>().interactable = i > 0;

				var down = MakeButton("Down", rect, "Down", ButtonColor, () => Move(index, 1));
				TopLeft(down, 624, -10, 80, 38);
				down.GetComponent<Button>().interactable = i < Rows.Count - 1;
			}
		}

		private static void Move(int index, int direction) {
			var target = index + direction;
			if (target < 0 || target >= Rows.Count) return;
			var row = Rows[index];
			Rows.RemoveAt(index);
			Rows.Insert(target, row);
			Rebuild();
		}

		private static string Plain(string text) => (text ?? "").Replace("<", "[").Replace(">", "]");

		private static void Build() {
			_root = new GameObject("IdlePlusTexturePacks");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = Rect("Dim", _root.transform);
			Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.55f);

			var panel = Rect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(760, 640);
			panel.gameObject.AddComponent<Image>().color = PanelColor;

			var title = CraftCalculatorPopup.Text("Title", panel, "Texture packs", 28, TextAlignmentOptions.Left);
			TopLeft(title.rectTransform, 24, -16, 500, 40);
			title.fontStyle = FontStyles.Bold;

			var hint = CraftCalculatorPopup.Text("Hint", panel,
				"Turn packs on or off and put them in order. Where two packs change the same picture, the one higher " +
				"in the list is used. Wallpapers change straight away; restart the game for everything else. " +
				"To add a pack of your own, put its folder or .zip in the texture packs folder.",
				16, TextAlignmentOptions.TopLeft);
			TopLeft(hint.rectTransform, 24, -58, 712, 66);
			hint.enableWordWrapping = true;
			hint.color = new Color(0.7f, 0.7f, 0.7f, 1f);

			_list = Rect("List", panel);
			TopLeft(_list, 24, -130, 712, 440);

			var save = MakeButton("Save", panel, "Save", new Color(0.30f, 0.30f, 0.33f, 1f), Save);
			save.anchorMin = save.anchorMax = save.pivot = new Vector2(1, 0);
			save.anchoredPosition = new Vector2(-24, 20);
			save.sizeDelta = new Vector2(180, 46);

			var open = MakeButton("OpenFolder", panel, "Open folder", ButtonColor, OpenFolder);
			open.anchorMin = open.anchorMax = open.pivot = new Vector2(0, 0);
			open.anchoredPosition = new Vector2(24, 20);
			open.sizeDelta = new Vector2(180, 46);

			var cancel = MakeButton("Cancel", panel, "Cancel", ButtonColor, Hide);
			cancel.anchorMin = cancel.anchorMax = cancel.pivot = new Vector2(1, 0);
			cancel.anchoredPosition = new Vector2(-214, 20);
			cancel.sizeDelta = new Vector2(150, 46);
		}

		private static RectTransform Rect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Stretch(RectTransform rect) {
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = rect.offsetMax = Vector2.zero;
		}

		private static void TopLeft(RectTransform rect, float x, float y, float width, float height) {
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = new Vector2(x, y);
			rect.sizeDelta = new Vector2(width, height);
		}

		private static RectTransform MakeButton(string name, Transform parent, string label, Color color, Action onClick) {
			var rect = Rect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Texture pack window button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 18, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
