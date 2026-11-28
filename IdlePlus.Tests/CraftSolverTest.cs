using System; using System.Collections.Generic; using IdlePlus.Calculator;
static class T {
	static int fails;
	static void Eq(string n, long a, long b) { if (a != b) { fails++; Console.WriteLine($"FAIL {n}: got {a}, want {b}"); } else Console.WriteLine($"ok   {n} = {a}"); }
	static Supply S(string n, long owned, params long[] pv) { var s = new Supply { Name = n, Owned = owned }; for (int i = 0; i < pv.Length; i += 2) s.Levels.Add(new PriceLevel(pv[i], pv[i+1])); return s; }
	static void Main() {
		CraftPlan p0;
		// 1) parse + fair value on a real response (wide spread, healthy volume)
		var mi = MarketMath.Parse("{\"itemId\":605,\"lowestSellPricesWithVolume\":[{\"key\":439,\"value\":263.0},{\"key\":400,\"value\":19.0},{\"key\":450,\"value\":42008.0}],\"highestBuyPricesWithVolume\":[{\"key\":88,\"value\":687513.0},{\"key\":122,\"value\":488642.0}],\"averagePrice1Day\":205,\"averagePrice7Days\":174,\"averagePrice30Days\":151,\"tradeVolume1Day\":13137}");
		Eq("parse sell count", mi.SellLevels.Count, 3); Eq("parse lowest sell", mi.LowestSell, 400); Eq("parse highest buy", mi.HighestBuy, 122);
		Eq("parse avg7", mi.Average7Days, 174); Eq("parse volume", mi.TradeVolume1Day, 13137);
		Eq("fair value (wide spread)", MarketMath.FairValue(mi), 174);
		Eq("parse empty", MarketMath.Parse("{\"lowestSellPricesWithVolume\":[],\"x\":1}").SellLevels.Count, 0);
		Eq("fair value no data", MarketMath.FairValue(new MarketInfo()), 0);

		// 1b) dry market: one wild listing at 50,000 for something that trades around 1,000.
		var dry = new MarketInfo { Average1Day = 0, TradeVolume1Day = 0, Average7Days = 1000, Average30Days = 950 };
		dry.SellLevels.Add(new PriceLevel(50000, 3));
		Eq("fair value ignores wild listing", MarketMath.FairValue(dry), 1000);
		var ds = new Supply { Name = "dry", Owned = 2 }; MarketMath.Apply(ds, dry);
		Eq("dry: wild listing dropped", ds.Levels.Count, 0); Eq("dry: ignored units", ds.IgnoredUnits, 3); Eq("dry: ignored from", ds.IgnoredFromPrice, 50000);
		Eq("dry: order price", ds.OrderPrice, 1000); Eq("dry: order capacity", ds.OrderCapacity, 3);
		// want 10 finished (untradeable), 1 dry per craft: use 2 owned, 8 by buy order at 1,000.
		p0 = CraftSolver.Solve(10, 0, 1, new Supply { Name = "fin" }, new List<Ingredient> { new Ingredient { Supply = ds, PerCraft = 1 } });
		Eq("dry: crafts", p0.Crafts, 5); Eq("dry: order units", ds.OrderUnits, 3); Eq("dry: gold", p0.TotalCost, 3000); Eq("dry: own value (no bids)", p0.OwnedValueUsed, 0); Eq("dry: shortfall", p0.Shortfall, 5);

		// 1e) the "million potions" case: 50 listed at 140k, trades 200 a day. Ingredient plentiful at 30k.
		// Old bug: bought all 1,000,000 "by buy order". Now: 50 listed + 200 by order, then crafting takes over.
		var potion = new MarketInfo { Average1Day = 100000, Average7Days = 100000, Average30Days = 100000, TradeVolume1Day = 200 };
		potion.SellLevels.Add(new PriceLevel(140000, 50));
		var ps = new Supply { Name = "potion" }; MarketMath.Apply(ps, potion);
		Eq("million: order capacity", ps.OrderCapacity, 200);
		var herb = new MarketInfo { Average1Day = 30000, Average7Days = 30000, Average30Days = 30000, TradeVolume1Day = 5000 };
		herb.SellLevels.Add(new PriceLevel(30000, 400)); herb.SellLevels.Add(new PriceLevel(200000, 100000));
		var hs = new Supply { Name = "herb" }; MarketMath.Apply(hs, herb);
		p0 = CraftSolver.Solve(1000000, 0, 1, ps, new List<Ingredient> { new Ingredient { Supply = hs, PerCraft = 5 } });
		// herb: 400 listed + 100,000 ignored (200k > 3x30k) -> order capacity max(5000, 100000) = 100,000 at 30k. 5 per craft.
		// crafts at 150k each vs potion 140k: listed 50 + order 200 = 250 potions first, then (400+100000)/5 = 20,080 crafts.
		Eq("million: bought finished", p0.BuyFinished, 250); Eq("million: finished by order", ps.OrderUnits, 200);
		Eq("million: finished listed max", ps.MaxListedPricePaid, 140000);
		Eq("million: crafts", p0.Crafts, 20080); Eq("million: shortfall", p0.Shortfall, 1000000 - 250 - 20080);

		// 1f) dragonfruit: own 2,300 seeds, 5 fruit per seed, want 1,000 fruit (200 seeds). Fruit sells at 500.
		// Seeds have a fair value of 3,000 but nobody is bidding: using them costs nothing -> craft.
		var seedInfo = new MarketInfo { Average1Day = 3000, Average7Days = 3000, Average30Days = 3000, TradeVolume1Day = 100 };
		seedInfo.SellLevels.Add(new PriceLevel(3200, 50));
		var fruitInfo = new MarketInfo { Average1Day = 500, Average7Days = 500, Average30Days = 500, TradeVolume1Day = 100000 };
		fruitInfo.SellLevels.Add(new PriceLevel(500, 100000));
		var seed = new Supply { Name = "seed", Owned = 2300 }; MarketMath.Apply(seed, seedInfo);
		var fruit = new Supply { Name = "fruit" }; MarketMath.Apply(fruit, fruitInfo);
		p0 = CraftSolver.Solve(1000, 0, 5, fruit, new List<Ingredient> { new Ingredient { Supply = seed, PerCraft = 1 } });
		Eq("fruit no bids: crafts", p0.Crafts, 200); Eq("fruit no bids: bought", p0.BuyFinished, 0); Eq("fruit no bids: true cost", p0.TrueCost, 0);
		// A few bids at 3,000 for 100 seeds: we own 2,300, so the 200 we use are ones nobody would buy anyway -> still craft, free.
		seedInfo.BuyLevels.Add(new PriceLevel(3000, 100));
		seed = new Supply { Name = "seed", Owned = 2300 }; MarketMath.Apply(seed, seedInfo);
		p0 = CraftSolver.Solve(1000, 0, 5, fruit, new List<Ingredient> { new Ingredient { Supply = seed, PerCraft = 1 } });
		Eq("fruit few bids: crafts", p0.Crafts, 200); Eq("fruit few bids: true cost", p0.TrueCost, 0);
		// Bids at 3,000 for 5,000 seeds: every seed could be sold for 3,000 = 600 per fruit > 500 -> sell seeds, buy fruit.
		seedInfo.BuyLevels.Clear(); seedInfo.BuyLevels.Add(new PriceLevel(3000, 5000));
		seed = new Supply { Name = "seed", Owned = 2300 }; MarketMath.Apply(seed, seedInfo);
		p0 = CraftSolver.Solve(1000, 0, 5, fruit, new List<Ingredient> { new Ingredient { Supply = seed, PerCraft = 1 } });
		Eq("fruit deep bids: crafts", p0.Crafts, 0); Eq("fruit deep bids: bought", p0.BuyFinished, 1000);
		long low; Eq("fruit deep bids: sale value of 200 seeds", seed.SaleValue(200, out low), 600000); Eq("fruit deep bids: lowest price", low, 3000);
		// Bids only for 2,200 seeds: 100 seeds are unsellable -> craft 100 (500 fruit) free, buy the other 500.
		seedInfo.BuyLevels.Clear(); seedInfo.BuyLevels.Add(new PriceLevel(3000, 2200));
		seed = new Supply { Name = "seed", Owned = 2300 }; MarketMath.Apply(seed, seedInfo);
		p0 = CraftSolver.Solve(1000, 0, 5, fruit, new List<Ingredient> { new Ingredient { Supply = seed, PerCraft = 1 } });
		Eq("fruit partial bids: crafts", p0.Crafts, 100); Eq("fruit partial bids: bought", p0.BuyFinished, 500); Eq("fruit partial bids: own value", p0.OwnedValueUsed, 0);

		// 1g) bonuses. Farming: 1 seed per action, 50% chance to keep the seed, 5 fruit +5% double = 5.25 per action.
		// Want 1,000 fruit, own no seeds, seeds 100 each (plenty), fruit 50 each.
		// Per action: 0.5 seeds = 50 gold for 5.25 fruit (9.5 each) vs 50 each bought -> craft everything.
		var bs = new Supply { Name = "seed" }; bs.Levels.Add(new PriceLevel(100, 100000));
		var bf = new Supply { Name = "fruit" }; bf.Levels.Add(new PriceLevel(50, 100000));
		p0 = CraftSolver.Solve(1000, 0, 5, bf, new List<Ingredient> { new Ingredient { Supply = bs, PerCraft = 1 } }, 0.5, 5.25);
		Eq("bonus: crafts", p0.Crafts, 191); Eq("bonus: fruit made", p0.CraftedUnits, 1002); Eq("bonus: seeds bought", bs.Bought, 95); Eq("bonus: bought fruit", p0.BuyFinished, 0);
		// Without the bonuses the same job needs 200 seeds.
		p0 = CraftSolver.Solve(1000, 0, 5, bf, new List<Ingredient> { new Ingredient { Supply = bs, PerCraft = 1 } });
		Eq("no bonus: crafts", p0.Crafts, 200); Eq("no bonus: seeds bought", bs.Bought, 200);
		// Bonuses flip the decision: 1 seed (100) for 1 item vs buying at 60. Plain: buy. With a 50% save: craft at 50.
		var cs = new Supply { Name = "s" }; cs.Levels.Add(new PriceLevel(100, 100000));
		var cf = new Supply { Name = "f" }; cf.Levels.Add(new PriceLevel(60, 100000));
		p0 = CraftSolver.Solve(100, 0, 1, cf, new List<Ingredient> { new Ingredient { Supply = cs, PerCraft = 1 } });
		Eq("flip plain: bought", p0.BuyFinished, 100);
		p0 = CraftSolver.Solve(100, 0, 1, cf, new List<Ingredient> { new Ingredient { Supply = cs, PerCraft = 1 } }, 0.5, 1);
		Eq("flip bonus: crafts", p0.Crafts, 100); Eq("flip bonus: gold", p0.TotalCost, 5000);
		// Brewing: 5% double only. 1,000 potions need about 953 crafts.
		var bi = new Supply { Name = "herb" }; bi.Levels.Add(new PriceLevel(10, 1000000));
		p0 = CraftSolver.Solve(1000, 0, 1, new Supply { Name = "potion" }, new List<Ingredient> { new Ingredient { Supply = bi, PerCraft = 18 } }, 1, 1.05);
		Eq("double: crafts", p0.Crafts, 953); Eq("double: herbs", bi.Bought, 953 * 18);

		// 1c) real shift: averages lag at 100 but bids/asks and 1d average all moved to ~300.
		var shift = new MarketInfo { Average1Day = 290, TradeVolume1Day = 500, Average7Days = 150, Average30Days = 100 };
		shift.SellLevels.Add(new PriceLevel(310, 100)); shift.BuyLevels.Add(new PriceLevel(280, 100));
		Eq("fair value follows a real shift", MarketMath.FairValue(shift), 280);

		// 1d) listings exist then run out: order tier at the dearest reasonable listing.
		var thin = new MarketInfo { Average7Days = 100, Average30Days = 100 };
		thin.SellLevels.Add(new PriceLevel(110, 5)); thin.SellLevels.Add(new PriceLevel(130, 5)); thin.SellLevels.Add(new PriceLevel(900, 50));
		thin.TradeVolume1Day = 1000; var ts = new Supply { Name = "thin" }; MarketMath.Apply(ts, thin);
		Eq("thin: kept levels", ts.Levels.Count, 2); Eq("thin: order price", ts.OrderPrice, 130);
		Eq("thin: cost of 20", ts.Peek(20), 5*110 + 5*130 + 10*130);

		// 2) Want 10. Finished: 3@100, 100@150. Ingredients A (2/craft, own 4, 100@40), B (1/craft, 5@30, 100@60).
		var fin = S("fin", 0, 100, 3, 150, 100);
		var a = S("A", 4, 40, 100); var b = S("B", 0, 30, 5, 60, 100);
		var p = CraftSolver.Solve(10, 0, 1, fin, new List<Ingredient> { new Ingredient { Supply = a, PerCraft = 2 }, new Ingredient { Supply = b, PerCraft = 1 } });
		Eq("mix buy", p.BuyFinished, 3); Eq("mix crafts", p.Crafts, 7); Eq("mix shortfall", p.Shortfall, 0);
		Eq("mix A owned used", a.OwnedUsed, 4); Eq("mix A bought", a.Bought, 10); Eq("mix B bought", b.Bought, 7);
		Eq("mix total", p.TotalCost, 3*100 + 10*40 + 5*30 + 2*60);
		Eq("mix B max price", b.MaxPricePaid, 60); Eq("mix fin max", p.BuyFinishedMaxPrice, 100);

		// brute force check of optimality for that scenario: k crafts, 10-k bought.
		long best = long.MaxValue;
		for (int k = 0; k <= 10; k++) {
			var f2 = S("fin", 0, 100, 3, 150, 100); var a2 = S("A", 4, 40, 100); var b2 = S("B", 0, 30, 5, 60, 100);
			long c = f2.Peek(10 - k) + a2.Peek(2 * k) + b2.Peek(k); if (c < best) best = c;
		}
		Eq("mix optimal vs brute force", p.TotalCost, best);

		// 3) owned finished counted
		p = CraftSolver.Solve(10, 4, 1, S("fin", 4, 100, 100), new List<Ingredient> { new Ingredient { Supply = S("A", 0, 500, 100), PerCraft = 1 } });
		Eq("owned counted", p.OwnedCounted, 4); Eq("owned buy", p.BuyFinished, 6); Eq("owned total", p.TotalCost, 600);

		// 4) shortfall: market too thin
		p = CraftSolver.Solve(10, 0, 1, S("fin", 0, 100, 2), new List<Ingredient> { new Ingredient { Supply = S("A", 3, 10, 1), PerCraft = 1 } });
		Eq("short obtained", p.Obtained, 6); Eq("short shortfall", p.Shortfall, 4);

		// 5) batch output 5 per craft, want 12: craft cost 100 per 5 (20 each) vs buy 30 each.
		p = CraftSolver.Solve(12, 0, 5, S("fin", 0, 30, 1000), new List<Ingredient> { new Ingredient { Supply = S("A", 0, 100, 1000), PerCraft = 1 } });
		Eq("batch crafts", p.Crafts, 2); Eq("batch buy", p.BuyFinished, 2); Eq("batch total", p.TotalCost, 260);

		// 6) untradeable finished item, gold ingredient
		var gold = new Supply { Name = "Gold", UnlimitedPrice = 1 };
		p = CraftSolver.Solve(3, 0, 1, S("fin", 0), new List<Ingredient> { new Ingredient { Supply = gold, PerCraft = 500 } });
		Eq("gold crafts", p.Crafts, 3); Eq("gold total", p.TotalCost, 1500);

		// 6b) owned ingredients valued at market price: own 10 A worth 40 each, finished sells at 30.
		// Treating A as free would say "craft"; valued fairly, buying finished (30) beats using A (40).
		var av = S("A", 10, 40, 100); av.OwnedUnitValue = 40;
		p = CraftSolver.Solve(5, 0, 1, S("fin", 0, 30, 100), new List<Ingredient> { new Ingredient { Supply = av, PerCraft = 1 } });
		Eq("valued: buy finished", p.BuyFinished, 5); Eq("valued: crafts", p.Crafts, 0); Eq("valued: gold", p.TotalCost, 150);
		// finished at 50: now crafting from own stock (40 value) wins; gold spent 0, value used 200.
		av = S("A", 10, 40, 100); av.OwnedUnitValue = 40;
		p = CraftSolver.Solve(5, 0, 1, S("fin", 0, 50, 100), new List<Ingredient> { new Ingredient { Supply = av, PerCraft = 1 } });
		Eq("valued: crafts when cheaper", p.Crafts, 5); Eq("valued: gold 0", p.TotalCost, 0); Eq("valued: own value used", p.OwnedValueUsed, 200); Eq("valued: true cost", p.TrueCost, 200);

		// 7) randomized optimality check against brute force (1 output per craft)
		var rng = new Random(7); int bad = 0;
		for (int t = 0; t < 2000; t++) {
			Func<Supply> mk = () => { var s = new Supply { Owned = rng.Next(0, 6) }; long pr = rng.Next(1, 50); int n = rng.Next(0, 4); for (int i = 0; i < n; i++) { s.Levels.Add(new PriceLevel(pr, rng.Next(1, 8))); pr += rng.Next(1, 40); } return s; };
			Func<Supply, Supply> cp = s => { var c = new Supply { Owned = s.Owned, OwnedUnitValue = s.OwnedUnitValue }; c.Levels.AddRange(s.Levels); return c; };
			var f = mk(); f.Owned = 0; var i1 = mk(); var i2 = mk(); if (t % 2 == 1) { i1.OwnedUnitValue = i1.Levels.Count > 0 ? i1.Levels[0].Price : 0; i2.OwnedUnitValue = i2.Levels.Count > 0 ? i2.Levels[0].Price : 0; } int q1 = rng.Next(1, 4), q2 = rng.Next(1, 3); int want = rng.Next(1, 15);
			var pl = CraftSolver.Solve(want, 0, 1, cp(f), new List<Ingredient> { new Ingredient { Supply = cp(i1), PerCraft = q1 }, new Ingredient { Supply = cp(i2), PerCraft = q2 } });
			long bb = long.MaxValue; long bestGot = 0;
			for (int got = want; got >= 0 && bb == long.MaxValue; got--) for (int k = 0; k <= got; k++) {
				long c1 = cp(f).Peek(got - k), c2 = cp(i1).Peek((long)q1 * k), c3 = cp(i2).Peek((long)q2 * k);
				if (c1 < 0 || c2 < 0 || c3 < 0) continue; if (c1 + c2 + c3 < bb) { bb = c1 + c2 + c3; bestGot = got; }
			}
			if (pl.Obtained != bestGot || pl.TrueCost != bb) { bad++; if (bad < 4) Console.WriteLine($"  mismatch: want {want} got {pl.Obtained}/{bestGot} cost {pl.TrueCost}/{bb}"); }
		}
		Eq("random cases differing from brute force", bad, 0);

		// 8) big run finishes quickly
		var sw = System.Diagnostics.Stopwatch.StartNew();
		p = CraftSolver.Solve(5000000, 0, 1, S("fin", 0, 100, 10000000), new List<Ingredient> { new Ingredient { Supply = S("A", 0, 10, 2000000, 200, 90000000), PerCraft = 2 } });
		Eq("big crafts", p.Crafts, 1000000); Eq("big buy", p.BuyFinished, 4000000);
		Console.WriteLine($"big run ms: {sw.ElapsedMilliseconds}");
		Console.WriteLine(fails == 0 ? "ALL PASS" : $"{fails} FAILED"); Environment.Exit(fails);
	}
}
