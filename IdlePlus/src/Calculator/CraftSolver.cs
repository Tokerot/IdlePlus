using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IdlePlus.Calculator {

	/// <summary>One price level of the market's sell side: <c>Volume</c> units offered at <c>Price</c> each.</summary>
	public struct PriceLevel {
		public long Price;
		public long Volume;
		public PriceLevel(long price, long volume) { Price = price; Volume = volume; }
	}

	/// <summary>
	/// A supply of one item: what the player already owns (free), followed by
	/// the market's sell offers from cheapest to most expensive.
	/// </summary>
	public class Supply {
		public int ItemId;
		public string Name;
		public long Owned;
		/// <summary>
		/// What one owned unit is worth (what it could be sold for instead of being
		/// used). Counted when comparing options, but it isn't gold you have to spend.
		/// </summary>
		public long OwnedUnitValue;
		/// <summary>
		/// The buy orders currently on the market for this item, best price first.
		/// When set, owned units are worth exactly what those orders would pay for
		/// them right now (and nothing beyond what the orders can absorb), and
		/// <see cref="OwnedUnitValue"/> is not used.
		/// </summary>
		public List<PriceLevel> Bids;
		/// <summary>Treat owned units as free. Used to work out what would otherwise be used.</summary>
		public bool IgnoreOwnedValue;
		/// <summary>If set, an unlimited amount can be had at this price (used for gold costs).</summary>
		public long UnlimitedPrice = -1;
		/// <summary>
		/// If set, once the listed offers run out any further amount can be had by
		/// placing a buy order at this price (not instant, it has to be filled).
		/// </summary>
		public long OrderPrice = -1;
		/// <summary>
		/// The most units a buy order can realistically be expected to bring in.
		/// Without a limit the solver would happily "buy" a million by buy order.
		/// </summary>
		public long OrderCapacity = long.MaxValue;
		/// <summary>The item's fair market value, 0 if unknown. Informational.</summary>
		public long FairValue;
		/// <summary>How many listed units were ignored for being far above fair value.</summary>
		public long IgnoredUnits;
		/// <summary>The cheapest ignored listing price.</summary>
		public long IgnoredFromPrice;
		public List<PriceLevel> Levels = new List<PriceLevel>();

		// Cursor state while solving.
		private long _ownedUsed;
		private int _level;
		private long _levelUsed;

		public long OwnedUsed => _ownedUsed;
		/// <summary>The market value of the owned units that were used.</summary>
		public long OwnedValueUsed => OwnedCost(_ownedUsed);

		/// <summary>What the best <c>count</c> owned units would fetch from the current buy orders.</summary>
		public long SaleValue(long count, out long lowestPrice) {
			long value = 0;
			lowestPrice = 0;
			for (var i = 0; Bids != null && i < Bids.Count && count > 0; i++) {
				var take = Math.Min(count, Bids[i].Volume);
				value += take * Bids[i].Price;
				lowestPrice = Bids[i].Price;
				count -= take;
			}
			return value;
		}

		/// <summary>
		/// What we give up by using <c>count</c> of our owned units instead of
		/// selling them. The units nobody is bidding for go first (free), then
		/// the ones that would have gone to the lowest bids.
		/// </summary>
		private long OwnedCost(long count) {
			if (IgnoreOwnedValue || count <= 0) return 0;
			if (Bids == null) return count * OwnedUnitValue;
			var sellable = SaleValue(Owned, out _);
			var keptForSale = Owned - count;
			return sellable - SaleValue(keptForSale, out _);
		}
		public long Bought { get; private set; }
		public long BoughtCost { get; private set; }
		/// <summary>The highest price paid for a unit, the price to enter in a buy offer.</summary>
		public long MaxPricePaid { get; private set; }
		/// <summary>The highest price paid for a unit that is listed for sale right now.</summary>
		public long MaxListedPricePaid { get; private set; }
		/// <summary>How many of the bought units have to come from a buy order.</summary>
		public long OrderUnits { get; private set; }

		public void Reset() {
			_ownedUsed = 0; _level = 0; _levelUsed = 0;
			Bought = 0; BoughtCost = 0; MaxPricePaid = 0; MaxListedPricePaid = 0; OrderUnits = 0;
		}

		/// <summary>
		/// The cost of taking <c>amount</c> more units, or -1 if that many aren't
		/// available. Owned units are charged at <see cref="OwnedUnitValue"/>.
		/// </summary>
		public long Peek(long amount) {
			var fromOwned = Math.Min(amount, Owned - _ownedUsed);
			var cost = OwnedCost(_ownedUsed + fromOwned) - OwnedCost(_ownedUsed);
			amount -= fromOwned;
			if (amount == 0) return cost;
			if (UnlimitedPrice >= 0) return cost + amount * UnlimitedPrice;
			var used = _levelUsed;
			for (var i = _level; i < Levels.Count && amount > 0; i++) {
				var take = Math.Min(amount, Levels[i].Volume - used);
				cost += take * Levels[i].Price;
				amount -= take;
				used = 0;
			}
			if (amount > 0 && OrderPrice >= 0 && amount <= OrderCapacity - OrderUnits) return cost + amount * OrderPrice;
			return amount > 0 ? -1 : cost;
		}

		/// <summary>Take <c>amount</c> units. Only call after <see cref="Peek"/> succeeded.</summary>
		public void Take(long amount) {
			var fromOwned = Math.Min(amount, Owned - _ownedUsed);
			_ownedUsed += fromOwned;
			amount -= fromOwned;
			if (amount == 0) return;
			if (UnlimitedPrice >= 0) {
				Bought += amount; BoughtCost += amount * UnlimitedPrice; MaxPricePaid = UnlimitedPrice;
				return;
			}
			while (amount > 0 && _level < Levels.Count) {
				var level = Levels[_level];
				var take = Math.Min(amount, level.Volume - _levelUsed);
				if (take > 0) {
					Bought += take; BoughtCost += take * level.Price;
					if (level.Price > MaxPricePaid) MaxPricePaid = level.Price;
					if (level.Price > MaxListedPricePaid) MaxListedPricePaid = level.Price;
				}
				amount -= take;
				_levelUsed += take;
				if (_levelUsed >= level.Volume) { _level++; _levelUsed = 0; }
			}
			if (amount > 0 && OrderPrice >= 0) {
				Bought += amount; BoughtCost += amount * OrderPrice; OrderUnits += amount;
				if (OrderPrice > MaxPricePaid) MaxPricePaid = OrderPrice;
			}
		}
	}

	public class Ingredient {
		public Supply Supply;
		public long PerCraft;
	}

	public class CraftPlan {
		public long Target;
		public long OwnedCounted;
		public long BuyFinished;
		public long BuyFinishedCost;
		public long BuyFinishedMaxPrice;
		public long Crafts;
		public long CraftedUnits;
		/// <summary>Gold that actually has to be spent on the market.</summary>
		public long TotalCost;
		/// <summary>Market value of the player's own ingredients that get used up.</summary>
		public long OwnedValueUsed;
		/// <summary>Gold spent plus the value of own ingredients used: the true cost.</summary>
		public long TrueCost => TotalCost + OwnedValueUsed;
		/// <summary>Units we couldn't source from the visible market offers.</summary>
		public long Shortfall;
		/// <summary>The ingredient that made further crafting impossible when we ran short, if any.</summary>
		public string LimitingIngredient;
		public long Obtained => OwnedCounted + BuyFinished + CraftedUnits;
	}

	/// <summary>
	/// Works out the cheapest mix of "buy the finished item" and "buy ingredients
	/// and craft it". Both options only ever get more expensive the more you use
	/// them (own stock at its market value first, then cheapest offers first), so always taking
	/// whichever next step is cheaper per item gives the cheapest total.
	/// </summary>
	public static class CraftSolver {

		/// <param name="costMultiplier">
		/// Share of the ingredients an average craft really uses, below 1 when the
		/// player has a chance to save them.
		/// </param>
		/// <param name="yieldPerCraft">
		/// Items an average craft gives, above <c>outputPerCraft</c> when the player
		/// has a chance of bonus items. 0 means no bonus.
		/// </param>
		public static CraftPlan Solve(long target, long ownedFinishedToCount, long outputPerCraft,
			Supply finished, List<Ingredient> ingredients, double costMultiplier = 1, double yieldPerCraft = 0) {
			if (outputPerCraft < 1) outputPerCraft = 1;
			if (yieldPerCraft <= 0) yieldPerCraft = outputPerCraft;
			if (costMultiplier < 0) costMultiplier = 0;
			if (costMultiplier < 0.999999 || Math.Abs(yieldPerCraft - outputPerCraft) > 0.000001)
				return MarketMath.SolveWithAverages(target, ownedFinishedToCount, finished, ingredients, costMultiplier, yieldPerCraft);

			finished.Reset();
			foreach (var ing in ingredients) ing.Supply.Reset();

			var plan = new CraftPlan { Target = target, OwnedCounted = Math.Min(target, Math.Max(0, ownedFinishedToCount)) };
			var have = plan.OwnedCounted;
			// The finished item's own inventory is handled above, never "take" it for free here.
			var finishedOwned = finished.Owned;
			finished.Owned = 0;

			while (have < target) {
				var remaining = target - have;

				// Cost of one more craft.
				long craftCost = 0;
				string limiting = null;
				foreach (var ing in ingredients) {
					var c = ing.Supply.Peek(ing.PerCraft);
					if (c < 0) { craftCost = -1; limiting = ing.Supply.Name; break; }
					craftCost += c;
				}
				if (ingredients.Count == 0) craftCost = -1;

				// Cost of buying the same number of finished items a craft would give us
				// (capped by what we still need), so the two are compared like for like.
				var compareUnits = Math.Min(outputPerCraft, remaining);
				var buyCost = finished.Peek(compareUnits);
				var buyOne = buyCost < 0 ? finished.Peek(1) : -1;

				if (craftCost < 0 && buyCost < 0 && buyOne < 0) {
					plan.Shortfall = remaining;
					plan.LimitingIngredient = limiting;
					break;
				}

				bool craft;
				if (craftCost < 0) craft = false;
				else if (buyCost < 0) craft = true;
				else craft = craftCost < buyCost; // tie: buying the finished item is less work.

				if (craft) {
					foreach (var ing in ingredients) ing.Supply.Take(ing.PerCraft);
					plan.Crafts++;
					plan.CraftedUnits += outputPerCraft;
					have += outputPerCraft;
				} else {
					var units = buyCost >= 0 ? compareUnits : 1;
					finished.Take(units);
					have += units;
				}
			}

			finished.Owned = finishedOwned;
			plan.BuyFinished = finished.Bought;
			plan.BuyFinishedCost = finished.BoughtCost;
			plan.BuyFinishedMaxPrice = finished.MaxPricePaid;
			plan.TotalCost = finished.BoughtCost;
			foreach (var ing in ingredients) {
				plan.TotalCost += ing.Supply.BoughtCost;
				plan.OwnedValueUsed += ing.Supply.OwnedValueUsed;
			}
			return plan;
		}
	}

	/// <summary>Everything the public market API tells us about one item.</summary>
	public class MarketInfo {
		public List<PriceLevel> SellLevels = new List<PriceLevel>();
		public List<PriceLevel> BuyLevels = new List<PriceLevel>();
		public long Average1Day, Average7Days, Average30Days;
		public long TradeVolume1Day;

		public long LowestSell => SellLevels.Count > 0 ? SellLevels[0].Price : 0;
		public long HighestBuy => BuyLevels.Count > 0 ? BuyLevels[0].Price : 0;
	}

	public static class MarketMath {

		/// <summary>Listings priced above fair value times this are treated as outliers.</summary>
		public const double OutlierFactor = 3.0;

		private static long Portion(long crafts, double perCraft) =>
			(long)Math.Floor((crafts + 1) * perCraft + 1e-9) - (long)Math.Floor(crafts * perCraft + 1e-9);

		/// <summary>
		/// The same idea as <see cref="Solve"/>, for when chance based bonuses make
		/// the ingredients used and items made per craft fractional on average.
		/// Options are compared on their average cost per item; the whole numbers
		/// that actually get bought follow the averages (e.g. 1 seed every other
		/// craft for a 50% save chance).
		/// </summary>
		internal static CraftPlan SolveWithAverages(long target, long ownedFinishedToCount, Supply finished,
			List<Ingredient> ingredients, double costMultiplier, double yieldPerCraft) {
			finished.Reset();
			foreach (var ing in ingredients) ing.Supply.Reset();

			var plan = new CraftPlan { Target = target, OwnedCounted = Math.Min(target, Math.Max(0, ownedFinishedToCount)) };
			var have = plan.OwnedCounted;
			var finishedOwned = finished.Owned;
			finished.Owned = 0;

			while (have < target) {
				var craftOk = ingredients.Count > 0;
				double craftCost = 0;
				string limiting = null;
				foreach (var ing in ingredients) {
					var average = ing.PerCraft * costMultiplier;
					var units = Portion(plan.Crafts, average);
					var unitPrice = ing.Supply.Peek(1);
					if ((units > 0 && ing.Supply.Peek(units) < 0) || (unitPrice < 0 && average > 0)) {
						craftOk = false;
						limiting = ing.Supply.Name;
						break;
					}
					craftCost += average * Math.Max(0, unitPrice);
				}

				var buyUnit = finished.Peek(1);
				if (!craftOk && buyUnit < 0) {
					plan.Shortfall = target - have;
					plan.LimitingIngredient = limiting;
					break;
				}

				// Compare one craft with buying the items it gives on average.
				if (craftOk && (buyUnit < 0 || craftCost < yieldPerCraft * buyUnit)) {
					foreach (var ing in ingredients) {
						var units = Portion(plan.Crafts, ing.PerCraft * costMultiplier);
						if (units > 0) ing.Supply.Take(units);
					}
					var made = Math.Max(0, Portion(plan.Crafts, yieldPerCraft));
					plan.Crafts++;
					plan.CraftedUnits += made;
					have += made;
				} else {
					finished.Take(1);
					have++;
				}
			}

			finished.Owned = finishedOwned;
			plan.BuyFinished = finished.Bought;
			plan.BuyFinishedCost = finished.BoughtCost;
			plan.BuyFinishedMaxPrice = finished.MaxPricePaid;
			plan.TotalCost = finished.BoughtCost;
			foreach (var ing in ingredients) {
				plan.TotalCost += ing.Supply.BoughtCost;
				plan.OwnedValueUsed += ing.Supply.OwnedValueUsed;
			}
			return plan;
		}

		private static readonly Regex Entry =
			new Regex("\"key\"\\s*:\\s*([0-9.eE+-]+)\\s*,\\s*\"value\"\\s*:\\s*([0-9.eE+-]+)");

		/// <summary>Parse the public market API's "comprehensive" response for one item.</summary>
		public static MarketInfo Parse(string json) {
			var info = new MarketInfo();
			if (string.IsNullOrEmpty(json)) return info;
			info.SellLevels = Levels(json, "lowestSellPricesWithVolume");
			info.SellLevels.Sort((a, b) => a.Price.CompareTo(b.Price));
			info.BuyLevels = Levels(json, "highestBuyPricesWithVolume");
			info.BuyLevels.Sort((a, b) => b.Price.CompareTo(a.Price));
			info.Average1Day = Number(json, "averagePrice1Day");
			info.Average7Days = Number(json, "averagePrice7Days");
			info.Average30Days = Number(json, "averagePrice30Days");
			info.TradeVolume1Day = Number(json, "tradeVolume1Day");
			return info;
		}

		private static List<PriceLevel> Levels(string json, string field) {
			var levels = new List<PriceLevel>();
			var block = Regex.Match(json, "\"" + field + "\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
			if (!block.Success) return levels;
			foreach (Match m in Entry.Matches(block.Groups[1].Value)) {
				var price = (long)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
				var volume = (long)double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
				if (price > 0 && volume > 0) levels.Add(new PriceLevel(price, volume));
			}
			return levels;
		}

		private static long Number(string json, string field) {
			var m = Regex.Match(json, "\"" + field + "\"\\s*:\\s*([0-9.eE+-]+)");
			return m.Success ? (long)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
		}

		/// <summary>
		/// A fair market value: the weighted median of the recent average prices
		/// and the current best buy and sell prices. The averages carry most of
		/// the weight, so a single wild listing in a dry market can't move it,
		/// while a real shift (1 day average, bids and asks all moving) does.
		/// Returns 0 if there is no data at all.
		/// </summary>
		public static long FairValue(MarketInfo info) {
			var points = new List<KeyValuePair<long, int>>();
			// The 1 day average only means something if the item actually traded.
			if (info.Average1Day > 0 && info.TradeVolume1Day > 0) points.Add(new KeyValuePair<long, int>(info.Average1Day, 2));
			if (info.Average7Days > 0) points.Add(new KeyValuePair<long, int>(info.Average7Days, 2));
			if (info.Average30Days > 0) points.Add(new KeyValuePair<long, int>(info.Average30Days, 1));
			if (info.LowestSell > 0) points.Add(new KeyValuePair<long, int>(info.LowestSell, 1));
			if (info.HighestBuy > 0) points.Add(new KeyValuePair<long, int>(info.HighestBuy, 1));
			if (points.Count == 0) return 0;

			points.Sort((a, b) => a.Key.CompareTo(b.Key));
			var total = 0;
			foreach (var point in points) total += point.Value;
			var half = total / 2.0;
			var running = 0;
			for (var i = 0; i < points.Count; i++) {
				running += points[i].Value;
				if (running > half) return points[i].Key;
				// Exactly on the boundary: average the two neighbours.
				if (running == half && i + 1 < points.Count) return (points[i].Key + points[i + 1].Key) / 2;
			}
			return points[points.Count - 1].Key;
		}

		/// <summary>
		/// Fill in a supply from market data: fair value, the listings worth
		/// buying (outliers dropped), what owned units are worth, and the price a
		/// buy order would need once the reasonable listings run out.
		/// </summary>
		public static void Apply(Supply supply, MarketInfo info) {
			var fair = FairValue(info);
			supply.FairValue = fair;
			supply.Levels = new List<PriceLevel>();
			supply.IgnoredUnits = 0;
			supply.IgnoredFromPrice = 0;

			foreach (var level in info.SellLevels) {
				if (fair > 0 && level.Price > fair * OutlierFactor) {
					if (supply.IgnoredUnits == 0) supply.IgnoredFromPrice = level.Price;
					supply.IgnoredUnits += level.Volume;
				} else {
					supply.Levels.Add(level);
				}
			}

			// Using an item we own only costs us what we could actually get for it
			// right now: the buy orders on the market. Fair value isn't money in hand.
			supply.OwnedUnitValue = 0;
			supply.Bids = info.BuyLevels;

			// Beyond the listings: a buy order. It has to at least match the dearest
			// reasonable listing, anything lower would have been filled by those.
			if (fair > 0) {
				var top = supply.Levels.Count > 0 ? supply.Levels[supply.Levels.Count - 1].Price : 0;
				supply.OrderPrice = Math.Max(fair, top);
				// A buy order can't conjure items: assume it fills at most what the
				// market trades in a day, or what sits in overpriced listings whose
				// sellers might take a fair bid, whichever is larger.
				supply.OrderCapacity = Math.Max(info.TradeVolume1Day, supply.IgnoredUnits);
			} else {
				supply.OrderPrice = -1;
			}
		}
	}
}
