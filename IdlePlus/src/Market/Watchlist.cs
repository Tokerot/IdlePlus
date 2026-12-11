using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Databases;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.IdleClansAPI;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using IdlePlus.Webhooks;
using Player;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Market {

	/// <summary>
	/// Items the player keeps an eye on. Each has a line below which the cheapest
	/// sell offer is worth hearing about, a line above which the best buy offer
	/// is, or both. A notice is shown once each time a price crosses its line.
	/// The prices are the ones the mod already fetches from the game's public
	/// price service every minute; nothing is bought or sold.
	/// </summary>
	public static class Watchlist {

		private class Entry {
			public int ItemId;
			public long Below, Above;        // 0: no line
			public bool ToldBelow, ToldAbove; // already said, until the price goes back
		}

		private const int MaxRows = 12;
		private static readonly List<Entry> Entries = new List<Entry>();
		private static string _for;
		private static float _next;
		private static bool _told;

		private static GameObject _toast, _root;
		private static TextMeshProUGUI _toastText, _empty;
		private static float _toastUntil;
		private static readonly List<string> ToastLines = new List<string>();
		private static readonly List<RectTransform> Rows = new List<RectTransform>();
		private static readonly List<TextMeshProUGUI> RowTexts = new List<TextMeshProUGUI>();

		public static int Count => Entries.Count;

		private static Entry Find(int itemId) {
			foreach (var entry in Entries) if (entry.ItemId == itemId) return entry;
			return null;
		}

		/// <summary>What is being watched for on an item, in words.</summary>
		public static string Describe(int itemId) {
			var entry = Find(itemId);
			if (entry == null) return "No alert set.";
			var text = new StringBuilder("Alert when ");
			if (entry.Below > 0) text.Append("it sells for ").Append(entry.Below.ToString("N0", CultureInfo.InvariantCulture)).Append(" or less");
			if (entry.Below > 0 && entry.Above > 0) text.Append(", or ");
			if (entry.Above > 0) text.Append("buy offers reach ").Append(entry.Above.ToString("N0", CultureInfo.InvariantCulture));
			return text.Append('.').ToString();
		}

		/// <summary>
		/// Sets the lines for an item from what was typed: "below 25", "above 40", both, or
		/// the signs &lt; and &gt;. Returns what to tell the player.
		/// </summary>
		public static string Set(Item item, string typed) {
			if (item == null || _for == null) return "Log in first.";
			long below = 0, above = 0;
			var words = (typed ?? "").ToLowerInvariant().Replace("<", " below ").Replace(">", " above ").Replace(",", "")
				.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			for (var i = 0; i + 1 < words.Length; i++) {
				if (!TryAmount(words[i + 1], out var amount)) continue;
				if (words[i] == "below" || words[i] == "under") below = amount;
				else if (words[i] == "above" || words[i] == "over") above = amount;
			}
			if (below <= 0 && above <= 0) return "Type a line such as: below 25   or: above 40";
			var entry = Find(item.ItemId);
			if (entry == null) Entries.Add(entry = new Entry { ItemId = item.ItemId });
			if (below > 0) { entry.Below = below; entry.ToldBelow = false; }
			if (above > 0) { entry.Above = above; entry.ToldAbove = false; }
			Save();
			_next = 0;
			Refresh();
			return Describe(item.ItemId);
		}

		private static bool TryAmount(string word, out long amount) {
			amount = 0;
			double scale = 1;
			if (word.EndsWith("k")) { scale = 1e3; word = word.Substring(0, word.Length - 1); }
			else if (word.EndsWith("m")) { scale = 1e6; word = word.Substring(0, word.Length - 1); }
			else if (word.EndsWith("b")) { scale = 1e9; word = word.Substring(0, word.Length - 1); }
			if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0) return false;
			amount = (long)Math.Round(value * scale);
			return amount > 0;
		}

		public static void Clear(int itemId) {
			var entry = Find(itemId);
			if (entry == null) return;
			Entries.Remove(entry);
			Save();
			Refresh();
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				var data = PlayerData.Instance;
				var name = data != null ? data.Username : null;
				if (string.IsNullOrEmpty(name)) {
					_for = null;
					if (_toast != null && _toast.activeSelf) _toast.SetActive(false);
					if (_root != null && _root.activeSelf) _root.SetActive(false);
					return;
				}
				if (name != _for) Load(name);
				if (_root != null && _root.activeSelf && Input.GetKeyDown(KeyCode.Escape)) _root.SetActive(false);
				if (_toast != null && _toast.activeSelf && Time.unscaledTime > _toastUntil) { _toast.SetActive(false); ToastLines.Clear(); }
				if (Time.unscaledTime < _next) return;
				_next = Time.unscaledTime + 20f;
				if (Entries.Count == 0 || !ModSettings.Features.PriceChart.Value) return;

				var changed = false;
				foreach (var entry in Entries) {
					if (!OldIdleAPI.MarketPrices.TryGetValue(entry.ItemId, out var price) || price == null) continue;
					var item = BossDrops.ItemName(entry.ItemId);
					if (entry.Below > 0) {
						var hit = price.LowestSellPrice > 0 && price.LowestSellPrice <= entry.Below;
						if (hit && !entry.ToldBelow)
							Say(item + " is selling for " + price.LowestSellPrice.ToString("N0", CultureInfo.InvariantCulture) +
							    " (your line: " + entry.Below.ToString("N0", CultureInfo.InvariantCulture) + " or less)");
						if (hit != entry.ToldBelow) { entry.ToldBelow = hit; changed = true; }
					}
					if (entry.Above > 0) {
						var hit = price.HighestBuyPrice >= entry.Above;
						if (hit && !entry.ToldAbove)
							Say("Buy offers for " + item + " reach " + price.HighestBuyPrice.ToString("N0", CultureInfo.InvariantCulture) +
							    " (your line: " + entry.Above.ToString("N0", CultureInfo.InvariantCulture) + " or more)");
						if (hit != entry.ToldAbove) { entry.ToldAbove = hit; changed = true; }
					}
				}
				if (changed) Save();
				if (_root != null && _root.activeSelf) Refresh();
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Price watchlist failed.", e);
			}
		}

		#region Notice

		private static void Say(string line) {
			IdleLog.Info("Price watchlist: " + line + ".");
			global::IdlePlus.Patches.UI.NoticeHistory.Add("Price alert", line);
			if (_toast == null) BuildToast();
			ToastLines.Add(line);
			while (ToastLines.Count > 5) ToastLines.RemoveAt(0);
			_toastText.text = "<b>Price alert</b>\n" + string.Join("\n", ToastLines);
			var rect = _toast.transform.Find("Panel").GetComponent<RectTransform>();
			rect.sizeDelta = new Vector2(720, 50 + ToastLines.Count * 26);
			_toast.SetActive(true);
			_toastUntil = Time.unscaledTime + 20f;
		}

		private static void BuildToast() {
			_toast = new GameObject("IdlePlusPriceAlert");
			Object.DontDestroyOnLoad(_toast);
			var canvas = _toast.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30040;
			var scaler = _toast.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_toast.AddComponent<GraphicRaycaster>();
			var panel = LoadoutWindow.NewRect("Panel", _toast.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 1f);
			panel.anchoredPosition = new Vector2(0, -150);
			panel.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.10f, 0.14f, 0.97f);
			var button = panel.gameObject.AddComponent<Button>();
			button.transition = Selectable.Transition.None;
			button.onClick.AddListener((UnityAction)(() => { _toast.SetActive(false); ToastLines.Clear(); Show(); }));
			_toastText = CraftCalculatorPopup.Text("Text", panel, "", 18, TextAlignmentOptions.TopLeft);
			LoadoutWindow.Stretch(_toastText.rectTransform, 16, 10, 16, 10);
			_toastText.richText = true;
			_toastText.enableWordWrapping = false;
			_toastText.overflowMode = TextOverflowModes.Ellipsis;
			_toastText.raycastTarget = false;
			global::IdlePlus.Unity.PopupStyle.Register(_toast);
		}

		#endregion

		#region The list

		public static void Show() {
			try {
				if (_for == null) return;
				if (_root == null) Build();
				_root.SetActive(true);
				Refresh();
			} catch (Exception e) { IdleLog.Error("Price watchlist: could not open.", e); }
		}

		private static void Refresh() {
			if (_root == null) return;
			for (var i = 0; i < Rows.Count; i++) {
				var on = i < Entries.Count;
				Rows[i].gameObject.SetActive(on);
				if (!on) continue;
				var entry = Entries[i];
				OldIdleAPI.MarketPrices.TryGetValue(entry.ItemId, out var price);
				var lines = (entry.Below > 0 ? "below " + entry.Below.ToString("N0", CultureInfo.InvariantCulture) : "") +
				            (entry.Below > 0 && entry.Above > 0 ? ", " : "") +
				            (entry.Above > 0 ? "above " + entry.Above.ToString("N0", CultureInfo.InvariantCulture) : "");
				var hit = entry.ToldBelow || entry.ToldAbove;
				RowTexts[i].text = (hit ? "<color=#7CE08A>" : "") + BossDrops.ItemName(entry.ItemId) + (hit ? "</color>" : "") +
				                   "<pos=34%><color=#FFD060>" + lines + "</color>" +
				                   "<pos=62%><color=#B8BECC>" + (price != null
					                   ? "sells " + (price.LowestSellPrice > 0 ? price.LowestSellPrice.ToString("N0", CultureInfo.InvariantCulture) : "-") +
					                     ", buys " + (price.HighestBuyPrice > 0 ? price.HighestBuyPrice.ToString("N0", CultureInfo.InvariantCulture) : "-")
					                   : "no price yet") + "</color>";
			}
			_empty.gameObject.SetActive(Entries.Count == 0);
		}

		private static void Build() {
			_root = new GameObject("IdlePlusWatchlist");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = LoadoutWindow.NewRect("Dim", _root.transform);
			LoadoutWindow.Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)(() => _root.SetActive(false)));

			const float width = 980f, height = 640f;
			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(width, height);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			var title = CraftCalculatorPopup.Text("Title", header, "Price watchlist", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			var close = LoadoutWindow.MakeButton("Close", header, "X", () => _root.SetActive(false));
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			Rows.Clear(); RowTexts.Clear();
			for (var i = 0; i < MaxRows; i++) {
				var slot = i;
				var row = LoadoutWindow.NewRect("Row" + i, panel);
				LoadoutWindow.TopLeft(row, 20, -70 - i * 40, width - 40, 36);
				row.gameObject.AddComponent<Image>().color = new Color(0.14f, 0.16f, 0.21f, 1f);
				var text = CraftCalculatorPopup.Text("Text", row, "", 17, TextAlignmentOptions.Left);
				LoadoutWindow.Stretch(text.rectTransform, 12, 0, 170, 0);
				text.richText = true;
				text.enableWordWrapping = false;
				text.overflowMode = TextOverflowModes.Ellipsis;
				var chart = LoadoutWindow.MakeButton("Chart", row, "Chart", () => {
					if (slot >= Entries.Count) return;
					var item = ItemDatabase.ItemList.TryGetValue(Entries[slot].ItemId, out var found) ? found : null;
					_root.SetActive(false);
					PriceChart.Show(item);
				});
				chart.anchorMin = chart.anchorMax = chart.pivot = new Vector2(1, 0.5f);
				chart.anchoredPosition = new Vector2(-52, 0);
				chart.sizeDelta = new Vector2(100, 28);
				chart.GetComponentInChildren<TextMeshProUGUI>(true).fontSize = 16;
				var remove = LoadoutWindow.MakeButton("Remove", row, "x", () => { if (slot < Entries.Count) Clear(Entries[slot].ItemId); });
				remove.anchorMin = remove.anchorMax = remove.pivot = new Vector2(1, 0.5f);
				remove.anchoredPosition = new Vector2(-10, 0);
				remove.sizeDelta = new Vector2(34, 28);
				Rows.Add(row); RowTexts.Add(text);
			}

			_empty = CraftCalculatorPopup.Text("Empty", panel,
				"Nothing is being watched. Middle click an item, pick Price history, and type a line there such as \"below 25\" or \"above 40\".",
				18, TextAlignmentOptions.Top);
			LoadoutWindow.TopLeft(_empty.rectTransform, 40, -110, width - 80, 80);
			_empty.enableWordWrapping = true;

			var note = CraftCalculatorPopup.Text("Note", panel,
				"\"Below\" looks at the cheapest sell offer, \"above\" at the best buy offer. A name turns green while its line is crossed; you are told once each time. Prices are refreshed every minute from the game's public price service.",
				14, TextAlignmentOptions.BottomLeft);
			note.rectTransform.anchorMin = new Vector2(0, 0); note.rectTransform.anchorMax = new Vector2(1, 0);
			note.rectTransform.pivot = new Vector2(0.5f, 0);
			note.rectTransform.anchoredPosition = new Vector2(0, 12);
			note.rectTransform.sizeDelta = new Vector2(-48, 40);
			note.enableWordWrapping = true;
			note.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		#endregion

		#region File

		private static string FileFor(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "watch-" + safe + ".txt");
		}

		private static void Load(string name) {
			_for = name;
			Entries.Clear();
			try {
				var file = FileFor(name);
				if (!File.Exists(file)) return;
				foreach (var line in File.ReadAllLines(file)) {
					var parts = line.Split('\t');
					if (parts.Length < 5 || !int.TryParse(parts[0], out var id)) continue;
					long.TryParse(parts[1], out var below);
					long.TryParse(parts[2], out var above);
					Entries.Add(new Entry { ItemId = id, Below = below, Above = above, ToldBelow = parts[3] == "1", ToldAbove = parts[4] == "1" });
				}
			} catch (Exception e) { IdleLog.Error("Price watchlist: the saved list could not be read.", e); }
		}

		private static void Save() {
			if (_for == null) return;
			try {
				var text = new StringBuilder();
				foreach (var entry in Entries)
					text.Append(entry.ItemId).Append('\t').Append(entry.Below).Append('\t').Append(entry.Above).Append('\t')
						.Append(entry.ToldBelow ? '1' : '0').Append('\t').Append(entry.ToldAbove ? '1' : '0').Append('\n');
				File.WriteAllText(FileFor(_for), text.ToString());
			} catch (Exception e) { IdleLog.Error("Price watchlist: the list could not be saved.", e); }
		}

		#endregion
	}
}
