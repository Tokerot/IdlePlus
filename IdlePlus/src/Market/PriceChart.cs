using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Databases;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using IdlePlus.Webhooks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Market {

	/// <summary>
	/// A window with an item's price history on the player market, from the
	/// game's public price service: the lowest, average and highest price and
	/// the amount traded, over a day, a week, a month or a year. Only the
	/// item's number is sent.
	/// </summary>
	public static class PriceChart {

		private const string Url = "https://query.idleclans.com/api/PlayerMarket/items/prices/history/";
		private const float PanelWidth = 1040f, PanelHeight = 750f;
		private const int Wide = 992, High = 420, Left = 74, Right = 14, Top = 14, Bars = 70, Gap = 16;
		private static readonly string[] Periods = { "1d", "7d", "30d", "1y" };
		private static readonly string[] PeriodNames = { "1 day", "7 days", "30 days", "1 year" };

		private class Point { public DateTime At; public double Low, High, Average, Volume; public bool Now; }

		private static readonly HttpClient Http = CreateClient();
		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-mod");
			return client;
		}

		private static readonly Regex Row = new Regex(
			"\"timestamp\":\"([^\"]+)\",\"lowesSellPrice\":([\\d.]+),\"highestSellPrice\":([\\d.]+),\"averagePrice\":([\\d.]+),\"tradeVolume\":([\\d.eE+]+)",
			RegexOptions.Compiled);

		private static GameObject _root;
		private static TextMeshProUGUI _title, _summary, _tipText, _alert;
		private static TMP_InputField _alertInput;
		private static readonly List<TextMeshProUGUI> PriceLabels = new List<TextMeshProUGUI>(), DateLabels = new List<TextMeshProUGUI>();
		private static RectTransform _frame, _cursor, _tip, _dotHigh, _dotAverage, _dotLow;
		// What is on the picture now, for the pointer to read from.
		private static List<Point> _shown;
		private static double _floor, _roof;
		private static RawImage _picture;
		private static Texture2D _texture;
		private static readonly List<TextMeshProUGUI> PeriodLabels = new List<TextMeshProUGUI>();
		private static Item _item;
		private static int _period = 1, _request;
		private static bool _told;

		private static readonly object Lock = new object();
		private static List<Point> _arrived;
		private static string _arrivedError;
		private static int _arrivedFor = -1;

		public static bool IsOpen => _root != null && _root.activeSelf;

		public static void Show(Item item) {
			try {
				if (item == null || !ModSettings.Features.PriceChart.Value) return;
				if (_root == null) Build();
				_item = item;
				_root.SetActive(true);
				_title.text = "Price history - " + BossDrops.ItemName(item.ItemId);
				_alert.text = Watchlist.Describe(item.ItemId);
				_alertInput.text = "";
				Load();
			} catch (Exception e) { IdleLog.Error("Price history: could not open.", e); }
		}

		public static void Hide() { if (_root != null) _root.SetActive(false); }

		private static void Load() {
			for (var i = 0; i < PeriodLabels.Count; i++) PeriodLabels[i].fontStyle = i == _period ? FontStyles.Bold | FontStyles.Underline : FontStyles.Normal;
			_summary.text = "Fetching prices...";
			foreach (var label in PriceLabels) label.text = "";
			foreach (var label in DateLabels) label.text = "";
			Paint(null);
			if (_item.CanNotBeTraded) { _summary.text = "This item can't be traded, so it has no market prices."; _request++; return; }
			var request = ++_request;
			var url = Url + _item.ItemId.ToString(CultureInfo.InvariantCulture) + "?period=" + Periods[_period];
			Task.Run(async () => {
				List<Point> points = null;
				string error = null;
				try {
					var json = await Http.GetStringAsync(url).ConfigureAwait(false);
					points = new List<Point>();
					foreach (Match match in Row.Matches(json)) {
						if (!DateTime.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture,
							    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) continue;
						points.Add(new Point {
							At = at,
							Low = Number(match.Groups[2].Value), High = Number(match.Groups[3].Value),
							Average = Number(match.Groups[4].Value), Volume = Number(match.Groups[5].Value)
						});
					}
					points.Sort((a, b) => a.At.CompareTo(b.At));
				} catch (Exception e) { error = "The price service could not be reached: " + e.Message; }
				lock (Lock) { _arrived = points; _arrivedError = error; _arrivedFor = request; }
			});
		}

		private static double Number(string text) =>
			double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				if (!IsOpen) return;
				if (Input.GetKeyDown(KeyCode.Escape) && !_alertInput.isFocused) { Hide(); return; }
				List<Point> points;
				string error;
				var arrived = false;
				lock (Lock) {
					points = _arrived; error = _arrivedError;
					if (_arrivedFor == _request) { arrived = true; _arrivedFor = -1; }
				}
				if (arrived) {
					if (error != null) _summary.text = error;
					else if (points == null || points.Count == 0) _summary.text = "No trades of this item were recorded in this period.";
					else { AddNow(points); Paint(points); }
				}
				Hover();
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Price history failed.", e);
			}
		}

		// The last point on the chart is the market as it stands: the best buy offer, the cheapest
		// sell offer, and the middle of the two.
		private static void AddNow(List<Point> points) {
			if (_item == null || points.Count == 0 || points[points.Count - 1].Now) return;
			if (!global::IdlePlus.IdleClansAPI.OldIdleAPI.MarketPrices.TryGetValue(_item.ItemId, out var price) || price == null) return;
			double buy = price.HighestBuyPrice, sell = price.LowestSellPrice;
			if (buy <= 0 && sell <= 0) return;
			if (buy <= 0) buy = sell;
			if (sell <= 0) sell = buy;
			points.Add(new Point { At = DateTime.UtcNow, Low = Math.Min(buy, sell), High = Math.Max(buy, sell), Average = (buy + sell) / 2, Now = true });
		}

		private static string When(DateTime at) => at.ToLocalTime().ToString(_period <= 1 ? "MMM d, " + global::IdlePlus.Utilities.Clock.Hm : "MMM d yyyy", CultureInfo.InvariantCulture);

		private static int PlotBottom => Bars + Gap;
		private static int PlotTop => High - Top;
		private static int X(int index) => _shown == null || _shown.Count <= 1 ? (Left + Wide - Right) / 2 : Left + (int)((long)(Wide - Right - Left - 2) * index / (_shown.Count - 1));
		private static int Y(double price) => PlotBottom + (int)((PlotTop - PlotBottom - 2) * (price - _floor) / Math.Max(1e-9, _roof - _floor));

		// A place on the picture, as a position inside its frame (whose corner is the top left).
		private static Vector2 At(float x, float y) => new Vector2(x, y - High);

		// Under the pointer: a line down the chart, a dot on each of the three prices, and a small
		// box with that moment's figures.
		private static void Hover() {
			var on = false;
			var index = 0;
			if (_shown != null && _shown.Count > 0 && _frame != null &&
			    RectTransformUtility.ScreenPointToLocalPointInRectangle(_frame, Input.mousePosition, null, out var local)) {
				var x = local.x;
				var y = local.y + High;
				if (x >= Left - 6 && x <= Wide - Right + 6 && y >= 0 && y <= High) {
					on = true;
					var best = float.MaxValue;
					for (var i = 0; i < _shown.Count; i++) {
						var away = Mathf.Abs(X(i) - x);
						if (away < best) { best = away; index = i; }
					}
				}
			}
			if (_cursor.gameObject.activeSelf != on) {
				_cursor.gameObject.SetActive(on); _tip.gameObject.SetActive(on);
				_dotHigh.gameObject.SetActive(on); _dotAverage.gameObject.SetActive(on); _dotLow.gameObject.SetActive(on);
			}
			if (!on) return;
			var point = _shown[index];
			var at = X(index);
			_cursor.anchoredPosition = At(at, High);
			_dotHigh.anchoredPosition = At(at, Y(point.High));
			_dotAverage.anchoredPosition = At(at, Y(point.Average));
			_dotLow.anchoredPosition = At(at, Y(point.Low));
			var right = at < Wide - 250;
			_tip.pivot = new Vector2(right ? 0 : 1, 1);
			_tip.anchoredPosition = At(at + (right ? 16 : -16), High - 10);
			if (point.Now) {
				_tipText.text = "<b>Now</b>\n" +
				                "<color=#9CC3FF>Sell offer</color><pos=52%>" + Gold(point.High) + "\n" +
				                "<color=#FFD060>Middle</color><pos=52%>" + Gold(point.Average) + "\n" +
				                "<color=#6C9BE0>Buy offer</color><pos=52%>" + Gold(point.Low) + "\n" +
				                "<color=#9AA3B2>cheapest sell, best buy</color>";
				return;
			}
			_tipText.text = "<b>" + When(point.At) + "</b>\n" +
			                "<color=#9CC3FF>High</color><pos=42%>" + Gold(point.High) + "\n" +
			                "<color=#FFD060>Avg</color><pos=42%>" + Gold(point.Average) + "\n" +
			                "<color=#6C9BE0>Low</color><pos=42%>" + Gold(point.Low) + "\n" +
			                "<color=#5FB58A>Traded</color><pos=42%>" + Gold(point.Volume);
		}

		private static string Gold(double value) {
			if (value >= 1e9) return (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B";
			if (value >= 1e6) return (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
			if (value >= 1e4) return (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K";
			return value.ToString("N0", CultureInfo.InvariantCulture);
		}

		#region Drawing

		private static Color32[] _pixels;
		private static readonly Color32 Back = new Color32(18, 21, 28, 255), Grid = new Color32(40, 46, 58, 255),
			Band = new Color32(40, 60, 96, 255), Edge = new Color32(108, 155, 224, 255), Line = new Color32(255, 208, 96, 255), Bar = new Color32(70, 130, 100, 255);

		private static void Dot(int x, int y, Color32 colour) {
			if (x < 0 || y < 0 || x >= Wide || y >= High) return;
			_pixels[y * Wide + x] = colour;
		}

		private static void Stroke(int x0, int y0, int x1, int y1, Color32 colour) {
			var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
			for (var i = 0; i <= steps; i++) {
				var x = steps == 0 ? x0 : x0 + (x1 - x0) * i / steps;
				var y = steps == 0 ? y0 : y0 + (y1 - y0) * i / steps;
				Dot(x, y, colour); Dot(x, y + 1, colour); Dot(x + 1, y, colour); Dot(x + 1, y + 1, colour);
			}
		}

		// The picture: a band from the lowest to the highest price, the average as a line over it,
		// and the amount traded as bars underneath. Row 0 of the picture is its bottom.
		private static void Paint(List<Point> points) {
			if (_pixels == null) _pixels = new Color32[Wide * High];
			for (var i = 0; i < _pixels.Length; i++) _pixels[i] = Back;
			_shown = points;

			if (points != null && points.Count > 0) {
				double low = double.MaxValue, high = 0, most = 0, traded = 0, weighted = 0; double soldLow = double.MaxValue, soldHigh = 0;
				foreach (var point in points) {
					if (point.Low > 0) low = Math.Min(low, point.Low);
					high = Math.Max(high, Math.Max(point.High, point.Average));
					most = Math.Max(most, point.Volume); if (!point.Now) { if (point.Low > 0) soldLow = Math.Min(soldLow, point.Low); soldHigh = Math.Max(soldHigh, point.High); }
					traded += point.Volume;
					weighted += point.Average * point.Volume;
				}
				if (low == double.MaxValue) low = 0;
				if (high <= low) high = low + 1;
				var span = high - low;
				var floor = Math.Max(0, low - span * 0.05);
				var roof = high + span * 0.05;
				_floor = floor; _roof = roof;

				int plotBottom = Bars + Gap, plotTop = High - Top, plotLeft = Left, plotRight = Wide - Right;
				for (var line = 0; line <= 4; line++) {
					var y = plotBottom + (plotTop - plotBottom) * line / 4;
					for (var x = plotLeft; x < plotRight; x++) Dot(x, y, Grid);
				}

				// The band, column by column between neighbouring points.
				for (var i = 0; i < points.Count - 1; i++) {
					int x0 = X(i), x1 = X(i + 1);
					for (var x = x0; x <= x1; x++) {
						var part = x1 == x0 ? 0 : (double)(x - x0) / (x1 - x0);
						var bottom = Y(points[i].Low + (points[i + 1].Low - points[i].Low) * part);
						var top = Y(points[i].High + (points[i + 1].High - points[i].High) * part);
						for (var y = bottom; y <= top; y++) Dot(x, y, Band);
					}
				}
				for (var i = 0; i < points.Count - 1; i++) {
					Stroke(X(i), Y(points[i].High), X(i + 1), Y(points[i + 1].High), Edge);
					Stroke(X(i), Y(points[i].Low), X(i + 1), Y(points[i + 1].Low), Edge);
				}
				for (var i = 0; i < points.Count - 1; i++) Stroke(X(i), Y(points[i].Average), X(i + 1), Y(points[i + 1].Average), Line);
				if (points.Count == 1) Stroke(X(0) - 3, Y(points[0].Average), X(0) + 3, Y(points[0].Average), Line);

				// The amount traded.
				var width = Math.Max(2, Math.Min(14, (plotRight - plotLeft) / Math.Max(1, points.Count) - 2));
				for (var i = 0; i < points.Count; i++) {
					var tall = most > 0 ? (int)(Bars * points[i].Volume / most) : 0;
					var x0 = Mathf.Clamp(X(i) - width / 2, plotLeft, plotRight - width);
					for (var x = x0; x < x0 + width; x++) for (var y = 0; y < tall; y++) Dot(x, y, Bar);
				}

				var last = points[points.Count - 1];
				// A price beside each line across the chart, and five moments along the bottom.
				for (var line = 0; line <= 4; line++) {
					var label = PriceLabels[line];
					label.text = Gold(floor + (roof - floor) * line / 4);
					label.rectTransform.anchoredPosition = At(Left - 8, plotBottom + (plotTop - plotBottom) * line / 4);
				}
				for (var mark = 0; mark <= 4; mark++) {
					var label = DateLabels[mark];
					var index = (int)Math.Round((points.Count - 1) * mark / 4.0);
					label.text = points.Count == 1 && mark != 2 ? "" : points[index].Now ? "Now" : When(points[index].At);
					label.rectTransform.pivot = new Vector2(mark == 0 ? 0 : mark == 4 ? 1 : 0.5f, 1);
					label.rectTransform.anchoredPosition = At(mark == 0 ? Left : mark == 4 ? Wide - Right : X(index), -4);
				}
				_summary.text =
					"<color=#FFD060>Average</color> " + Gold(traded > 0 ? weighted / traded : last.Average) +
					"   <color=#6C9BE0>Lowest</color> " + Gold(soldLow == double.MaxValue ? low : soldLow) + "   <color=#6C9BE0>Highest</color> " + Gold(soldHigh > 0 ? soldHigh : high) +
					"   <color=#5FB58A>Traded</color> " + Gold(traded) +
					(last.Now
						? "   <color=#9AA3B2>Now: buy offer " + Gold(last.Low) + ", sell offer " + Gold(last.High) + ", middle " + Gold(last.Average) + "</color>"
						: "   <color=#9AA3B2>Latest: " + Gold(last.Average) + " average, " + Gold(last.Low) + " to " + Gold(last.High) + "</color>");
			}

			_texture.SetPixels32(_pixels);
			_texture.Apply(false);
		}

		#endregion

		private static void Build() {
			_root = new GameObject("IdlePlusPriceChart");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30015;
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
			dimButton.onClick.AddListener((UnityAction)Hide);

			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			_title = CraftCalculatorPopup.Text("Title", header, "Price history", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_title.rectTransform, 20, 0, 70, 0);
			_title.fontStyle = FontStyles.Bold;
			_title.enableWordWrapping = false;
			_title.overflowMode = TextOverflowModes.Ellipsis;
			var close = LoadoutWindow.MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			PeriodLabels.Clear();
			for (var i = 0; i < Periods.Length; i++) {
				var index = i;
				var button = LoadoutWindow.MakeButton("Period" + i, panel, PeriodNames[i], () => { _period = index; Load(); });
				LoadoutWindow.TopLeft(button, 24 + i * 138, -68, 130, 38);
				var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
				label.fontSize = 18;
				PeriodLabels.Add(label);
			}
			var list = LoadoutWindow.MakeButton("AddToList", panel, "Add to my to-do list", () => { if (_item != null) global::IdlePlus.Todo.TodoList.AddMore(_item, 1); });
			LoadoutWindow.TopLeft(list, PanelWidth - 24 - 230, -68, 230, 38);
			list.GetComponentInChildren<TextMeshProUGUI>(true).fontSize = 17;
			list.gameObject.SetActive(global::IdlePlus.Todo.TodoList.Enabled);

			var frame = LoadoutWindow.NewRect("Chart", panel);
			LoadoutWindow.TopLeft(frame, 24, -122, Wide, High);
			_texture = new Texture2D(Wide, High, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
			_texture.hideFlags = HideFlags.HideAndDontSave;
			_picture = frame.gameObject.AddComponent<RawImage>();
			_picture.texture = _texture;
			_picture.raycastTarget = false;

			_frame = frame;
			PriceLabels.Clear();
			DateLabels.Clear();
			for (var i = 0; i < 5; i++) {
				var price = Label(frame, TextAlignmentOptions.Right, new Vector2(0, 1), Vector2.zero);
				price.rectTransform.pivot = new Vector2(1, 0.5f);
				price.rectTransform.sizeDelta = new Vector2(Left - 12, 20);
				PriceLabels.Add(price);
				var date = Label(frame, i == 0 ? TextAlignmentOptions.TopLeft : i == 4 ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top, new Vector2(0, 1), Vector2.zero);
				date.rectTransform.sizeDelta = new Vector2(200, 20);
				DateLabels.Add(date);
			}

			_cursor = Box(frame, new Color(1f, 1f, 1f, 0.35f), 2, High - Top);
			_cursor.pivot = new Vector2(0.5f, 1);
			_dotHigh = Box(frame, new Color(0.61f, 0.76f, 1f, 1f), 9, 9);
			_dotLow = Box(frame, new Color(0.42f, 0.61f, 0.88f, 1f), 9, 9);
			_dotAverage = Box(frame, new Color(1f, 0.82f, 0.38f, 1f), 11, 11);
			_tip = Box(frame, new Color(0.05f, 0.06f, 0.09f, 0.96f), 220, 128);
			_tipText = CraftCalculatorPopup.Text("Text", _tip, "", 16, TextAlignmentOptions.TopLeft);
			LoadoutWindow.Stretch(_tipText.rectTransform, 12, 8, 12, 8);
			_tipText.richText = true;
			_tipText.enableWordWrapping = false;
			_tipText.raycastTarget = false;
			_cursor.gameObject.SetActive(false); _tip.gameObject.SetActive(false);
			_dotHigh.gameObject.SetActive(false); _dotAverage.gameObject.SetActive(false); _dotLow.gameObject.SetActive(false);

			_summary = CraftCalculatorPopup.Text("Summary", panel, "", 18, TextAlignmentOptions.TopLeft);
			LoadoutWindow.TopLeft(_summary.rectTransform, 24, -122 - High - 38, PanelWidth - 48, 56);
			_summary.richText = true;
			_summary.enableWordWrapping = true;

			// The price alert for this item.
			const float alertY = -122 - High - 96;
			_alert = CraftCalculatorPopup.Text("Alert", panel, "", 17, TextAlignmentOptions.Left);
			LoadoutWindow.TopLeft(_alert.rectTransform, 24, alertY, 470, 34);
			_alert.enableWordWrapping = false;
			_alert.overflowMode = TextOverflowModes.Ellipsis;
			_alert.color = new Color(1f, 0.82f, 0.38f, 1f);
			var field = LoadoutWindow.NewRect("AlertField", panel);
			LoadoutWindow.TopLeft(field, 500, alertY, 250, 34);
			var fieldImage = field.gameObject.AddComponent<Image>();
			fieldImage.color = new Color(0.05f, 0.06f, 0.08f, 1f);
			var viewport = LoadoutWindow.NewRect("TextArea", field);
			LoadoutWindow.Stretch(viewport, 8, 2, 8, 2);
			viewport.gameObject.AddComponent<RectMask2D>();
			var hint = CraftCalculatorPopup.Text("Hint", viewport, "below 25   above 40", 16, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(hint.rectTransform);
			hint.color = new Color(0.5f, 0.53f, 0.6f, 1f);
			hint.raycastTarget = false;
			var fieldText = CraftCalculatorPopup.Text("Text", viewport, "", 16, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(fieldText.rectTransform);
			fieldText.raycastTarget = false;
			_alertInput = field.gameObject.AddComponent<TMP_InputField>();
			_alertInput.textViewport = viewport;
			_alertInput.textComponent = fieldText;
			_alertInput.placeholder = hint;
			_alertInput.targetGraphic = fieldImage;
			_alertInput.characterLimit = 40;
			_alertInput.lineType = TMP_InputField.LineType.SingleLine;
			_alertInput.onSubmit.AddListener((UnityAction<string>)SetAlert);
			var set = LoadoutWindow.MakeButton("SetAlert", panel, "Set alert", () => SetAlert(_alertInput.text));
			LoadoutWindow.TopLeft(set, 758, alertY, 110, 34);
			set.GetComponentInChildren<TextMeshProUGUI>(true).fontSize = 16;
			var clear = LoadoutWindow.MakeButton("ClearAlert", panel, "Remove", () => {
				if (_item == null) return;
				Watchlist.Clear(_item.ItemId);
				_alert.text = Watchlist.Describe(_item.ItemId);
			});
			LoadoutWindow.TopLeft(clear, 876, alertY, 90, 34);
			clear.GetComponentInChildren<TextMeshProUGUI>(true).fontSize = 16;
			var all = LoadoutWindow.MakeButton("Watchlist", panel, "Watchlist", () => { Hide(); Watchlist.Show(); });
			LoadoutWindow.TopLeft(all, PanelWidth - 24 - 230 - 138, -68, 130, 38);
			all.GetComponentInChildren<TextMeshProUGUI>(true).fontSize = 17;

			var note = CraftCalculatorPopup.Text("Note", panel,
				"Move the pointer over the chart for the figures at that moment. The blue band runs from the lowest to the highest price, the yellow line is the average, the green bars the amount traded. The last point is the market now: the best buy offer, the cheapest sell offer and the middle of the two. From the game's public price service.",
				14, TextAlignmentOptions.BottomLeft);
			note.rectTransform.anchorMin = new Vector2(0, 0); note.rectTransform.anchorMax = new Vector2(1, 0);
			note.rectTransform.pivot = new Vector2(0.5f, 0);
			note.rectTransform.anchoredPosition = new Vector2(0, 12);
			note.rectTransform.sizeDelta = new Vector2(-48, 40);
			note.enableWordWrapping = true;
			note.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}

		private static RectTransform Box(Transform parent, Color colour, float width, float height) {
			var box = LoadoutWindow.NewRect("Mark", parent);
			box.anchorMin = box.anchorMax = new Vector2(0, 1);
			box.pivot = new Vector2(0.5f, 0.5f);
			box.sizeDelta = new Vector2(width, height);
			var image = box.gameObject.AddComponent<Image>();
			image.color = colour;
			image.raycastTarget = false;
			return box;
		}

		private static void SetAlert(string typed) {
			if (_item == null) return;
			_alert.text = Watchlist.Set(_item, typed);
			_alertInput.text = "";
		}

		private static TextMeshProUGUI Label(Transform parent, TextAlignmentOptions alignment, Vector2 corner, Vector2 at) {
			var label = CraftCalculatorPopup.Text("Label", parent, "", 15, alignment);
			label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = corner;
			label.rectTransform.anchoredPosition = at;
			label.rectTransform.sizeDelta = new Vector2(260, 22);
			label.color = new Color(0.78f, 0.80f, 0.86f, 1f);
			label.raycastTarget = false;
			label.enableWordWrapping = false;
			return label;
		}
	}
}
