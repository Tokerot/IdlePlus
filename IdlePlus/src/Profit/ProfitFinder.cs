using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Databases;
using GameContent;
using IdleMMOServer.Scripts.Shared.Data.Items;
using IdleMMOServer.Scripts.Shared.Content.Storage;
using IdleMMOServer.Scripts.Shared.Tasks;
using IdleMMOServer.Scripts.Shared.Upgrades;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Unity;
using IdlePlus.Utilities;
using Player;
using Popups;
using Scripts.Shared.Data.Content.Skills;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Profit {

	/// <summary>
	/// "Find profitable skill": a button on the task queue that ranks the
	/// skilling tasks by what they earn at the public market prices: what an
	/// action makes, minus what its ingredients cost.
	///
	/// Gold per hour is part of the game's premium task stats, so hourly
	/// figures are only shown to players who have premium themselves. Without
	/// it the list is ranked and shown by profit per action.
	///
	/// It only reads (tasks, levels, inventory, market prices) and shows a
	/// list. It never starts or queues anything.
	/// </summary>
	public static class ProfitFinder {

		private const string ButtonName = "IdlePlusProfitFinderButton";
		private const string PricesUrl = "https://query.idleclans.com/api/PlayerMarket/items/prices/latest?includeAveragePrice=true";
		private const int LevelCap = 120;
		private const int MaxRows = 10;
		private const float RowHeight = 44f;
		private const float PanelWidth = 1240f;
		private const float FixedHeight = 56 + 56 + 80 + 30 + 70;

		private const float ColTask = 20f, ColSkill = 380f, ColHour = 560f, ColAction = 740f, ColTime = 900f, ColNote = 1000f;

		private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
		private static readonly Color PanelColor = new Color(0.10f, 0.12f, 0.16f, 0.98f);
		private static readonly Color HeaderColor = new Color(0.16f, 0.19f, 0.25f, 1f);
		private static readonly Color RowColor = new Color(1f, 1f, 1f, 0.04f);
		private static readonly Color NeutralButton = new Color(0.25f, 0.28f, 0.35f, 1f);
		private static readonly Color ChosenButton = new Color(0.20f, 0.45f, 0.30f, 1f);

		private const string Dim = "#9AA3B2";
		private const string Good = "#7CD992";
		private const string Warn = "#F5C04A";

		private enum View { Leveling, Available, Best }

		private class MarketPrice { public long Sell, SellVolume, Buy, BuyVolume, Average, DayVolume = -1; }

		private class Entry {
			public JobTask Task;
			public Item Reward;
			public string Name;
			public Skill Skill;
			public int SkillLevel;
			public bool Unlocked;
			public long CanMake;          // -1: needs no materials
			public double PerAction;      // with the best gear owned
			public double PerActionBest;  // with the best gear in the game
			public double Seconds;        // with the player's gear and upgrades
			public double SecondsBest;    // with the best gear in the game
			public string Needs;          // what stops the player, for the "best possible" list
			public string Potions, PotionsBest;   // the potions worth taking, null for none
			public Breakdown Detail, DetailBest;
			public long Holds;            // actions the market's stock and buy orders cover at these prices
		}

		private static readonly HttpClient Http = CreateClient();
		private static readonly Regex EntryPattern = new Regex("\\{[^{}]*?\\}", RegexOptions.Compiled);
		private static readonly Dictionary<int, MarketPrice> Prices = new Dictionary<int, MarketPrice>();
		private static DateTime _pricesAt = DateTime.MinValue;
		private static readonly HashSet<int> Checked = new HashSet<int>();   // items looked up one by one
		private static bool _loading, _checking;
		private static int _request;

		// The button.
		private static TaskQueuePopup _popup;
		private static GameObject _button;
		private static float _nextLook;
		private static bool _loggedError, _loggedCalibration, _loggedHoverError;

		// The window.
		private static GameObject _root;
		private static RectTransform _panel, _rows;
		private static TextMeshProUGUI _status, _hourHeading, _noteHeading, _sellLabel, _materialsLabel, _thinLabel;
		private static readonly Image[] TabImages = new Image[3];
		private static View _view = View.Leveling;
		private static bool _instantSale;             // value what is made at what buy orders pay right now
		private static bool _onlyWithMaterials = true;
		private static bool _hideThin = true;         // leave out what the market can't keep up for an hour
		private static string _error;

		public static bool IsOpen => _root != null && _root.activeSelf;

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-ProfitFinder");
			return client;
		}

		/// <summary>Called every frame, looks twice a second.</summary>
		public static void Tick() {
			if (IsOpen) {
				try { Hover(); }
				catch (Exception e) {
					if (!_loggedHoverError) { _loggedHoverError = true; IdleLog.Error("Find profitable skill: the details failed.", e); }
				}
			}
			if (Time.unscaledTime < _nextLook) return;
			_nextLook = Time.unscaledTime + 0.5f;
			try {
				if (!ModSettings.Features.ProfitFinder.Value) {
					if (_button != null) { Object.Destroy(_button); _button = null; }
					if (IsOpen) Hide();
					return;
				}
				if (_popup == null) {
					_button = null;
					if (PlayerData.Instance == null) return;
					foreach (var found in Resources.FindObjectsOfTypeAll<TaskQueuePopup>()) {
						if (found == null || !found.gameObject.scene.IsValid()) continue;
						_popup = found;
						break;
					}
					if (_popup == null) { _nextLook = Time.unscaledTime + 3f; return; }
				}
				if (!_popup.gameObject.activeInHierarchy) return;
				if (_button == null) AttachButton();
				else {
					var button = _button.GetComponent<Button>();
					if (button != null && !button.interactable) button.interactable = true;
				}
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Find profitable skill failed.", e);
			}
		}

		#region The button on the task queue

		private static void AttachButton() {
			var train = _popup._trainButton;
			if (train == null) return;
			var parent = train.transform.parent;
			var old = parent.Find(ButtonName);
			if (old != null) Object.DestroyImmediate(old.gameObject);

			var clone = Object.Instantiate(train.gameObject, parent);
			clone.name = ButtonName;
			foreach (var localization in clone.GetComponentsInChildren<global::LocalizationText>(true))
				Object.DestroyImmediate(localization);

			var trainRect = train.GetComponent<RectTransform>();
			var rect = clone.GetComponent<RectTransform>();
			if (parent.GetComponent<HorizontalOrVerticalLayoutGroup>() != null) {
				clone.transform.SetSiblingIndex(train.transform.GetSiblingIndex());
			} else {
				var width = trainRect.rect.width > 1f ? trainRect.rect.width : trainRect.sizeDelta.x;
				rect.anchoredPosition = trainRect.anchoredPosition - new Vector2(width + 10f, 0f);
			}

			var label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
			if (label != null) {
				if (CraftCalculatorPopup.Font == null) CraftCalculatorPopup.Font = label.font;
				label.text = "Find profitable skill";
				label.enableWordWrapping = false;
				label.fontSizeMax = label.fontSize;
				label.fontSizeMin = 8;
				label.enableAutoSizing = true;
			}

			var button = clone.GetComponent<Button>();
			if (button != null) {
				button.interactable = true;
				button.onClick = new Button.ButtonClickedEvent();
				button.onClick.AddListener((UnityAction)(() => {
					try { Show(); }
					catch (Exception e) { IdleLog.Error("Couldn't open find profitable skill.", e); }
				}));
			}
			clone.SetActive(true);
			_button = clone;
		}

		#endregion

		#region Prices

		private static bool Premium() {
			try {
				var purchases = PlayerRealMoneyPurchases.Instance;
				return purchases != null && purchases.IsPremium;
			} catch { return false; }
		}

		private static long Field(string json, string field) {
			var m = Regex.Match(json, "\"" + field + "\"\\s*:\\s*([0-9.eE+-]+)");
			return m.Success ? (long)double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
		}

		private static void LoadPrices(bool force) {
			if (_loading) return;
			if (!force && Prices.Count > 0 && (DateTime.UtcNow - _pricesAt).TotalMinutes < 5) { Rebuild(); return; }
			_loading = true;
			_error = null;
			var request = ++_request;
			Rebuild();
			Task.Run(async () => {
				string json = null, error = null;
				try { json = await Http.GetStringAsync(PricesUrl).ConfigureAwait(false); }
				catch (Exception e) { error = e.InnerException?.Message ?? e.Message; }
				MainThread.Post(() => {
					if (request != _request) return;
					_loading = false;
					if (json == null) _error = "Couldn't read the market prices: " + error;
					else {
						Prices.Clear();
						Checked.Clear();
						Depth.Clear();
						foreach (Match m in EntryPattern.Matches(json)) {
							var entry = m.Value;
							var id = (int)Field(entry, "itemId");
							Prices[id] = new MarketPrice {
								Sell = Field(entry, "lowestSellPrice"), SellVolume = Field(entry, "lowestPriceVolume"),
								Buy = Field(entry, "highestBuyPrice"), BuyVolume = Field(entry, "highestPriceVolume"),
								Average = Field(entry, "dailyAveragePrice"),
							};
						}
						_pricesAt = DateTime.UtcNow;
					}
					Rebuild();
				});
			});
		}

		// What the game shop pays for one, with the player's upgrades (asked of the game itself).
		private static double ShopPrice(Item item) {
			if (item == null || item.CanNotBeSoldToGameShop || item.BaseValue <= 0) return 0;
			try {
				var batch = (int)Math.Max(1, Math.Min(1000, 1000000000L / item.BaseValue));
				var value = ItemDatabase.GetItemSellValue(item, batch);
				if (value > 0) return (double)value / batch;
			} catch { /* base value below */ }
			return item.BaseValue;
		}

		/// <summary>What one of the item can be turned into gold for: the market or the shop, whichever pays more.</summary>
		private static double SaleValue(Item item) {
			if (item == null) return 0;
			if (item.ItemId == ItemDatabase.GOLD_ITEM_ID) return 1;
			var shop = ShopPrice(item);
			double market = 0;
			if (!item.CanNotBeTraded && Prices.TryGetValue(item.ItemId, out var price))
				// The day's average is what it really sold for, and what the game's own task stats use.
				// With no sales today there is only what someone is offering: a lone listing is not a price.
				market = !_instantSale && price.Average > 0 ? price.Average : price.Buy;
			return Math.Max(shop, market);
		}

		/// <summary>What one of an ingredient costs: the day's average, or the cheapest listing. False when it can't be priced.</summary>
		private static bool BuyCost(Item item, bool owned, out double cost) {
			cost = 0;
			if (item == null) return false;
			if (item.ItemId == ItemDatabase.GOLD_ITEM_ID) { cost = 1; return true; }
			if (!item.CanNotBeTraded && Prices.TryGetValue(item.ItemId, out var price)) {
				// What the player already has is worth what it sells for; what has to be bought costs
				// what it is listed at right now, whatever it went for earlier today.
				if (!_instantSale && owned && price.Average > 0) { cost = price.Average; return true; }
				if (price.Sell > 0 && price.SellVolume > 0) { cost = price.Sell; return true; }
				if (!_instantSale && price.Average > 0) { cost = price.Average; return true; }
			}
			// Nothing listed. If the player has it, using it up costs what the shop would have paid.
			if (!owned) return false;
			cost = ShopPrice(item);
			return true;
		}

		#endregion

		#region The calculation

		private static List<Entry> Calculate() {
			var entries = new List<Entry>();
			var data = PlayerData.Instance;
			var manager = TaskManager.Instance;
			var tasks = TaskDatabase.Tasks;
			if (data == null || manager == null || tasks == null || data.Skills == null) return entries;

			// How much faster each skill would be with the best gear in the game.
			var gearBySkill = new Dictionary<Skill, SkillGear>();
			Prepare(tasks);

			foreach (var byType in tasks) {
				var type = byType.Key;
				if (type == TaskType.None || type == TaskType.Combat || type == TaskType.Exterminating) continue;
				if (byType.Value == null) continue;
				foreach (var pair in byType.Value) {
					var task = pair.Value;
					try {
						var entry = Judge(data, manager, type, task, gearBySkill);
						if (entry != null) entries.Add(entry);
					} catch (Exception e) {
						if (_loggedError) continue;
						_loggedError = true;
						IdleLog.Error("Find profitable skill: couldn't work out a task.", e);
					}
				}
			}
			return entries;
		}

		// What the right gear does for a skill. The game's action time is for what is worn now; a
		// player changes gear with the task, so the lists go by the best they own.
		private class SkillGear {
			public double WornPct, OwnedPct = 0, BestPct = 0;   // speed from gear: worn, best owned, best in the game
			public double WornEnchant;                          // enchantments on what is worn now
			public double OwnedEnchant, BestEnchant;            // the part of it that comes from enchantments
			public float OwnedDouble, BestDouble;               // gloves' chance of double loot, in percent
			public bool OwnedSpoon, OwnedMallet;                // guardian's tools owned for the skill
		}

		private class Ingredient {
			public Item Item;
			public double Amount, Each;
			public bool Ore, Bar, TopTier, Owned;
			public double Limit;   // the price at which the task stops paying, worked out for the details
		}

		private static bool _knowledgeActive;

		private class Potion {
			public PotionType Type;
			public int ItemId;
			public string Name;
			public double Chance, Strength;   // percent
			public double CostPerSecond;      // what keeping it running costs; 0 = can't be priced
		}

		// The potions that matter for skilling, priced once per calculation.
		private static readonly Dictionary<PotionType, Potion> Potions = new Dictionary<PotionType, Potion>();
		private static readonly Dictionary<int, Item> PlankOfLog = new Dictionary<int, Item>();

		// What upgrades do to a task, in percent. One set is the player's own, the other has every
		// upgrade bought (the top values in the game's data when this was written).
		private class Boosts {
			public double Logs, Fish, Forage;   // chance to double what is chopped, caught, foraged
			public double Arrows;               // more arrows from a craft
			public double Seeds;                // chance to keep the seeds when farming
			public double Smelt;                // chance to keep ordinary ore when smelting
			public double Shop = 1, PlankShop = 1;   // more gold from the game shop than the player gets now
			public double Flax = 1;             // share of the flax still needed
			public bool FreeCarpentry;          // no gold cost in carpentry
			public double GatherSpeed;          // extra speed for gathering skills
			public double PotionTime = 1;       // potions lasting longer than they do for the player now
		}

		private static Boosts _own = new Boosts(), _all = new Boosts();
		private static bool _loggedUpgrades;

		private static double Benefit(UpgradeType type, double whenOwned = -1) {
			try {
				var upgrades = Upgrades.UpgradeManager.Instance;
				if (upgrades == null || !upgrades.IsUnlocked(type) || upgrades.IsUpgradeBenefitDisabled(type)) return 0;
				return whenOwned >= 0 ? whenOwned : Math.Max(0, upgrades.GetCurrentBenefit(type));
			} catch { return 0; }
		}

		private static bool ClanHas(UpgradeType type) {
			// The clan manager's own answer first: it also knows whether clan upgrades count for this player.
			try {
				var clans = global::Guilds.GuildManager.Instance;
				if (clans != null && clans.ClanUpgradeApplies(type)) return true;
			} catch { /* the next way */ }
			try {
				var combatant = PlayerData.Instance._combatant;
				if (combatant != null && combatant.GuildUpgradeIsUnlocked(type)) return true;
			} catch { /* not known */ }
			return false;
		}

		private static void ReadUpgrades() {
			_own = new Boosts {
				Logs = Benefit(UpgradeType.upgrade_woodcutting_boost), Fish = Benefit(UpgradeType.upgrade_fishing_boost),
				Forage = Benefit(UpgradeType.upgrade_foraging), Arrows = Benefit(UpgradeType.upgrade_arrow_crafter, 10),
				Seeds = Benefit(UpgradeType.upgrade_farming), Smelt = Benefit(UpgradeType.upgrade_smelting_cost),
			};
			if (!_loggedUpgrades) {
				_loggedUpgrades = true;
				IdleLog.Info("Find profitable skill: upgrades read as last negotiation " +
				             (Benefit(UpgradeType.upgrade_last_negotiation, 1) > 0) + ", clan shop offer " +
				             ClanHas(UpgradeType.clan_upgrade_an_offer_they_cant_refuse) + ", clan potioneering " +
				             ClanHas(UpgradeType.clan_upgrade_bigger_bottles) + ", clan gatherers " +
				             ClanHas(UpgradeType.clan_upgrade_gatherers) + ", responsible drinking " +
				             (Benefit(UpgradeType.upgrade_responsible_drinking, 1) > 0) + ".");
			}
			_all = new Boosts {
				Logs = 100, Fish = 100, Forage = 50, Arrows = 10, Seeds = 50, Smelt = 30,
				// The shop prices asked of the game already hold what the player has; add what is missing.
				Shop = (Benefit(UpgradeType.upgrade_last_negotiation, 1) > 0 ? 1 : 1.05) *
				       (ClanHas(UpgradeType.clan_upgrade_an_offer_they_cant_refuse) ? 1 : 1.10),
				PlankShop = Benefit(UpgradeType.upgrade_prestigious_woodworking, 1) > 0 ? 1 : 1.10,
				Flax = Benefit(UpgradeType.upgrade_delicate_manufacturing, 1) > 0 ? 1 : 0.80,
				FreeCarpentry = true,
				GatherSpeed = ClanHas(UpgradeType.clan_upgrade_gatherers) ? 0 : 5,
				PotionTime = (Benefit(UpgradeType.upgrade_responsible_drinking, 1) > 0 ? 1 : 1.10) *
				             (ClanHas(UpgradeType.clan_upgrade_bigger_bottles) ? 1 : 1.25),
			};
		}

		// Astronomical and otherworldly things are left out of doubling and saving effects by the game.
		private static bool TopTier(Item item) {
			var name = item != null ? item.Name : null;
			return name != null && (name.StartsWith("astronomical_") || name.StartsWith("otherworldly_"));
		}

		private static void Prepare(Il2CppSystem.Collections.Generic.Dictionary<TaskType, Il2CppSystem.Collections.Generic.Dictionary<int, JobTask>> tasks) {
			Potions.Clear();
			_knowledgeActive = false;
			try { _knowledgeActive = PlayerData.Instance.Potions.EffectIsActive(PotionType.AncientKnowledge); }
			catch { /* treated as not running */ }
			IdleLog.Info($"Find profitable skill: potion of ancient knowledge running: {_knowledgeActive}.");
			AddPotion(PotionType.Forgery, 10, 0, 180);
			AddPotion(PotionType.Trickery, 25, 0, 600);
			// With the "Last negotiation" upgrade its effect is permanent, and already in the shop prices.
			var negotiationForFree = false;
			try {
				var owned = Upgrades.UpgradeManager.Instance;
				negotiationForFree = owned != null && owned.IsUnlocked(UpgradeType.upgrade_last_negotiation);
			} catch { /* counted as a potion */ }
			if (!negotiationForFree) AddPotion(PotionType.Negotiation, 0, 5, 600);
			AddPotion(PotionType.AncientKnowledge, 0, 50, 600);

			// Guardian's mallet: a plank on top of the log. Which plank comes from the carpentry task that uses the log.
			PlankOfLog.Clear();
			try {
				if (tasks.TryGetValue(TaskType.Carpentry, out var carpentry) && carpentry != null)
					foreach (var pair in carpentry) {
						var task = pair.Value;
						if (task == null || task.Costs == null || task.Costs.Length != 1 || task.Costs[0] == null) continue;
						if (ItemDatabase.ItemList.TryGetValue(task.ItemReward, out var plank) && plank != null &&
						    plank.Name != null && plank.Name.Contains("plank"))
							PlankOfLog[task.Costs[0].Item] = plank;
					}
			} catch { /* no planks counted */ }

			ReadUpgrades();
		}

		private static void AddPotion(PotionType type, double chance, double strength, int seconds) {
			Item item = null;
			foreach (var candidate in ItemDatabase.ItemList._values)
				if (candidate != null && candidate.PotionType == type && candidate.CosmeticScrollEffect == ItemEffectType.None) {
					item = candidate;
					break;
				}
			if (item == null) return;
			// The game's own numbers where it has them.
			try {
				var all = PotionDataDatabase.PotionsByType;
				if (all != null && all.TryGetValue(type, out var data) && data != null) {
					if (data.ChanceOfTriggeringEffect > 0) chance = data.ChanceOfTriggeringEffect;
					if (data.EffectStrengthPercentage > 0) strength = data.EffectStrengthPercentage;
				}
			} catch { /* the numbers above */ }
			// How long one lasts for this player: asked of the game, so upgrades that make potions
			// last longer (Responsible drinking, the clan's Potioneering) are in it.
			if (item.PotionEffectDurationSeconds > 0) seconds = item.PotionEffectDurationSeconds;
			try {
				var lasts = PlayerData.Instance.Potions.GetPotionDurationSecondsWithBoosts(item, 1);
				if (lasts > 0) seconds = lasts;
			} catch { /* the plain duration */ }
			var potion = new Potion { Type = type, ItemId = item.ItemId, Name = GearAdvisor.ItemName(item), Chance = chance, Strength = strength };
			if (seconds > 0 && BuyCost(item, false, out var price) && price > 0) potion.CostPerSecond = price / seconds;
			Potions[type] = potion;
		}

		private static SkillGear GearFor(Skill skill, Dictionary<Skill, SkillGear> cache) {
			if (cache.TryGetValue(skill, out var gear)) return gear;
			gear = new SkillGear();
			cache[skill] = gear;
			try {
				GearAdvisor.MaxSkillExtras(skill, out gear.BestDouble, out _);
				gear.BestEnchant = GearAdvisor.MaxEnchantPct();
				var data = PlayerData.Instance;
				var advice = GearAdvisor.Evaluate(new GearContext { Mode = GearMode.Skilling, Skill = skill });
				if (advice == null) return gear;
				// A boost of x% takes x% off the time of an action (the game's own task stats show
				// 32 an hour becoming 80 with +60%).
				gear.WornPct = Math.Min(advice.WornValue, 90);
				gear.OwnedPct = Math.Min(Math.Max(advice.BestValue, gear.WornPct), 90);
				gear.BestPct = Math.Min(Math.Max(gear.OwnedPct, GearAdvisor.MaxSkillPct(skill)), 90);
				foreach (var slot in advice.Slots) {
					var wearing = slot.Current;
					if (wearing != null && slot.Label == null && wearing.EnchantmentBoost > 0f) {
						try { if (data.Enchantments.ItemHasSkillEnchantment(wearing.ItemId, skill)) gear.WornEnchant += wearing.EnchantmentBoost; }
						catch { /* not counted */ }
					}
					var item = slot.Best;
					if (item == null || slot.Label != null) continue;
					if (item.EnchantmentBoost > 0f) {
						try { if (data.Enchantments.ItemHasSkillEnchantment(item.ItemId, skill)) gear.OwnedEnchant += item.EnchantmentBoost; }
						catch { /* not counted */ }
					}
					if (slot.Slot == EquipmentSlot.Gloves && item.AssociatedSkill == skill && item.TriggerEffects != null)
						for (var i = 0; i < item.TriggerEffects.Length; i++) {
							var effect = item.TriggerEffects[i];
							if (effect != null && effect.TriggerType == ItemEffectTriggerType.DoubleLoot)
								gear.OwnedDouble = Math.Max(gear.OwnedDouble, effect.TriggerChancePercentage);
						}
					if (slot.Slot == EquipmentSlot.RightHand && item.Name != null) {
						if (item.Name.Contains("brewspoon")) gear.OwnedSpoon = true;
						if (item.Name.Contains("mallet")) gear.OwnedMallet = true;
					}
				}
				if (!_loggedCalibration) {
					_loggedCalibration = true;
					IdleLog.Info($"Find profitable skill: {skill} gear worn +{gear.WornPct:0.#}%, best owned " +
					             $"+{gear.OwnedPct:0.#}%, best in the game +{gear.BestPct:0.#}%.");
				}
			} catch { /* as worn now */ }
			return gear;
		}

		private static bool CanDouble(JobTask task) {
			try {
				return TaskMultiplicationRules.CanReceiveMultiplicationEffects(task.Name, task.IdentifiableType,
					task.IsSymbolTask, task.BuiltStorageType != StorageType.None);
			} catch { return true; }
		}

		private static bool Gathering(JobTask task, List<Ingredient> ingredients) {
			try { return task.IsHarvestingTask(); }
			catch { return ingredients.Count == 0; }
		}

		/// <summary>
		/// One task with one set of gear: the profit of an action and how long it takes, with every
		/// potion that pays for itself (and none that doesn't).
		/// </summary>
		private static void Work(JobTask task, TaskType type, Item reward, List<Ingredient> ingredients,
			double secondsNow, bool reducedByGame, SkillGear gear, bool best,
			out double perAction, out double seconds, out string potions, out Breakdown record) {
			double plankExtra = 0, spoon = 1;
			var lineCosts = new List<double>();
			var boosts = best ? _all : _own;
			var pct = best ? gear.BestPct : gear.OwnedPct;
			var enchant = best ? gear.BestEnchant : gear.OwnedEnchant;
			var amount = Math.Max(1, task.ItemAmount);
			var topTier = TopTier(reward);
			var rewardName = reward.Name ?? "";
			var shop = ShopPrice(reward) * boosts.Shop * (rewardName.Contains("plank") ? boosts.PlankShop : 1);
			var each = Math.Max(SaleValue(reward), shop);

			double made = amount * each;
			var doubling = best ? gear.BestDouble : gear.OwnedDouble;
			var crafted = task.Skill == Skill.Smithing || task.Skill == Skill.Crafting;
			if (doubling > 0 && CanDouble(task) && !(topTier && crafted)) made *= 1 + doubling / 100.0;
			// Upgrades that double what is gathered, or give more arrows.
			if (type == TaskType.Woodcutting) made *= 1 + boosts.Logs / 100.0;
			else if (type == TaskType.Fishing) made *= 1 + boosts.Fish / 100.0;
			else if (type == TaskType.Foraging) made *= 1 + boosts.Forage / 100.0;
			else if (type == TaskType.Crafting && reward.EquipmentSlot == EquipmentSlot.Ammunition) made *= 1 + boosts.Arrows / 100.0;
			if (task.Skill == Skill.Woodcutting && (best || gear.OwnedMallet) &&
			    PlankOfLog.TryGetValue(reward.ItemId, out var plank))
				{ plankExtra = 0.10 * amount * SaleValue(plank); made += plankExtra; }

			double spent = 0, bars = 0;
			foreach (var ingredient in ingredients) {
				var cost = ingredient.Each * ingredient.Amount;
				var name = ingredient.Item != null && ingredient.Item.Name != null ? ingredient.Item.Name : "";
				if (type == TaskType.Smelting && ingredient.Ore && !ingredient.TopTier) cost *= 1 - boosts.Smelt / 100.0;
				if (type == TaskType.Farming && name.Contains("seed")) cost *= 1 - boosts.Seeds / 100.0;
				if (type == TaskType.Crafting && name.Contains("flax") && !rewardName.StartsWith("astronomical_")) cost *= boosts.Flax;
				if (type == TaskType.Carpentry && boosts.FreeCarpentry && ingredient.Item != null &&
				    ingredient.Item.ItemId == ItemDatabase.GOLD_ITEM_ID) cost = 0;
				spent += cost;
				lineCosts.Add(cost);
				if (type == TaskType.Smithing && ingredient.Bar && !ingredient.TopTier) bars += cost;
			}
			// Guardian's brewing spoon: 10% fewer ingredients for potions (unless the game already took it off).
			if (task.Skill == Skill.Brewing && spent > 0 && !reducedByGame && (best || gear.OwnedSpoon)) { spent *= 0.90; spoon = 0.90; }

			var gathering = Gathering(task, ingredients);
			if (gathering) pct = Math.Min(90, pct + boosts.GatherSpeed);
			var plain = made - spent;
			// The game's time already has a running potion of ancient knowledge in it. Take it out,
			// so the potion is only counted when it is chosen (and paid for) below.
			var worn = gear.WornPct;
			if (_knowledgeActive && gear.WornEnchant > 0 && task.BaseTime > 0f &&
			    Potions.TryGetValue(PotionType.AncientKnowledge, out var running)) {
				var withPotion = Math.Min(90, worn + gear.WornEnchant * running.Strength / 100.0);
				var implied = 100.0 * (1 - secondsNow * 1000.0 / task.BaseTime);
				if (Math.Abs(implied - withPotion) < Math.Abs(implied - worn)) worn = withPotion;
			}
			var plainSeconds = secondsNow * (100 - pct) / (100 - worn);

			// What each potion adds to an action, or takes off its time.
			var gains = new Dictionary<PotionType, double>();
			if (bars > 0 && Potions.TryGetValue(PotionType.Forgery, out var forgery)) gains[forgery.Type] = bars * forgery.Chance / 100.0;
			if (shop > 0 && gathering && Potions.TryGetValue(PotionType.Trickery, out var trickery))
				gains[trickery.Type] = amount * shop * trickery.Chance / 100.0;
			if (!best && shop > 0 && each <= shop + 0.5 && Potions.TryGetValue(PotionType.Negotiation, out var negotiation))
				gains[negotiation.Type] = amount * shop * negotiation.Strength / 100.0;
			var faster = 1.0;
			if (enchant > 0 && Potions.TryGetValue(PotionType.AncientKnowledge, out var knowledge)) {
				var boosted = Math.Min(90, pct + enchant * knowledge.Strength / 100.0);
				faster = (100 - boosted) / (100 - pct);
				if (faster < 0.999) gains[knowledge.Type] = 0;
			}

			// Take a potion only if an hour with it, paid for, beats an hour without.
			var chosen = new List<Potion>();
			double extra = 0, upkeep = 0, time = plainSeconds;
			double PerHour(double gain, double cost, double secs) => (plain + gain - cost * secs) / secs;
			foreach (var pair in gains) {
				var potion = Potions[pair.Key];
				if (potion.CostPerSecond <= 0) continue;
				var keep = potion.CostPerSecond / boosts.PotionTime;
				var newTime = potion.Type == PotionType.AncientKnowledge ? time * faster : time;
				if (PerHour(extra + pair.Value, upkeep + keep, newTime) <= PerHour(extra, upkeep, time) + 1e-9) continue;
				extra += pair.Value;
				upkeep += keep;
				time = newTime;
				chosen.Add(potion);
			}

			// The ones left out, with what adding each to the rest would do, for the details.
			var rejected = new List<KeyValuePair<string, double[]>>();
			foreach (var pair in gains) {
				var potion = Potions[pair.Key];
				if (chosen.Contains(potion)) continue;
				if (potion.CostPerSecond <= 0) { rejected.Add(new KeyValuePair<string, double[]>(potion.Name, null)); continue; }
				var keep = potion.CostPerSecond / boosts.PotionTime;
				var newTime = potion.Type == PotionType.AncientKnowledge ? time * faster : time;
				var hourly = (PerHour(extra + pair.Value, upkeep + keep, newTime) - PerHour(extra, upkeep, time)) * 3600;
				var perAct = (plain + extra + pair.Value - (upkeep + keep) * newTime) - (plain + extra - upkeep * time);
				rejected.Add(new KeyValuePair<string, double[]>(potion.Name, new[] { hourly, perAct }));
			}

			seconds = time;
			perAction = plain + extra - upkeep * time;
			potions = null;
			foreach (var potion in chosen) potions = (potions == null ? "with " : potions + ", ") + potion.Name;
			record = new Breakdown {
				Amount = amount, Each = each, ToShop = each <= shop + 0.5, Shop = shop, Made = made, PlankExtra = plankExtra,
				Spent = spent, Spoon = spoon, Extra = extra, Upkeep = upkeep * time, Seconds = time,
				PerAction = perAction, Potions = potions, Lines = ingredients, LineCosts = lineCosts,
				Rejected = rejected,
			};
		}

		private static Entry Judge(PlayerData data, TaskManager manager, TaskType type, JobTask task,
			Dictionary<Skill, SkillGear> gearBySkill) {
			if (task == null || task.Disabled || task.Hidden || task.ItemReward <= 0) return null;
			if (task.Skill == Skill.None || task.BaseTime <= 0f) return null;
			if (!ItemDatabase.ItemList.TryGetValue(task.ItemReward, out var reward) || reward == null) return null;
			if (SaleValue(reward) <= 0) return null;

			// The prices only hold while there is stock to buy and someone buying. What is made
			// only has that limit when it is worth more on the market than in the game shop.
			var holds = long.MaxValue;
			if (!reward.CanNotBeTraded && Prices.TryGetValue(reward.ItemId, out var rewardPrice) &&
			    SaleValue(reward) > ShopPrice(reward) + 0.5)
				// How many can be sold: the buy orders now, or what changed hands today if that is known.
				holds = Math.Max(rewardPrice.BuyVolume, rewardPrice.DayVolume) / Math.Max(1, task.ItemAmount);

			// Ingredients, as the game counts them with the player's upgrades.
			var ingredients = new List<Ingredient>();
			long canMake = -1;
			var reducedByGame = false;
			var costs = task.Costs;
			if (costs != null)
				for (var i = 0; i < costs.Length; i++) {
					var cost = costs[i];
					if (cost == null || cost.Amount <= 0) continue;
					var amount = cost.Amount;
					try { amount = Math.Max(1, manager.GetAdjustedItemCost(type, cost.Item, cost.Amount)); }
					catch { /* the plain amount */ }
					if (amount < cost.Amount) reducedByGame = true;
					ItemDatabase.ItemList.TryGetValue(cost.Item, out var ingredient);
					long owned;
					if (cost.Item == ItemDatabase.GOLD_ITEM_ID)
						owned = (long)Il2CppSystem.Decimal.ToDouble(data.Inventory.Gold);
					else {
						try { owned = TaskQueuePopup.GetOwnedAmount(task, cost.Item, ingredient); }
						catch { owned = ingredient != null ? data.Inventory.GetItemAmount(ingredient, false, false, false) : 0; }
					}
					if (!BuyCost(ingredient, owned >= amount, out var each)) return null;
					var name = ingredient != null && ingredient.Name != null ? ingredient.Name : "";
					ingredients.Add(new Ingredient {
						Item = ingredient, Amount = amount, Each = each,
						Owned = owned >= amount, Ore = name.EndsWith("_ore"), Bar = name.EndsWith("_bar"), TopTier = TopTier(ingredient),
					});
					var actions = owned / amount;
					canMake = canMake < 0 ? actions : Math.Min(canMake, actions);
					if (cost.Item != ItemDatabase.GOLD_ITEM_ID) {
						var stock = owned;
						if (ingredient != null && Prices.TryGetValue(ingredient.ItemId, out var stockPrice)) stock += stockPrice.SellVolume;
						holds = Math.Min(holds, stock / amount);
					}
				}

			double secondsNow;
			try { secondsNow = TaskQueuePopup.GetTaskTimeMs(task) / 1000.0; }
			catch { secondsNow = 0; }
			if (secondsNow <= 0) {
				try { secondsNow = manager.GetTaskTimeWithModifiers(task.Skill, task.BaseTime) / 1000.0; }
				catch { secondsNow = task.BaseTime / 1000.0; }
			}
			if (secondsNow <= 0) return null;

			var gear = GearFor(task.Skill, gearBySkill);
			Work(task, type, reward, ingredients, secondsNow, reducedByGame, gear, false,
				out var profit, out var seconds, out var potions, out var detail);
			Work(task, type, reward, ingredients, secondsNow, reducedByGame, gear, true,
				out var profitBest, out var secondsBest, out var potionsBest, out var detailBest);
			if (profit <= 0 && profitBest <= 0) return null;

			var skills = data.Skills;
			var level = skills.GetLevel(task.Skill);
			string needs = null;
			if (level < task.LevelRequirement) needs = GearAdvisor.SkillName(task.Skill) + " " + task.LevelRequirement;
			var extra = task.AdditionalLevelRequirements;
			if (extra != null)
				for (var i = 0; i < extra.Length; i++) {
					var requirement = extra[i];
					if (requirement == null || skills.GetLevel(requirement.Skill) >= requirement.Level) continue;
					needs = (needs == null ? "" : needs + ", ") + GearAdvisor.SkillName(requirement.Skill) + " " + requirement.Level;
				}
			var unlocked = needs == null;
			if (unlocked) {
				try { unlocked = TaskQueuePopup.IsUnlocked(task); } catch { /* by level only */ }
				try { unlocked &= PlayerRealMoneyPurchases.Instance == null || PlayerRealMoneyPurchases.Instance.AllowedToTrainSkill(type); }
				catch { /* allowed as far as we know */ }
				if (!unlocked) needs = "Locked";
			}

			return new Entry {
				Task = task, Reward = reward, Name = GearAdvisor.ItemName(reward), Skill = task.Skill, SkillLevel = level,
				Unlocked = unlocked, CanMake = canMake, PerAction = profit, PerActionBest = profitBest,
				Seconds = seconds, SecondsBest = secondsBest, Potions = potions, PotionsBest = potionsBest,
				Detail = detail, DetailBest = detailBest,
				Needs = needs, Holds = Math.Max(1, holds),
			};
		}

		#endregion

		#region The details shown when the mouse is on a row

		// How a row's profit was put together, kept so it can be explained.
		private class Breakdown {
			public int Amount;
			public double Each;          // what one of the product counts for
			public bool ToShop;          // counted at the game shop's price
			public double Shop;          // what the game shop pays for one
			public double Made;          // everything an action brings in
			public double PlankExtra;    // part of Made that doesn't depend on the product's price
			public double Spent;         // materials, after savings
			public double Spoon = 1;     // share of the materials still used with the brewing spoon
			public double Extra;         // what the potions add
			public double Upkeep;        // what the potions cost per action
			public double Seconds, PerAction;
			public string Potions;
			public List<Ingredient> Lines = new List<Ingredient>();
			public List<double> LineCosts = new List<double>();
			// Potions that were tried and left out: the change per hour and per action, or null if unpriced.
			public List<KeyValuePair<string, double[]>> Rejected = new List<KeyValuePair<string, double[]>>();

			public double Factor => Amount * Each > 0 ? (Made - PlankExtra) / (Amount * Each) : 1;

			/// <summary>The price of one product at which an action earns the given amount.</summary>
			public double PriceFor(double earning) {
				var per = Amount * Factor;
				return per > 0 ? (earning + Spent + Upkeep - PlankExtra - Extra) / per : 0;
			}
		}

		private static readonly Dictionary<int, MarketInfo> Depth = new Dictionary<int, MarketInfo>();
		private static readonly List<KeyValuePair<RectTransform, Entry>> ShownRows = new List<KeyValuePair<RectTransform, Entry>>();
		private static RectTransform _tip;
		private static TextMeshProUGUI _tipText;
		private static Entry _tipFor;
		private static bool _tipBest, _tipPremium;

		private static void Hover() {
			if (_tip == null) return;
			Entry found = null, next = null;
			var mouse = (Vector2)Input.mousePosition;
			for (var i = 0; i < ShownRows.Count; i++) {
				var row = ShownRows[i].Key;
				if (row == null || !RectTransformUtility.RectangleContainsScreenPoint(row, mouse, null)) continue;
				found = ShownRows[i].Value;
				next = i + 1 < ShownRows.Count ? ShownRows[i + 1].Value : null;
				break;
			}
			if (found == null) {
				if (_tip.gameObject.activeSelf) _tip.gameObject.SetActive(false);
				_tipFor = null;
				return;
			}
			if (found != _tipFor) {
				_tipFor = found;
				_tipText.text = Describe(found, next, _tipBest, _tipPremium);
				var height = Mathf.Min(_tipText.preferredHeight, 900f) + 24f;
				_tip.sizeDelta = new Vector2(_tip.sizeDelta.x, height);
				PopupStyle.Dress(_tip);
			}
			if (!_tip.gameObject.activeSelf) _tip.gameObject.SetActive(true);
			_tip.SetAsLastSibling();

			// Beside the mouse, kept inside the window.
			var root = _root.GetComponent<RectTransform>();
			if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, mouse, null, out var at)) return;
			var bounds = root.rect;
			var size = _tip.sizeDelta;
			var x = at.x + 18f;
			var y = at.y - 18f;
			if (x + size.x > bounds.xMax - 8f) x = at.x - 18f - size.x;
			if (x < bounds.xMin + 8f) x = bounds.xMin + 8f;
			if (y - size.y < bounds.yMin + 8f) y = bounds.yMin + 8f + size.y;
			if (y > bounds.yMax - 8f) y = bounds.yMax - 8f;
			_tip.anchoredPosition = new Vector2(x, y);
		}

		private static long Wanted(MarketInfo info, double atLeast) {
			long total = 0;
			if (info != null) foreach (var level in info.BuyLevels) if (level.Price >= atLeast) total += level.Volume;
			return total;
		}

		private static long OnSale(MarketInfo info, double atMost) {
			long total = 0;
			if (info != null) foreach (var level in info.SellLevels) if (level.Price <= atMost) total += level.Volume;
			return total;
		}

		private static string Whole(double value) => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);

		private static string Describe(Entry entry, Entry next, bool best, bool premium) {
			var d = best ? entry.DetailBest : entry.Detail;
			if (d == null) return entry.Name;
			var text = new System.Text.StringBuilder();
			var perHour = 3600.0 / d.Seconds;

			text.Append("<b><size=18>").Append(entry.Name).Append("</size></b>  <color=").Append(Dim).Append('>')
				.Append(GearAdvisor.SkillName(entry.Skill)).Append(" level ").Append(entry.Task.LevelRequirement).Append("</color>\n");

			// What an action brings in and costs.
			var priced = d.ToShop ? "sold to the game shop" : _instantSale ? "sold to the best buy order" : "at the day's average";
			text.Append("\n<b>One action</b>\n");
			text.Append("Makes ").Append(d.Amount).Append(" x ").Append(Whole(d.Each)).Append(" (").Append(priced).Append(')');
			if (d.Factor > 1.0005)
				text.Append(", +").Append(((d.Factor - 1) * 100).ToString("0.#", CultureInfo.InvariantCulture))
					.Append("% from doubling");
			text.Append(":  <color=").Append(Good).Append(">+").Append(Whole(d.Made - d.PlankExtra)).Append("</color>\n");
			if (d.PlankExtra > 0.5)
				text.Append("Planks from the guardian's mallet:  <color=").Append(Good).Append(">+").Append(Whole(d.PlankExtra)).Append("</color>\n");

			for (var i = 0; i < d.Lines.Count; i++) {
				var line = d.Lines[i];
				var cost = d.LineCosts[i] * d.Spoon;
				var name = line.Item != null ? GearAdvisor.ItemName(line.Item) : "Gold";
				var gold = line.Item != null && line.Item.ItemId == ItemDatabase.GOLD_ITEM_ID;
				text.Append(Whole(line.Amount)).Append(" x ").Append(name);
				if (!gold) text.Append(" at ").Append(Whole(line.Each)).Append(line.Owned ? " (yours)" : " (to buy)");
				text.Append(":  <color=").Append(Warn).Append(">-").Append(Whole(cost)).Append("</color>");
				// The price of this material at which the action stops paying, the others staying put.
				var used = line.Each * line.Amount > 0 ? cost / (line.Each * line.Amount) : 0;
				if (!gold && used > 0 && d.PerAction > 0) {
					line.Limit = line.Each + d.PerAction / (line.Amount * used);
					text.Append("  <color=").Append(Dim).Append(">worth it up to ").Append(Whole(line.Limit)).Append(" each</color>");
				}
				text.Append('\n');
			}
			if (d.Potions != null) {
				text.Append(char.ToUpperInvariant(d.Potions[0])).Append(d.Potions.Substring(1)).Append(":  ");
				if (d.Extra > 0.5) text.Append("<color=").Append(Good).Append(">+").Append(Whole(d.Extra)).Append("</color>  ");
				text.Append("<color=").Append(Warn).Append(">-").Append(Whole(d.Upkeep)).Append("</color> to keep running\n");
			}
			foreach (var left in d.Rejected) {
				text.Append("<color=").Append(Dim).Append(">Not used: ").Append(left.Key);
				if (left.Value == null) text.Append(", it has no price on the market right now.");
				else {
					var change = premium ? left.Value[0] : left.Value[1];
					text.Append(" would ").Append(change < 0 ? "lose " : "add only ").Append(Whole(Math.Abs(change)))
						.Append(premium ? " an hour" : " an action").Append(" after its cost.");
				}
				text.Append("</color>\n");
			}
			text.Append("<b>Profit: ").Append(Whole(d.PerAction)).Append("</b> an action");
			if (premium)
				text.Append(", ").Append(d.Seconds.ToString("0.#", CultureInfo.InvariantCulture)).Append(" s each = <b>")
					.Append(Whole(d.PerAction * perHour)).Append("</b> an hour");
			text.Append('\n');

			// Where it stops being worth it.
			double beats = 0;
			text.Append("\n<b>Limits</b>\n");
			// Never below what the game shop pays: under that, the shop is the better buyer.
			var shopFloor = d.Shop > 0 && d.Shop >= d.PriceFor(0);
			var floor = Math.Max(d.PriceFor(0), d.Shop);
			if (!d.ToShop)
				text.Append("Sell for at least <b>").Append(Whole(Math.Ceiling(floor))).Append("</b> each")
					.Append(shopFloor ? ": that is what the game shop pays.\n" : ", below that it loses money.\n");
			if (next != null) {
				var other = best ? next.DetailBest : next.Detail;
				if (other != null) {
					var mine = premium ? d.PerAction * perHour : d.PerAction;
					var theirs = premium ? other.PerAction * 3600.0 / other.Seconds : other.PerAction;
					var unit = premium ? " an hour" : " an action";
					text.Append("Ahead of ").Append(next.Name).Append(" by <b>").Append(Whole(mine - theirs)).Append("</b>").Append(unit);
					if (theirs > 0) text.Append(" (").Append((mine / theirs).ToString("0.#", CultureInfo.InvariantCulture)).Append(" times as much)");
					text.Append(".\n");
					if (!d.ToShop) {
						beats = Math.Max(d.PriceFor(premium ? theirs / perHour : theirs), d.Shop);
						text.Append("It stays ahead while it sells for <b>").Append(Whole(beats)).Append("</b> or more.\n");
					}
				}
			}

			// How much of it the market can take.
			text.Append("\n<b>How long it lasts</b>\n");
			if (d.ToShop) text.Append("The game shop buys any amount at this price.\n");
			else {
				Depth.TryGetValue(entry.Reward.ItemId, out var info);
				var made = perHour * d.Amount * d.Factor;
				if (info != null) {
					text.Append(Whole(info.TradeVolume1Day)).Append(" sold today across the whole market");
					if (premium) text.Append("; an hour of this makes ").Append(Whole(made));
					text.Append(".\n");
					if (premium && made * 24 > info.TradeVolume1Day && info.TradeVolume1Day > 0)
						text.Append("<color=").Append(Warn).Append(">Around the clock you would make ")
							.Append((made * 24 / info.TradeVolume1Day).ToString("0.#", CultureInfo.InvariantCulture))
							.Append(" times what the market traded today, so this price won't hold if you sell it all.</color>\n");
					text.Append("Buy orders now: ").Append(Whole(Wanted(info, floor)))
						.Append(shopFloor ? " wanted at the game shop's price or more" : " wanted at a price that still makes a profit");
					if (beats > 0) text.Append(", ").Append(Whole(Wanted(info, beats))).Append(" at a price that still beats ").Append(next.Name);
					text.Append(".\n");
					if (info.HighestBuy > 0)
						text.Append("Selling straight to the best buy order (").Append(Whole(info.HighestBuy)).Append(") makes <b>")
							.Append(Whole(d.PerAction - (d.Each - info.HighestBuy) * d.Amount * d.Factor)).Append("</b> an action.\n");
				}
			}
			// Materials still to buy: how much is listed at a price that keeps the action paying.
			long covered = long.MaxValue;
			string scarce = null;
			foreach (var line in d.Lines) {
				if (line.Owned || line.Item == null || line.Limit <= 0) continue;
				if (!Depth.TryGetValue(line.Item.ItemId, out var info) || info == null) continue;
				var actions = (long)(OnSale(info, line.Limit) / Math.Max(1, line.Amount));
				if (actions < covered) { covered = actions; scarce = GearAdvisor.ItemName(line.Item); }
			}
			if (scarce != null)
				text.Append("Materials on sale at a price worth paying cover about <b>").Append(Whole(covered))
					.Append("</b> actions (").Append(scarce).Append(" runs out first).\n");
			if (!best && entry.CanMake > 0)
				text.Append("You have materials for ").Append(Whole(entry.CanMake)).Append(" actions.\n");

			return text.ToString().TrimEnd('\n');
		}

		private static void BuildTip() {
			_tip = NewRect("Detail", _root.transform);
			_tip.anchorMin = _tip.anchorMax = new Vector2(0.5f, 0.5f);
			_tip.pivot = new Vector2(0, 1);
			_tip.sizeDelta = new Vector2(720, 300);
			var back = _tip.gameObject.AddComponent<Image>();
			back.color = new Color(0.08f, 0.07f, 0.11f, 0.98f);
			back.raycastTarget = false;
			_tipText = CraftCalculatorPopup.Text("Text", _tip, "", 15, TextAlignmentOptions.TopLeft);
			Stretch(_tipText.rectTransform, 14, 12, 14, 12);
			_tipText.richText = true;
			_tipText.enableWordWrapping = true;
			_tip.gameObject.SetActive(false);
		}

		#endregion

		#region The window

		public static void Show() {
			if (_root == null) Build();
			_root.SetActive(true);
			_root.transform.SetAsLastSibling();
			_loggedError = false;
			LoadPrices(false);
		}

		public static void Hide() {
			_request++;
			_loading = false;
			if (_root != null) _root.SetActive(false);
		}

		private static string Gold(double value) => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);

		private static void Rebuild() {
			if (_root == null) return;
			for (var i = _rows.childCount - 1; i >= 0; i--) Object.Destroy(_rows.GetChild(i).gameObject);
			ShownRows.Clear();
			_tipFor = null;
			if (_tip != null) _tip.gameObject.SetActive(false);
			for (var i = 0; i < TabImages.Length; i++)
				if (TabImages[i] != null) TabImages[i].color = (int)_view == i ? ChosenButton : NeutralButton;
			_sellLabel.text = _instantSale ? "Prices: right now" : "Prices: day's average";
			_thinLabel.text = _hideThin ? "Thin markets: hidden" : "Thin markets: shown";
			_materialsLabel.text = _onlyWithMaterials ? "Materials: only what I have" : "Materials: buying is fine";
			_materialsLabel.transform.parent.gameObject.SetActive(_view != View.Best);

			var premium = Premium();
			_hourHeading.text = premium ? "Profit / hour" : "";
			_noteHeading.text = _view == View.Best ? "You still need" : "Materials";

			if (_loading) { _status.text = "Reading the market prices..."; Fit(1); return; }
			if (_error != null) { _status.text = "<color=" + Warn + ">" + _error + "</color>"; Fit(1); return; }

			var all = Calculate();
			var best = _view == View.Best;
			var shown = new List<Entry>();
			var anyUnderCap = false;
			foreach (var entry in all) {
				// A margin on one or two rare items is a trade, not something to skill at for an hour.
				if (_hideThin && entry.Holds < 3600.0 / (best ? entry.SecondsBest : entry.Seconds)) continue;
				if (best) { if (entry.PerActionBest > 0) shown.Add(entry); continue; }
				if (!entry.Unlocked || entry.PerAction <= 0) continue;
				if (_onlyWithMaterials && entry.CanMake == 0) continue;
				if (_view == View.Leveling) {
					if (entry.SkillLevel >= LevelCap) continue;
					anyUnderCap = true;
				}
				shown.Add(entry);
			}

			// With premium the order is by the hour; without it, by the action.
			double Rate(Entry e) => premium ? PerHour(e, best) : best ? e.PerActionBest : e.PerAction;
			shown.Sort((a, b) => Rate(b).CompareTo(Rate(a)));
			if (shown.Count > MaxRows) shown.RemoveRange(MaxRows, shown.Count - MaxRows);

			string about;
			switch (_view) {
				case View.Leveling:
					about = "The most profitable tasks you can do now in skills that are still under level " + LevelCap + ".";
					break;
				case View.Available:
					about = "The most profitable tasks you can do now, in any skill.";
					break;
				default:
					about = "The most profitable skilling tasks in the game, as if you had every level" +
					        ", the best gear in the game for each skill, and every upgrade bought, yours and your clan's.";
					break;
			}
			about += premium
				? "  Ranked by profit per hour."
				: "  Ranked by profit per action. <color=" + Dim + ">Hourly figures belong to the game's premium task " +
				  "stats, so they show here only with premium.</color>";
			if (shown.Count == 0) {
				about += "\n<color=" + Warn + ">" + (_view == View.Leveling && !anyUnderCap && !_onlyWithMaterials
					? "Every skill with a profitable task is already at the cap."
					: _onlyWithMaterials && !best
						? "Nothing profitable with the materials you have. Try \"buying is fine\"."
						: "Nothing profitable at these prices" + (_hideThin ? " that the market can keep up for an hour." : ".")) + "</color>";
			}
			// The price list for all items can be minutes behind (an offer that is long gone still
			// shows in it). Before anything is shown, the items behind the top results are looked up
			// one by one, which is current, and the list is worked out again with those.
			var unchecked_ = new HashSet<int>();
			foreach (var entry in shown) {
				if (!Checked.Contains(entry.Reward.ItemId)) unchecked_.Add(entry.Reward.ItemId);
				var costs = entry.Task.Costs;
				for (var i = 0; costs != null && i < costs.Length; i++)
					if (costs[i] != null && costs[i].Item != ItemDatabase.GOLD_ITEM_ID && !Checked.Contains(costs[i].Item))
						unchecked_.Add(costs[i].Item);
			}
			if (shown.Count > 0)
				foreach (var potion in Potions.Values)
					if (!Checked.Contains(potion.ItemId)) unchecked_.Add(potion.ItemId);
			if (unchecked_.Count > 0) {
				_status.text = "Checking the current offers for the top results...";
				Fit(1);
				if (_checking) return;
				_checking = true;
				var request = _request;
				MarketDepth.Fetch(unchecked_, (infos, fetchError) => {
					_checking = false;
					if (request != _request) return;
					foreach (var id in unchecked_) {
						Checked.Add(id);   // also when it couldn't be read, so this can't go round forever
						if (!infos.TryGetValue(id, out var info) || info == null) continue;
						Depth[id] = info;
						Prices[id] = new MarketPrice {
							Sell = info.LowestSell, SellVolume = info.SellLevels.Count > 0 ? info.SellLevels[0].Volume : 0,
							Buy = info.HighestBuy, BuyVolume = info.BuyLevels.Count > 0 ? info.BuyLevels[0].Volume : 0,
							DayVolume = info.TradeVolume1Day,
							Average = info.Average1Day,
						};
					}
					Rebuild();
				});
				return;
			}
			_status.text = about;

			_tipBest = best;
			_tipPremium = premium;
			for (var i = 0; i < shown.Count; i++) AddRow(i, shown[i], premium, best);
			Fit(Math.Max(shown.Count, 1));
		}

		// An hour's profit, but never more actions than the market can supply and take at these prices.
		private static double PerHour(Entry entry, bool best) {
			var actions = 3600.0 / (best ? entry.SecondsBest : entry.Seconds);
			return (best ? entry.PerActionBest : entry.PerAction) * Math.Min(actions, entry.Holds);
		}

		private static void AddRow(int index, Entry entry, bool premium, bool best) {
			var row = NewRect("Row" + index, _rows);
			ShownRows.Add(new KeyValuePair<RectTransform, Entry>(row, entry));
			row.anchorMin = new Vector2(0, 1); row.anchorMax = new Vector2(1, 1); row.pivot = new Vector2(0.5f, 1);
			row.anchoredPosition = new Vector2(0, -index * RowHeight);
			row.sizeDelta = new Vector2(0, RowHeight - 2f);
			if (index % 2 == 0) {
				var stripe = row.gameObject.AddComponent<Image>();
				stripe.color = RowColor;
				stripe.raycastTarget = false;
			}

			Sprite sprite = null;
			try { sprite = entry.Reward.LoadSpriteFromResources(); } catch { /* no picture */ }
			var nameX = ColTask;
			if (sprite != null) {
				var icon = NewRect("Icon", row);
				icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0, 0.5f);
				icon.anchoredPosition = new Vector2(ColTask, 0);
				icon.sizeDelta = new Vector2(32, 32);
				var image = icon.gameObject.AddComponent<Image>();
				image.sprite = sprite;
				image.preserveAspect = true;
				image.raycastTarget = false;
				nameX += 38;
			}
			var amount = Math.Max(1, entry.Task.ItemAmount);
			var seconds = best ? entry.SecondsBest : entry.Seconds;
			var thin = entry.Holds < 3600.0 / seconds;
			// Under the name: the potions counted in, and a warning when the market is thin.
			var potions = best ? entry.PotionsBest : entry.Potions;
			var under = potions != null ? "<color=" + Dim + ">" + potions + "</color>" : "";
			if (thin)
				under += (under.Length > 0 ? "  " : "") + "<color=" + Warn + ">prices hold for about " +
				         entry.Holds.ToString("N0", CultureInfo.InvariantCulture) + (entry.Holds == 1 ? " action" : " actions") +
				         "</color>";
			Cell(row, nameX, ColSkill - nameX - 8, (amount > 1 ? amount + " x " : "") + entry.Name +
				(under.Length > 0 ? "\n<size=13>" + under + "</size>" : ""));
			Cell(row, ColSkill, ColHour - ColSkill - 8,
				GearAdvisor.SkillName(entry.Skill) + " <color=" + Dim + ">lv " + entry.Task.LevelRequirement + "</color>");

			if (premium)
				Cell(row, ColHour, ColAction - ColHour - 8,
					"<b><color=" + Good + ">" + Gold(PerHour(entry, best)) + "</color></b>");
			Cell(row, ColAction, ColTime - ColAction - 8, Gold(best ? entry.PerActionBest : entry.PerAction));
			Cell(row, ColTime, ColNote - ColTime - 8,
				"<color=" + Dim + ">" + seconds.ToString("0.#", CultureInfo.InvariantCulture) + " s</color>");

			string note;
			if (best) note = entry.Needs == null ? "<color=" + Good + ">You can do this</color>"
				: "<color=" + Warn + ">" + entry.Needs + "</color>";
			else if (entry.CanMake < 0) note = "<color=" + Dim + ">None needed</color>";
			else if (entry.CanMake == 0) note = "<color=" + Warn + ">Need to buy</color>";
			else note = "<color=" + Good + ">Enough for " + entry.CanMake.ToString("N0", CultureInfo.InvariantCulture) + "</color>";
			Cell(row, ColNote, PanelWidth - ColNote - 16 - 76, note);

			// Puts the task's materials on the to-do list, at the prices worked out here.
			var detail = best ? entry.DetailBest : entry.Detail;
			if (detail == null || detail.Lines.Count == 0 || !global::IdlePlus.Todo.TodoList.Enabled) return;
			var actions = Math.Max(1, Math.Min(1000, entry.Holds));
			var add = MakeButton("AddToList", row, "+ List", () => {
				foreach (var line in detail.Lines) {
					if (line.Item == null || line.Amount <= 0) continue;
					global::IdlePlus.Todo.TodoList.AddTotal(line.Item, (long)Math.Ceiling(line.Amount * actions), line.Each > 0 ? (long)Math.Ceiling(line.Each) : 0);
				}
			});
			add.anchorMin = add.anchorMax = add.pivot = new Vector2(1, 0.5f);
			add.anchoredPosition = new Vector2(-12, 0);
			add.sizeDelta = new Vector2(70, 30);
			var addText = add.GetComponentInChildren<TextMeshProUGUI>(true);
			if (addText != null) addText.fontSize = 15;
		}

		private static void Cell(RectTransform row, float x, float width, string text) {
			var label = CraftCalculatorPopup.Text("Text", row, text, 16, TextAlignmentOptions.Left);
			var rect = label.rectTransform;
			rect.anchorMin = new Vector2(0, 0); rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 0.5f);
			rect.anchoredPosition = new Vector2(x, 0);
			rect.sizeDelta = new Vector2(width, 0);
			label.richText = true;
			label.enableWordWrapping = false;
			label.overflowMode = TextOverflowModes.Ellipsis;
			label.lineSpacing = -20f;
		}

		// As tall as its rows need, and shrunk when the game window is too small for it.
		private static void Fit(int rows) {
			var height = FixedHeight + rows * RowHeight;
			_panel.sizeDelta = new Vector2(PanelWidth, height);
			_rows.sizeDelta = new Vector2(0, rows * RowHeight);
			var screen = _root.GetComponent<RectTransform>().rect;
			var scale = 1f;
			if (screen.height > 1f) scale = Mathf.Min(scale, (screen.height - 24f) / height);
			if (screen.width > 1f) scale = Mathf.Min(scale, (screen.width - 24f) / PanelWidth);
			_panel.localScale = Vector3.one * Mathf.Max(0.4f, scale);
		}

		private static void Build() {
			_root = new GameObject("IdlePlusProfitFinder");
			PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30000;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = NewRect("Dim", _root.transform);
			Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = DimColor;
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			_panel = NewRect("Panel", _root.transform);
			_panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0.5f);
			_panel.sizeDelta = new Vector2(PanelWidth, FixedHeight + MaxRows * RowHeight);
			_panel.gameObject.AddComponent<Image>().color = PanelColor;

			var header = NewRect("Header", _panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = HeaderColor;
			var title = CraftCalculatorPopup.Text("Title", header, "Find profitable skill", 26, TextAlignmentOptions.Left);
			Stretch(title.rectTransform, 20, 0, 70, 0);
			title.fontStyle = FontStyles.Bold;
			var close = MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			// The three lists.
			var names = new[] { "While leveling", "Available now", "Best possible" };
			for (var i = 0; i < names.Length; i++) {
				var view = (View)i;
				var tab = MakeButton("Tab" + i, _panel, names[i], () => { _view = view; Rebuild(); });
				TopLeft(tab, 20 + i * 190, -64, 180, 40);
				tab.GetComponentInChildren<TextMeshProUGUI>().fontSize = 18;
				TabImages[i] = tab.GetComponent<Image>();
			}

			var refresh = MakeButton("Refresh", _panel, "Refresh", () => LoadPrices(true));
			TopLeft(refresh, PanelWidth - 20 - 120, -64, 120, 40);
			refresh.GetComponentInChildren<TextMeshProUGUI>().fontSize = 18;
			var sell = MakeButton("Sell", _panel, "", () => { _instantSale = !_instantSale; Rebuild(); });
			TopLeft(sell, PanelWidth - 20 - 120 - 10 - 230, -64, 230, 40);
			_sellLabel = sell.GetComponentInChildren<TextMeshProUGUI>();
			_sellLabel.fontSize = 17;
			var materials = MakeButton("Materials", _panel, "", () => { _onlyWithMaterials = !_onlyWithMaterials; Rebuild(); });
			TopLeft(materials, PanelWidth - 20 - 120 - 10 - 230 - 10 - 250, -64, 250, 40);
			_materialsLabel = materials.GetComponentInChildren<TextMeshProUGUI>();
			_materialsLabel.fontSize = 17;

			_status = CraftCalculatorPopup.Text("Status", _panel, "", 17, TextAlignmentOptions.TopLeft);
			TopLeft(_status.rectTransform, 20, -114, PanelWidth - 40 - 260, 74);
			var thin = MakeButton("Thin", _panel, "", () => { _hideThin = !_hideThin; Rebuild(); });
			TopLeft(thin, PanelWidth - 20 - 250, -114, 250, 40);
			_thinLabel = thin.GetComponentInChildren<TextMeshProUGUI>();
			_thinLabel.fontSize = 17;
			_status.richText = true;
			_status.enableWordWrapping = true;

			Heading("Makes", ColTask);
			Heading("Skill", ColSkill);
			_hourHeading = Heading("Profit / hour", ColHour);
			Heading("Profit / action", ColAction);
			Heading("Time", ColTime);
			_noteHeading = Heading("Materials", ColNote);

			_rows = NewRect("Rows", _panel);
			_rows.anchorMin = new Vector2(0, 1); _rows.anchorMax = new Vector2(1, 1); _rows.pivot = new Vector2(0.5f, 1);
			_rows.anchoredPosition = new Vector2(0, -222);
			_rows.sizeDelta = new Vector2(0, MaxRows * RowHeight);

			var foot = CraftCalculatorPopup.Text("Foot", _panel,
				"Idle Plus only shows this, it never starts or queues a task. Profit is what an action makes minus its " +
				"materials, with the best gear you own and any potion that pays for itself. Materials you have count at " +
				"what they sell for, ones you must buy at the cheapest listing. Prices move: check the market first.",
				14, TextAlignmentOptions.BottomLeft);
			foot.rectTransform.anchorMin = new Vector2(0, 0); foot.rectTransform.anchorMax = new Vector2(1, 0);
			foot.rectTransform.pivot = new Vector2(0.5f, 0);
			foot.rectTransform.offsetMin = new Vector2(20, 12);
			foot.rectTransform.offsetMax = new Vector2(-20, 64);
			foot.enableWordWrapping = true;
			foot.color = new Color(0.63f, 0.66f, 0.72f, 1f);
			BuildTip();
		}

		private static TextMeshProUGUI Heading(string text, float x) {
			var heading = CraftCalculatorPopup.Text("Heading", _panel, text, 15, TextAlignmentOptions.Left);
			TopLeft(heading.rectTransform, x, -192, 240, 26);
			heading.fontStyle = FontStyles.Bold;
			heading.color = new Color(0.63f, 0.66f, 0.72f, 1f);
			return heading;
		}

		private static RectTransform NewRect(string name, Transform parent) {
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

		private static RectTransform MakeButton(string name, Transform parent, string label, Action onClick) {
			var rect = NewRect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = NeutralButton;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Find profitable skill button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 20, TextAlignmentOptions.Center);
			Stretch(text.rectTransform);
			return rect;
		}

		#endregion
	}
}
