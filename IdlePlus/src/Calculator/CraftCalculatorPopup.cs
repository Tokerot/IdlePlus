using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Databases;
using IdlePlus.Utilities;
using Player;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Calculator {

	/// <summary>
	/// The craft calculator window. Only reads data (recipe, inventory, public
	/// market prices) and shows a suggestion, it never performs any game action.
	/// </summary>
	public static class CraftCalculatorPopup {

		private const long MaxAmount = 10_000_000;

		private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
		private static readonly Color PanelColor = new Color(0.10f, 0.12f, 0.16f, 0.98f);
		private static readonly Color HeaderColor = new Color(0.16f, 0.19f, 0.25f, 1f);
		private static readonly Color FieldColor = new Color(0.05f, 0.06f, 0.08f, 1f);
		private static readonly Color ButtonColor = new Color(0.20f, 0.45f, 0.30f, 1f);
		private static readonly Color NeutralButtonColor = new Color(0.25f, 0.28f, 0.35f, 1f);
		private static readonly Color TextColor = new Color(0.92f, 0.92f, 0.92f, 1f);

		public static TMP_FontAsset Font;

		private static GameObject _root;
		private static TextMeshProUGUI _title;
		private static TextMeshProUGUI _result;
		private static TextMeshProUGUI _countOwnedLabel;
		private static TMP_InputField _input;

		private static UITaskWithCosts _card;
		private static bool _countOwned;
		private static int _request;

		private class BuyOrder {
			public Item Item;
			public long Amount;
			public long Price;
		}

		private static RectTransform _orderBar;
		private static TextMeshProUGUI _orderCaption;
		private static readonly Dictionary<int, Item> Items = new Dictionary<int, Item>();
		private static readonly List<BuyOrder> Orders = new List<BuyOrder>();

		public static bool IsOpen => _root != null && _root.activeSelf;

		public static void Show(UITaskWithCosts card) {
			if (card == null || card.Task == null) return;
			_card = card;
			if (_root == null) Build();

			_title.text = "Craft calculator - " + ItemName(RewardItem(card.Task));
			_result.text = "Enter how many you want and press Calculate.";
			Orders.Clear();
			RebuildOrderButtons();
			_root.SetActive(true);
			_root.transform.SetAsLastSibling();
			_input.ActivateInputField();
		}

		/// <summary>Dev only: build the window, show it for a frame's worth of setup, hide it again.</summary>
		internal static void SelfTestBuild() {
			if (_root == null) Build();
			_root.SetActive(true);
			_result.text = "<b>Self test</b> Total cost: <color=#ffd060>1,234</color>";
			IdleTasks.Delay(2, Hide);
		}

		public static void Hide() {
			_request++;
			if (_root != null) _root.SetActive(false);
		}

		#region Calculation

		private static void Calculate() {
			var card = _card;
			if (card == null || card.Task == null) { _result.text = "This task is no longer available, reopen the calculator."; return; }
			var task = card.Task;

			if (!long.TryParse((_input.text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var target) || target < 1) {
				_result.text = "Enter a whole number, for example 1000.";
				return;
			}
			if (target > MaxAmount) {
				_result.text = $"That's a lot. The most I can work out is {Num(MaxAmount)}.";
				return;
			}

			var reward = RewardItem(task);
			if (reward == null) { _result.text = "Couldn't find the item this task makes."; return; }

			var inventory = PlayerData.Instance != null ? PlayerData.Instance.Inventory : null;
			var goldId = ItemDatabase.GOLD_ITEM_ID;

			// The finished item.
			Items.Clear();
			Items[reward.ItemId] = reward;
			var finished = new Supply { ItemId = reward.ItemId, Name = ItemName(reward) };
			if (inventory != null) finished.Owned = inventory.GetItemAmount(reward, false, false, true);
			var finishedTradeable = !reward.CanNotBeTraded;

			// The ingredients.
			var ingredients = new List<Ingredient>();
			var untradeable = new HashSet<int>();
			var toFetch = new List<int>();
			if (finishedTradeable) toFetch.Add(reward.ItemId);

			var reducedCosts = false;
			var costs = task.Costs;
			for (var i = 0; costs != null && i < costs.Length; i++) {
				var cost = costs[i];
				if (cost == null || cost.Amount <= 0) continue;
				var supply = new Supply { ItemId = cost.Item };

				if (cost.Item == goldId) {
					supply.Name = "Gold";
					supply.UnlimitedPrice = 1;
				} else if (ItemDatabase.ItemList.TryGetValue(cost.Item, out var item) && item != null) {
					Items[item.ItemId] = item;
					supply.Name = ItemName(item);
					supply.Owned = OwnedAmount(card, inventory, item);
					if (item.CanNotBeTraded) untradeable.Add(item.ItemId);
					else toFetch.Add(item.ItemId);
				} else {
					supply.Name = "Item #" + cost.Item;
				}

				// The game's own adjusted cost: includes "fewer ingredients" bonuses
				// from items and upgrades, for any task, running or not.
				var perCraft = (long)cost.Amount;
				try {
					var manager = TaskManager.Instance;
					if (manager != null) perCraft = Math.Max(0, manager.GetAdjustedItemCost(card.TaskType, cost.Item, cost.Amount));
				} catch (Exception) { /* keep the base cost */ }
				if (perCraft != cost.Amount) reducedCosts = true;
				if (perCraft <= 0) continue;

				ingredients.Add(new Ingredient { Supply = supply, PerCraft = perCraft });
			}

			var outputPerCraft = Math.Max(1, task.ItemAmount);

			// Chance based bonuses (save ingredients, double items) only come from
			// the server, for tasks that have been running while the mod was loaded.
			var bonus = TaskBonuses.Get((int)card.TaskType, task.TaskId);
			var costMultiplier = 1.0;
			var yieldPerCraft = (double)outputPerCraft;
			string bonusNote;
			if (bonus != null) {
				costMultiplier = 1 - bonus.CostSaveChance;
				yieldPerCraft = bonus.ItemsPerAction > 0
					? Math.Max(outputPerCraft, bonus.ItemsPerAction)
					: outputPerCraft * (1 + bonus.DoubleYieldChance);
				bonusNote = bonus.Labels.Count > 0
					? "<b>Your bonuses, included</b> (as of " + global::IdlePlus.Patches.Profile.AccountWealthStore.Age(bonus.SeenUtc) + "): " + string.Join("; ", bonus.Labels)
					: "<b>Your bonuses:</b> none that change ingredients or items for this task";
			} else {
				bonusNote = "<color=#ffb060>Chance bonuses (saving ingredients, double items) are unknown for this task. " +
				            "The game only reports them while the task runs; start it once and recalculate." +
				            (reducedCosts ? " Fewer-ingredient bonuses are included." : "") + "</color>";
			}
			var countOwned = _countOwned;
			var request = ++_request;
			_result.text = "Checking market prices...";
			Orders.Clear();
			RebuildOrderButtons();

			MarketDepth.Fetch(toFetch, (levels, error) => {
				// Ignore answers for a calculation that was replaced or closed.
				if (request != _request || !IsOpen) return;
				try {
					// Fair value, outlier listings, the worth of what we own and the
					// buy order fallback all come from the market data.
					if (levels.TryGetValue(finished.ItemId, out var fl) && fl != null) MarketMath.Apply(finished, fl);
					foreach (var ing in ingredients)
						if (ing.Supply.UnlimitedPrice < 0 && levels.TryGetValue(ing.Supply.ItemId, out var il) && il != null)
							MarketMath.Apply(ing.Supply, il);

					_costMultiplier = costMultiplier;
					_yieldPerCraft = yieldPerCraft;
					_bonusNote = bonusNote;
					_result.text = Describe(target, countOwned, outputPerCraft, finished, finishedTradeable,
						ingredients, untradeable, error);
					RebuildOrderButtons();
				} catch (Exception e) {
					IdleLog.Error("Craft calculator failed.", e);
					_result.text = "Something went wrong while calculating, see the BepInEx log.";
				}
			});
		}

		private static double _costMultiplier = 1;
		private static double _yieldPerCraft;
		private static string _bonusNote;

		private static string Describe(long target, bool countOwned, long outputPerCraft, Supply finished,
			bool finishedTradeable, List<Ingredient> ingredients, HashSet<int> untradeable, string error) {
			var owned = countOwned ? finished.Owned : 0;

			// Comparison figures first, the solver keeps its state in the supplies.
			var needed = Math.Max(0, target - Math.Min(target, owned));
			finished.Reset();
			var savedOwned = finished.Owned;
			finished.Owned = 0;
			var buyAll = finished.Peek(needed);
			finished.Owned = savedOwned;

			var craftOnly = CraftSolver.Solve(target, owned, outputPerCraft, new Supply { Name = finished.Name }, ingredients, _costMultiplier, _yieldPerCraft);
			var craftAll = craftOnly.Shortfall == 0 ? craftOnly.TrueCost : -1;
			var craftAllOwnValue = craftOnly.OwnedValueUsed;

			// What we'd use of our own stock if it were free, to spot ingredients
			// that are worth more sold than crafted with.
			foreach (var ing in ingredients) ing.Supply.IgnoreOwnedValue = true;
			CraftSolver.Solve(target, owned, outputPerCraft, finished, ingredients, _costMultiplier, _yieldPerCraft);
			var naiveUsed = new Dictionary<Supply, long>();
			foreach (var ing in ingredients) {
				naiveUsed[ing.Supply] = ing.Supply.OwnedUsed;
				ing.Supply.IgnoreOwnedValue = false;
			}

			var plan = CraftSolver.Solve(target, owned, outputPerCraft, finished, ingredients, _costMultiplier, _yieldPerCraft);

			var sb = new StringBuilder();
			sb.Append("<b>Cheapest way to get ").Append(Num(target)).Append(" x ").Append(finished.Name).Append("</b>\n");
			if (error != null)
				sb.Append("<color=#ff8080>Some market prices couldn't be loaded (").Append(error)
					.Append("). Those items are treated as not for sale.</color>\n");

			if (plan.Shortfall > 0) {
				sb.Append("<color=#ffb060>The market data only covers ").Append(Num(plan.Obtained))
					.Append(" of ").Append(Num(target)).Append(" (").Append(Num(plan.Shortfall)).Append(" short");
				if (plan.LimitingIngredient != null) sb.Append(", not enough ").Append(plan.LimitingIngredient);
				sb.Append("). The plan below covers what can realistically be had.</color>\n");
			}

			sb.Append("True cost: <b><color=#ffd060>").Append(Num(plan.TrueCost)).Append("</color></b>");
			var paidUnits = plan.BuyFinished + plan.CraftedUnits;
			if (paidUnits > 0) sb.Append("  (about ").Append(Num(plan.TrueCost / paidUnits)).Append(" each)");
			sb.Append("\n   = gold to spend: <b>").Append(Num(plan.TotalCost)).Append("</b>");
			if (plan.OwnedValueUsed > 0)
				sb.Append("  +  your own ingredients used, which buy orders would pay ").Append(Num(plan.OwnedValueUsed)).Append(" for");
			sb.Append("\n\n");

			if (plan.OwnedCounted > 0)
				sb.Append("<b>Already owned:</b> ").Append(Num(plan.OwnedCounted)).Append("\n");

			if (plan.BuyFinished > 0) {
				sb.Append("<b>Buy finished:</b> ").Append(finished.Name).Append(", ");
				AppendBuy(sb, finished);
				AppendMarketNote(sb, finished);
				sb.Append("\n");
				AddOrder(finished);
			} else if (!finishedTradeable) {
				sb.Append("<b>Buy finished:</b> not possible, this item can't be traded\n");
			} else {
				sb.Append("<b>Buy finished:</b> none\n");
			}

			if (plan.Crafts > 0) {
				sb.Append("<b>Craft:</b> ").Append(Num(plan.CraftedUnits)).Append(" x ").Append(finished.Name);
				if (plan.Crafts != plan.CraftedUnits) sb.Append(" (about ").Append(Num(plan.Crafts)).Append(" actions)");
				sb.Append(", using:\n");
				foreach (var ing in ingredients) {
					var s = ing.Supply;
					sb.Append("   - ").Append(s.Name).Append(": need ").Append(Num(s.OwnedUsed + s.Bought));
					if (s.UnlimitedPrice >= 0) { sb.Append("\n"); continue; }
					sb.Append(", use ").Append(Num(s.OwnedUsed)).Append(" of your ").Append(Num(s.Owned));
					if (s.OwnedValueUsed > 0) sb.Append(" (could be sold for ").Append(Num(s.OwnedValueUsed)).Append(")");
					if (s.Bought > 0) {
						sb.Append(", ");
						AppendBuy(sb, s);
						AddOrder(s);
					} else sb.Append(", nothing to buy");
					if (untradeable.Contains(s.ItemId)) sb.Append(" (can't be traded)");
					AppendMarketNote(sb, s);
					sb.Append("\n");
				}
			} else {
				sb.Append("<b>Craft:</b> none\n");
			}

			// Ingredients we hold that current buy orders pay more for than they save us.
			long saleTotal = 0;
			foreach (var ing in ingredients) {
				var s = ing.Supply;
				var extra = naiveUsed[s] - s.OwnedUsed;
				if (extra <= 0 || s.Bids == null) continue;
				var value = s.SaleValue(extra, out var lowest);
				if (value <= 0) continue;
				saleTotal += value;
				sb.Append("<color=#80d0ff><b>Sell instead:</b> ").Append(Num(extra)).Append(" x ").Append(s.Name)
					.Append(" of yours to current buy orders, down to ").Append(Num(lowest)).Append(" each  =  +")
					.Append(Num(value)).Append("</color>\n");
			}
			if (saleTotal > 0)
				sb.Append("<color=#80d0ff>Selling those pays for buying instead of crafting: net gold ")
					.Append(saleTotal >= plan.TotalCost ? "gained " : "spent ")
					.Append(Num(Math.Abs(plan.TotalCost - saleTotal))).Append(".</color>\n");

			sb.Append("\n<color=#a0a8b8>For comparison, buying them all: ")
				.Append(!finishedTradeable ? "not possible" : buyAll >= 0 ? Num(buyAll) : "not enough on the market")
				.Append("  |  crafting them all: ")
				.Append(craftAll >= 0
					? Num(craftAll) + (craftAllOwnValue > 0 ? " (incl. " + Num(craftAllOwnValue) + " of your own ingredients)" : "")
					: "not enough ingredients on the market")
				.Append("\nFair value = weighted median of the 1/7/30 day averages and the best buy and sell prices. Ingredients you own are charged only at what current buy orders would actually pay for them; ones nobody is bidding for are free. ")
				.Append("Listings above " + MarketMath.OutlierFactor.ToString("0.#", CultureInfo.InvariantCulture) + "x fair value are ignored; what the fair listings can't cover is planned as a buy order, limited to about one day's trade volume. ")
				.Append("Chance bonuses are averages, real results vary a little.</color>");
			if (!string.IsNullOrEmpty(_bonusNote)) sb.Append("\n").Append(_bonusNote);
			return sb.ToString();
		}

		private static void AppendBuy(StringBuilder sb, Supply s) {
			var listed = s.Bought - s.OrderUnits;
			if (listed > 0)
				sb.Append("<b>buy ").Append(Num(listed)).Append("</b> listed now, paying up to ")
					.Append(Num(s.MaxListedPricePaid)).Append(" each");
			if (s.OrderUnits > 0) {
				if (listed > 0) sb.Append("  +  ");
				sb.Append("<color=#ffb060><b>buy order for ").Append(Num(s.OrderUnits)).Append("</b> at ")
					.Append(Num(s.OrderPrice)).Append(" each (not listed at a fair price, takes time to fill)</color>");
			}
			sb.Append("  =  ").Append(Num(s.BoughtCost));
		}

		private static void AppendMarketNote(StringBuilder sb, Supply s) {
			if (s.FairValue <= 0 && s.IgnoredUnits <= 0) return;
			sb.Append(" <color=#a0a8b8>[");
			if (s.FairValue > 0) sb.Append("fair value ").Append(Num(s.FairValue));
			if (s.IgnoredUnits > 0) {
				if (s.FairValue > 0) sb.Append("; ");
				sb.Append("ignored ").Append(Num(s.IgnoredUnits)).Append(" overpriced from ").Append(Num(s.IgnoredFromPrice));
			}
			sb.Append("]</color>");
		}

		private static void AddOrder(Supply s) {
			if (s.Bought <= 0 || s.UnlimitedPrice >= 0) return;
			if (!Items.TryGetValue(s.ItemId, out var item) || item == null) return;
			Orders.Add(new BuyOrder { Item = item, Amount = s.Bought, Price = s.MaxPricePaid });
		}

		private static void RebuildOrderButtons() {
			if (_orderBar == null) return;
			for (var i = _orderBar.childCount - 1; i >= 0; i--)
				UnityEngine.Object.Destroy(_orderBar.GetChild(i).gameObject);
			_orderCaption.gameObject.SetActive(Orders.Count > 0);

			const float width = 425, height = 32, gapX = 10, gapY = 5;
			for (var i = 0; i < Orders.Count && i < 8; i++) {
				var order = Orders[i];
				var label = "Buy order: " + Num(order.Amount) + " x " + ItemName(order.Item) + " @ " + Num(order.Price);
				var button = MakeButton("Order" + i, _orderBar, label, ButtonColor,
					() => {
						Hide();
						MarketActions.OpenBuyOffer(order.Item, order.Amount, order.Price);
					});
				TopLeft(button, (i % 2) * (width + gapX), -(i / 2) * (height + gapY), width, height);
				var text = button.GetComponentInChildren<TextMeshProUGUI>();
				text.fontSize = 16;
				text.enableWordWrapping = false;
				text.overflowMode = TextOverflowModes.Ellipsis;
				text.rectTransform.offsetMin = new Vector2(8, 0);
				text.rectTransform.offsetMax = new Vector2(-8, 0);
			}
		}

		private static Item RewardItem(JobTask task) {
			if (task == null || task.ItemReward <= 0) return null;
			return ItemDatabase.ItemList.TryGetValue(task.ItemReward, out var item) ? item : null;
		}

		private static long OwnedAmount(UITaskWithCosts card, Player.Inventory.PlayerInventory inventory, Item item) {
			// Ask the card first, that's the number the game itself uses for "can afford".
			try { return card.GetOwnedCostItemAmount(item); }
			catch (Exception) { /* fall through */ }
			return inventory != null ? inventory.GetItemAmount(item, false, false, false) : 0;
		}

		private static string ItemName(Item item) {
			if (item == null) return "Unknown item";
			try {
				var name = item.GetLocalizedName(false, false);
				if (!string.IsNullOrEmpty(name)) return name;
			} catch (Exception) { /* fall through */ }
			return item.Name;
		}

		private static string Num(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

		#endregion

		#region UI

		private static void Build() {
			_root = new GameObject("IdlePlusCraftCalculator");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30000;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			// Dimmed background, also stops clicks reaching the game underneath.
			var dim = Rect("Dim", _root.transform);
			Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = DimColor;
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var panel = Rect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(900, 780);
			panel.gameObject.AddComponent<Image>().color = PanelColor;

			// Header.
			var header = Rect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = HeaderColor;

			_title = Text("Title", header, "Craft calculator", 26, TextAlignmentOptions.Left);
			Stretch(_title.rectTransform, 20, 0, 70, 0);
			_title.fontStyle = FontStyles.Bold;

			var close = MakeButton("Close", header, "X", NeutralButtonColor, Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			// Input row.
			var label = Text("AmountLabel", panel, "Amount wanted:", 22, TextAlignmentOptions.Left);
			TopLeft(label.rectTransform, 20, -72, 180, 44);

			var field = Rect("AmountField", panel);
			TopLeft(field, 200, -72, 180, 44);
			var fieldImage = field.gameObject.AddComponent<Image>();
			fieldImage.color = FieldColor;
			var viewport = Rect("TextArea", field);
			Stretch(viewport, 10, 4, 10, 4);
			viewport.gameObject.AddComponent<RectMask2D>();
			var fieldText = Text("Text", viewport, "", 22, TextAlignmentOptions.Left);
			Stretch(fieldText.rectTransform);
			fieldText.raycastTarget = false;

			_input = field.gameObject.AddComponent<TMP_InputField>();
			_input.textViewport = viewport;
			_input.textComponent = fieldText;
			_input.targetGraphic = fieldImage;
			_input.contentType = TMP_InputField.ContentType.IntegerNumber;
			_input.characterLimit = 9;
			_input.lineType = TMP_InputField.LineType.SingleLine;
			_input.text = "1000";
			_input.onSubmit.AddListener((UnityAction<string>)(_ => Calculate()));

			var calc = MakeButton("Calculate", panel, "Calculate", ButtonColor, Calculate);
			TopLeft(calc, 395, -72, 160, 44);

			var toggle = MakeButton("CountOwned", panel, "", NeutralButtonColor, () => {
				_countOwned = !_countOwned;
				RefreshCountOwned();
			});
			TopLeft(toggle, 570, -72, 310, 44);
			_countOwnedLabel = toggle.GetComponentInChildren<TextMeshProUGUI>();

			// Puts what has to be bought on the to-do list, with the prices worked out here.
			var list = MakeButton("AddToList", panel, "Add what to buy to my to-do list", NeutralButtonColor, () => {
				if (Orders.Count == 0) { _orderCaption.gameObject.SetActive(true); _orderCaption.text = "Nothing to buy yet: press Calculate first."; return; }
				foreach (var order in Orders) global::IdlePlus.Todo.TodoList.AddMore(order.Item, order.Amount, order.Price);
				_orderCaption.text = "Added to your to-do list.";
			});
			TopLeft(list, 200, -122, 355, 36);
			list.GetComponentInChildren<TextMeshProUGUI>().fontSize = 17;
			list.gameObject.SetActive(global::IdlePlus.Todo.TodoList.Enabled);
			_countOwnedLabel.fontSize = 18;
			RefreshCountOwned();

			// Result text.
			_result = Text("Result", panel, "", 20, TextAlignmentOptions.TopLeft);
			Stretch(_result.rectTransform, 20, 200, 20, 168);
			_result.enableWordWrapping = true;
			_result.enableAutoSizing = true;
			_result.fontSizeMin = 12;
			_result.fontSizeMax = 20;
			_result.richText = true;

			// Buttons that open a prefilled buy offer in the game's own market page.
			_orderCaption = Text("OrderCaption", panel,
				"Open the market with a buy offer filled in. Nothing is placed until you confirm it there yourself.",
				15, TextAlignmentOptions.Left);
			_orderCaption.rectTransform.anchorMin = new Vector2(0, 0);
			_orderCaption.rectTransform.anchorMax = new Vector2(1, 0);
			_orderCaption.rectTransform.pivot = new Vector2(0.5f, 0);
			_orderCaption.rectTransform.offsetMin = new Vector2(20, 168);
			_orderCaption.rectTransform.offsetMax = new Vector2(-20, 192);
			_orderCaption.color = new Color(0.63f, 0.66f, 0.72f, 1f);

			_orderBar = Rect("OrderBar", panel);
			_orderBar.anchorMin = new Vector2(0, 0);
			_orderBar.anchorMax = new Vector2(1, 0);
			_orderBar.pivot = new Vector2(0.5f, 0);
			_orderBar.offsetMin = new Vector2(20, 16);
			_orderBar.offsetMax = new Vector2(-20, 164);
		}

		private static void RefreshCountOwned() {
			_countOwnedLabel.text = _countOwned
				? "Ones I already own: count them"
				: "Ones I already own: don't count";
		}

		private static RectTransform Rect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Stretch(RectTransform rect, float left = 0, float bottom = 0, float right = 0, float top = 0) {
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = new Vector2(left, bottom);
			rect.offsetMax = new Vector2(-right, -top);
		}

		private static void TopLeft(RectTransform rect, float x, float y, float width, float height) {
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = new Vector2(x, y);
			rect.sizeDelta = new Vector2(width, height);
		}

		public static TextMeshProUGUI Text(string name, Transform parent, string content, float size,
			TextAlignmentOptions alignment) {
			var rect = Rect(name, parent);
			var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
			if (Font != null) text.font = Font;
			text.text = content;
			text.fontSize = size;
			text.color = TextColor;
			text.alignment = alignment;
			text.raycastTarget = false;
			return text;
		}

		private static RectTransform MakeButton(string name, Transform parent, string label, Color color, Action onClick) {
			var rect = Rect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Craft calculator button '{name}' failed.", e); }
			}));
			var text = Text("Label", rect, label, 20, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
