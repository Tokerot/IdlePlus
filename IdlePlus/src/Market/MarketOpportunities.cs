using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Databases;
using HarmonyLib;
using IdlePlus.API.Utility.Game;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using PlayerMarket;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Market {

	/// <summary>
	/// A "Market opportunities" button on the player market's front page. It
	/// opens a window listing things worth knowing about the market right now.
	/// The first list: items on sale for less than the game shop pays for them.
	///
	/// Information only. The data comes from the public market API, and the
	/// only thing a row's button does is open the game's own buy offer form
	/// with the values filled in, which the player confirms or cancels.
	/// </summary>
	[HarmonyPatch]
	public static class MarketOpportunities {

		private const string ButtonName = "IdlePlusMarketOpportunitiesButton";
		private const string PricesUrl = "https://query.idleclans.com/api/PlayerMarket/items/prices/latest";

		/// <summary>How many candidates get their full list of offers looked up.</summary>
		private const int MaxDetailed = 30;
		private const int MaxRows = 9;

		private class Opportunity {
			public Item Item;
			public string Name;
			/// <summary>What the game shop pays per unit with the player's upgrades, can be fractional.</summary>
			public double VendorPrice;
			public long BaseValue;
			public long LowestPrice;
			public long LowestVolume;
			/// <summary>All units listed below the vendor price, and the profit from buying them all.</summary>
			public long Units;
			public long Profit;
		}

		private static readonly Color PanelColor = new Color(0.11f, 0.11f, 0.12f, 0.98f);
		private static readonly Color RowColor = new Color(0.17f, 0.17f, 0.19f, 1f);
		private static readonly Color ButtonColor = new Color(0.27f, 0.27f, 0.30f, 1f);
		private static readonly Color DimText = new Color(0.68f, 0.68f, 0.68f, 1f);

		private static readonly HttpClient Http = CreateClient();
		private static readonly Regex EntryPattern = new Regex(
			"\\{[^{}]*?\\}", RegexOptions.Compiled);

		private static GameObject _root;
		private static RectTransform _list;
		private static TextMeshProUGUI _status;
		private static List<Opportunity> _results = new List<Opportunity>();
		private static bool _loading;
		private static int _request;

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-MarketOpportunities");
			return client;
		}

		#region Button on the market page

		[HarmonyPostfix]
		[HarmonyPatch(typeof(PlayerMarketPage), nameof(PlayerMarketPage.OnEnable))]
		private static void PostfixOnEnable(PlayerMarketPage __instance) {
			// Never let our button break the game's own page.
			try { Attach(__instance); }
			catch (Exception e) { IdleLog.Error("Couldn't add the market opportunities button.", e); }
		}

		private static void Attach(PlayerMarketPage page) {
			if (page == null || page._frontPageContainer == null) return;
			var front = page._frontPageContainer.transform;
			var enabled = ModSettings.Features.MarketOpportunities.Value;

			var existing = front.Find(ButtonName);
			if (existing != null) {
				existing.gameObject.SetActive(enabled);
				return;
			}
			if (!enabled) return;

			var search = front.Find("SearchOffersButton") as RectTransform;
			var history = front.Find("TradingHistoryButton") as RectTransform;
			if (search == null) search = front.Find("SearchOffersButton")?.GetComponent<RectTransform>();
			if (history == null) history = front.Find("TradingHistoryButton")?.GetComponent<RectTransform>();
			if (search == null || history == null) {
				IdleLog.Warn("Market opportunities: couldn't find the market page's buttons.");
				return;
			}

			// A copy of the game's own button, so it looks like it belongs there.
			var obj = UnityEngine.Object.Instantiate(search.gameObject, front, false);
			obj.name = ButtonName;
			var rect = obj.GetComponent<RectTransform>();

			// Sit to the left of whichever of the two buttons is furthest left,
			// with the same gap those two have between them.
			var left = search.localPosition.x <= history.localPosition.x ? search : history;
			var right = left == search ? history : search;
			var width = left.rect.width;
			var sameRow = Mathf.Abs(left.localPosition.y - right.localPosition.y) < 5f;
			var gap = sameRow ? Mathf.Abs(right.localPosition.x - left.localPosition.x) - (left.rect.width + right.rect.width) / 2f : 10f;
			if (gap < 0 || gap > 80) gap = 10f;

			rect.anchorMin = left.anchorMin;
			rect.anchorMax = left.anchorMax;
			rect.pivot = left.pivot;
			rect.sizeDelta = left.sizeDelta;
			rect.anchoredPosition = left.anchoredPosition - new Vector2(width + gap, 0);
			rect.localScale = left.localScale;

			var label = obj.GetComponentInChildren<TextMeshProUGUI>(true);
			if (label != null) {
				// The copied label would otherwise be translated back to "Search offers".
				foreach (var localization in obj.GetComponentsInChildren<global::LocalizationText>(true))
					UnityEngine.Object.DestroyImmediate(localization);
				if (CraftCalculatorPopup.Font == null) CraftCalculatorPopup.Font = label.font;
				label.text = "Market opportunities";
				label.enableWordWrapping = false;
				label.fontSizeMax = label.fontSize;
				label.fontSizeMin = 8;
				label.enableAutoSizing = true;
			}

			// Drop the copied button's own action and give it ours.
			var button = obj.GetComponent<Button>();
			button.onClick = new Button.ButtonClickedEvent();
			button.onClick.AddListener((UnityAction)(() => {
				try { Show(); }
				catch (Exception e) { IdleLog.Error("Couldn't open market opportunities.", e); }
			}));

			IdleLog.Info($"Market opportunities button added at {rect.anchoredPosition} " +
			             $"(search {search.anchoredPosition}, history {history.anchoredPosition}, width {width}, gap {gap}).");
		}

		#endregion

		#region Data

		/// <summary>
		/// What the game shop pays for one of this item. Asks the game's own
		/// calculation, so every upgrade that changes shop prices (last
		/// negotiation, prestigious woodworking, clan upgrades...) is included
		/// exactly as the shop applies it. Asked for a batch and divided, since
		/// a percentage bonus on a cheap item only shows up over several units.
		/// </summary>
		private static double VendorPrice(Item item) {
			if (item == null || item.CanNotBeSoldToGameShop || item.BaseValue <= 0) return 0;
			try {
				var batch = (int)Math.Max(1, Math.Min(1000, 1000000000L / item.BaseValue));
				var value = ItemDatabase.GetItemSellValue(item, batch);
				if (value > 0) return (double)value / batch;
			} catch (Exception e) {
				if (!_loggedSellValueError) {
					_loggedSellValueError = true;
					IdleLog.Warn("Couldn't ask the game for shop prices, using base values: " + e.Message);
				}
			}
			return item.BaseValue;
		}

		private static bool _loggedSellValueError;

		private static long Field(string json, string field) {
			var m = Regex.Match(json, "\"" + field + "\"\\s*:\\s*([0-9.eE+-]+)");
			return m.Success ? (long)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
		}

		private static void Refresh() {
			if (_loading) return;
			_loading = true;
			var request = ++_request;
			SetStatus("Checking the market...");

			Task.Run(async () => {
				string json = null, error = null;
				try { json = await Http.GetStringAsync(PricesUrl).ConfigureAwait(false); }
				catch (Exception e) { error = e.InnerException?.Message ?? e.Message; }
				MainThread.Post(() => OnPrices(request, json, error));
			});
		}

		// Step one: every item's lowest sell price, to find the candidates.
		private static void OnPrices(int request, string json, string error) {
			if (request != _request) return;
			if (json == null) {
				_loading = false;
				SetStatus("Couldn't read the market prices: " + error);
				return;
			}

			var candidates = new List<Opportunity>();
			foreach (Match m in EntryPattern.Matches(json)) {
				var entry = m.Value;
				var id = (int)Field(entry, "itemId");
				var price = Field(entry, "lowestSellPrice");
				var volume = Field(entry, "lowestPriceVolume");
				if (price <= 0 || volume <= 0 || id == ItemDatabase.GOLD_ITEM_ID) continue;
				if (!ItemDatabase.ItemList.TryGetValue(id, out var item) || item == null) continue;
				var vendor = VendorPrice(item);
				if (vendor <= 0 || price >= vendor) continue;
				candidates.Add(new Opportunity {
					Item = item, Name = ItemName(item), VendorPrice = vendor, BaseValue = item.BaseValue,
					LowestPrice = price, LowestVolume = volume,
					Units = volume, Profit = (long)Math.Floor((vendor - price) * volume)
				});
			}

			candidates.Sort((a, b) => b.Profit.CompareTo(a.Profit));
			if (candidates.Count == 0) {
				_loading = false;
				_results = candidates;
				Rebuild(null);
				return;
			}

			// Step two: the full list of offers for the best candidates, since more
			// than the cheapest listing may be below the vendor price.
			var detailed = candidates.Count > MaxDetailed ? candidates.GetRange(0, MaxDetailed) : candidates;
			MarketDepth.Fetch(detailed.ConvertAll(o => o.Item.ItemId), (infos, depthError) => {
				if (request != _request) return;
				_loading = false;
				var checkedResults = new List<Opportunity>();
				foreach (var o in candidates) {
					if (infos.TryGetValue(o.Item.ItemId, out var info) && info != null) {
						// The detailed data is newer: the cheap listing may be gone by now.
						long units = 0, profit = 0;
						foreach (var level in info.SellLevels) {
							if (level.Price >= o.VendorPrice) break;
							units += level.Volume;
							profit += (long)Math.Floor((o.VendorPrice - level.Price) * level.Volume);
						}
						if (units == 0) continue;
						o.LowestPrice = info.SellLevels[0].Price;
						o.LowestVolume = info.SellLevels[0].Volume;
						o.Units = units;
						o.Profit = profit;
					}
					checkedResults.Add(o);
				}
				checkedResults.Sort((a, b) => b.Profit.CompareTo(a.Profit));
				_results = checkedResults;
				Rebuild(depthError);
			});
		}

		private static string ItemName(Item item) {
			try {
				var name = item.GetLocalizedName(false, false);
				if (!string.IsNullOrEmpty(name)) return name;
			} catch (Exception) { /* fall back to the internal name */ }
			return item.Name;
		}

		private static string Price(double value) =>
			Math.Abs(value - Math.Round(value)) < 0.005 ? Num((long)Math.Round(value)) : value.ToString("N1", CultureInfo.InvariantCulture);

		private static string Num(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

		#endregion

		#region Window

		public static void Show() {
			if (_root == null) Build();
			_root.SetActive(true);
			_root.transform.SetAsLastSibling();
			Refresh();
		}

		private static void Hide() {
			_request++;
			_loading = false;
			if (_root != null) _root.SetActive(false);
		}

		private static void SetStatus(string text) {
			if (_status != null) _status.text = text;
		}

		private static void Rebuild(string error) {
			for (var i = _list.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(_list.GetChild(i).gameObject);

			var boosted = _results.Exists(o => o.VendorPrice > o.BaseValue + 1e-6);
			var note = boosted ? " Vendor prices include your upgrades." : "";
			foreach (var o in _results)
				IdleLog.Info($"Market opportunity: {o.Name} listed {o.LowestPrice}, base value {o.BaseValue}, shop pays {o.VendorPrice:0.###}.");
			if (_results.Count == 0) {
				SetStatus("Nothing is listed below its vendor price right now." + note);
				return;
			}

			long total = 0;
			foreach (var o in _results) total += o.Profit;
			SetStatus($"{_results.Count} item(s) listed below vendor price, {Num(total)} gold in total." + note +
			          (_results.Count > MaxRows ? $" Showing the best {MaxRows}." : "") +
			          (error != null ? " Some offers couldn't be checked." : ""));

			const float height = 62, gap = 6;
			for (var i = 0; i < _results.Count && i < MaxRows; i++) {
				var o = _results[i];
				var rect = Rect("Row" + i, _list);
				TopLeft(rect, 0, -i * (height + gap), 852, height);
				rect.gameObject.AddComponent<Image>().color = RowColor;

				var name = CraftCalculatorPopup.Text("Name", rect, o.Name, 20, TextAlignmentOptions.Left);
				TopLeft(name.rectTransform, 14, -5, 400, 28);
				name.enableWordWrapping = false;
				name.overflowMode = TextOverflowModes.Ellipsis;

				var prices = CraftCalculatorPopup.Text("Prices", rect,
					$"Listed at {Num(o.LowestPrice)} ({Num(o.LowestVolume)} at that price)  -  vendor pays {Price(o.VendorPrice)}",
					15, TextAlignmentOptions.Left);
				TopLeft(prices.rectTransform, 14, -33, 560, 24);
				prices.color = DimText;
				prices.enableWordWrapping = false;
				prices.overflowMode = TextOverflowModes.Ellipsis;

				var profit = CraftCalculatorPopup.Text("Profit", rect,
					$"<color=#7fd08a>+{Num(o.Profit)}</color>\n<size=70%><color=#a0a0a0>{Num(o.Units)} below vendor</color></size>",
					19, TextAlignmentOptions.Right);
				TopLeft(profit.rectTransform, 420, -6, 270, 52);

				// Fill in the game's buy offer form: the cheapest listing's price and amount.
				var buy = MakeButton("Buy", rect, "Buy order", ButtonColor, () => {
					Hide();
					MarketActions.OpenBuyOffer(o.Item, o.LowestVolume, o.LowestPrice);
				});
				TopLeft(buy, 704, -12, 136, 38);
			}
		}

		private static void Build() {
			_root = new GameObject("IdlePlusMarketOpportunities");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30005;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = Rect("Dim", _root.transform);
			dim.anchorMin = Vector2.zero;
			dim.anchorMax = Vector2.one;
			dim.offsetMin = dim.offsetMax = Vector2.zero;
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.55f);

			var panel = Rect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(900, 840);
			panel.gameObject.AddComponent<Image>().color = PanelColor;

			var title = CraftCalculatorPopup.Text("Title", panel, "Market opportunities", 28, TextAlignmentOptions.Left);
			TopLeft(title.rectTransform, 24, -16, 600, 40);
			title.fontStyle = FontStyles.Bold;

			var section = CraftCalculatorPopup.Text("Section", panel, "Listed below vendor price", 21, TextAlignmentOptions.Left);
			TopLeft(section.rectTransform, 24, -62, 600, 30);

			var hint = CraftCalculatorPopup.Text("Hint", panel,
				"Items on sale for less than the game shop pays for them. Listings can be gone by the time you get " +
				"there, and prices are a minute or so old. \"Buy order\" opens the buy offer form filled in with the " +
				"cheapest listing; nothing is bought until you confirm it yourself.",
				15, TextAlignmentOptions.TopLeft);
			TopLeft(hint.rectTransform, 24, -94, 852, 64);
			hint.enableWordWrapping = true;
			hint.color = DimText;

			_status = CraftCalculatorPopup.Text("Status", panel, "", 17, TextAlignmentOptions.TopLeft);
			TopLeft(_status.rectTransform, 24, -162, 852, 44);
			_status.enableWordWrapping = true;

			_list = Rect("List", panel);
			TopLeft(_list, 24, -212, 852, 610);

			var close = MakeButton("Close", panel, "Close", ButtonColor, Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0);
			close.anchoredPosition = new Vector2(-24, 18);
			close.sizeDelta = new Vector2(150, 44);

			var refresh = MakeButton("Refresh", panel, "Refresh", ButtonColor, Refresh);
			refresh.anchorMin = refresh.anchorMax = refresh.pivot = new Vector2(1, 0);
			refresh.anchoredPosition = new Vector2(-184, 18);
			refresh.sizeDelta = new Vector2(150, 44);
		}

		private static RectTransform Rect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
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
				catch (Exception e) { IdleLog.Error($"Market opportunities button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 18, TextAlignmentOptions.Center);
			text.rectTransform.anchorMin = Vector2.zero;
			text.rectTransform.anchorMax = Vector2.one;
			text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
			return rect;
		}

		#endregion
	}
}
