using System;
using System.Collections.Generic;
using System.Globalization;
using Databases;
using IdleMMOServer.Scripts.Shared.Combat;
using IdleMMOServer.Scripts.Shared.Data.Items;
using Player;
using Scripts.Content;
using Scripts.Shared.Data.Content.MasteryCapes;
using Scripts.Shared.Data.Content.Skills;
using Tasks;

namespace IdlePlus.BestInSlot {

	public enum GearMode { Skilling, Melee, Archery, Magic }

	/// <summary>What the gear is being judged for.</summary>
	public class GearContext {
		public GearMode Mode;
		public Skill Skill;          // skilling only
		public JobTask Task;         // the running task, when judging for it
		public string TaskName;
		// Judge against this gear (a saved loadout) in place of what is worn.
		public Dictionary<EquipmentSlot, Item> Instead;
		public string InsteadName;

		public bool Combat => Mode != GearMode.Skilling;

		public string Key => Mode + ":" + Skill + ":" + (Task != null ? Task.TaskId : -1) + ":" + (Instead != null ? InsteadName + Instead.Count : "");
	}

	public class SlotAdvice {
		public EquipmentSlot Slot;
		public string Label;         // shown instead of the slot's name, when set
		public Item Current;
		public string CurrentNote;
		public Item Best;            // best you own; same as Current when nothing better
		public bool Helps;           // Best does something for this skill or style (not just left on)
		public bool Swap;
		public string SwapNote;
		public Item Upgrade;         // better still, not owned (or not enchanted yet)
		public string UpgradeText;
		public string UpgradeNote;
	}

	public class GearAdvice {
		public GearContext Context;
		public readonly List<SlotAdvice> Slots = new List<SlotAdvice>();
		public string Summary;
		public int Swaps;
		public double WornValue;     // skilling: the percentage worn now; combat: the damage estimate
		public double BestValue;     // the same for the best set owned
		public int Upgrades;
	}

	/// <summary>
	/// Compares what the player wears with what they own and with what the game
	/// has, using only the items' own numbers. Read-only: it looks at the
	/// inventory, the equipment and the item list, and changes nothing.
	///
	/// Skilling: the percentages an item gives to the skill (tool, outfit, cape,
	/// enchantments) are added up.
	/// Combat: an estimate of damage over time for the attack style,
	/// (strength + 64) x (accuracy + 64) / attack speed, with the percentage
	/// boosts of capes and enchantments and the weapon's bonus against the
	/// monster being fought. Defence only decides between equal choices.
	/// </summary>
	public static partial class GearAdvisor {

		public static readonly EquipmentSlot[] Slots = {
			EquipmentSlot.Head, EquipmentSlot.Cape, EquipmentSlot.Amulet, EquipmentSlot.Body, EquipmentSlot.Legs,
			EquipmentSlot.Gloves, EquipmentSlot.Boots, EquipmentSlot.RightHand, EquipmentSlot.LeftHand,
			EquipmentSlot.Ammunition, EquipmentSlot.Jewellery, EquipmentSlot.Bracelet, EquipmentSlot.Earrings,
			EquipmentSlot.Belt, EquipmentSlot.Pet,
		};

		public static readonly Skill[] SkillingSkills = {
			Skill.Woodcutting, Skill.Mining, Skill.Fishing, Skill.Foraging, Skill.Farming, Skill.Crafting,
			Skill.Carpentry, Skill.Smithing, Skill.Cooking, Skill.Brewing, Skill.Agility, Skill.Plundering,
			Skill.Enchanting, Skill.Invocation,
		};

		// The game's general bonus against a monster that is weak to the attack style.
		private const float WeaknessDamagePct = 20f;
		private const float WeaknessDefencePct = 20f;
		private const int UnarmedInterval = 3000;

		public static string SlotName(EquipmentSlot slot) {
			switch (slot) {
				case EquipmentSlot.RightHand: return "Main hand";
				case EquipmentSlot.LeftHand: return "Off hand";
				case EquipmentSlot.Jewellery: return "Ring";
				case EquipmentSlot.Ammunition: return "Ammunition";
				default: return slot.ToString();
			}
		}

		public static string SkillName(Skill skill) => skill == Skill.Rigour ? "Attack" : skill.ToString();

		public static string ModeName(GearContext context) =>
			context.Mode == GearMode.Skilling ? SkillName(context.Skill) : context.Mode.ToString();

		public static string ItemName(Item item) {
			if (item == null) return "Nothing";
			try {
				var name = item.GetLocalizedName(false, false);
				if (!string.IsNullOrEmpty(name)) return name;
			} catch (Exception) { /* fall through */ }
			return item.Name;
		}

		/// <summary>The context for the task that is running now, or null when idle.</summary>
		public static GearContext ForActiveTask() {
			// Fights are kept apart from the other tasks.
			try {
				var fights = global::Combat.CombatStateManager.Instance;
				if (fights != null && fights.IsInCombat) {
					var enemy = fights.ActiveTask;
					if (enemy != null)
						return new GearContext { Mode = EquippedStyle(), Task = enemy, TaskName = EnemyName(enemy) };
				}
			} catch { /* not fighting as far as we can tell */ }

			var manager = TaskManager.Instance;
			var active = manager != null ? manager.ActiveTask : null;
			var task = active != null ? active.Task : null;
			if (task == null) return null;

			var context = new GearContext { Task = task };
			try { if (active._nameText != null) context.TaskName = active._nameText.text; } catch { /* no name */ }

			var combat = false;
			try { combat = task.IsCombatTask(); } catch { /* decided by the skill below */ }
			if (!combat && Array.IndexOf(SkillingSkills, task.Skill) < 0) combat = true;
			if (!combat) {
				context.Mode = GearMode.Skilling;
				context.Skill = task.Skill;
				return context;
			}
			context.Mode = EquippedStyle();
			return context;
		}

		internal static string EnemyName(JobTask enemy) {
			var key = enemy.Name;
			if (string.IsNullOrEmpty(key)) return null;
			try {
				var name = LocalizationManager.GetLocalizedValue(key, Language.English);
				if (!string.IsNullOrEmpty(name) && !name.Contains("_")) return name;
			} catch { /* made readable below */ }
			var words = key.Replace('_', ' ');
			return char.ToUpperInvariant(words[0]) + words.Substring(1);
		}

		/// <summary>The combat style of the weapon in hand.</summary>
		public static GearMode EquippedStyle() {
			try {
				var style = PlayerData.Instance.Equipment.GetAttackStyle();
				if (style == AttackStyle.Archery) return GearMode.Archery;
				if (style == AttackStyle.Magic) return GearMode.Magic;
			} catch { /* melee */ }
			return GearMode.Melee;
		}

		#region What an item gives

		private struct Gives {
			public float Acc, Str, AccPct, DmgPct;   // combat
			public float Pct;                        // skilling
			public float Def;                        // decides between equals
			public float Special;                    // skilling gloves' chance of double loot
			public float Mult;                       // bonus against this monster (0 = none)
			public int Interval;                     // weapon: attack speed in ms
			public bool Stacks;                      // guardian's tool: adds to the toolbelt's tool
		}

		private class Run {
			public GearContext Context;
			public PlayerData Data;
			public HashSet<Skill> Enchantable = new HashSet<Skill>();
			public bool QuestMonster;
		}

		private static int CapeTier(Item item) {
			try { if (int.TryParse(item.ExtractMasteryCapeTier(), out var tier)) return tier; } catch { /* by name */ }
			var name = item.Name ?? "";
			var at = name.LastIndexOf('_');
			return at >= 0 && int.TryParse(name.Substring(at + 1), out var parsed) ? parsed : 0;
		}

		/// <summary>The percentage an item gives to one skill.</summary>
		private static float SkillPct(Run run, Item item, Skill skill, bool potential) {
			var pct = 0f;
			var boost = item.SkillBoost;
			if (boost != null && boost.Skill == skill) pct += boost.BoostPercentage;
			// The completionist cape counts as every mastery cape of its tier (5% a tier).
			if (item.MasteryCapeType == MasteryCapeType.Completionist) pct += 5f * CapeTier(item);
			if (item.EnchantmentBoost > 0f) {
				bool has;
				if (potential) has = run.Enchantable.Count == 0 || run.Enchantable.Contains(skill);
				else {
					try { has = run.Data.Enchantments.ItemHasSkillEnchantment(item.ItemId, skill); }
					catch { has = false; }
				}
				if (has) pct += item.EnchantmentBoost;
			}
			return pct;
		}

		private static Gives Of(Run run, Item item, bool potential) {
			var gives = new Gives();
			if (item == null) return gives;
			var context = run.Context;

			if (!context.Combat) {
				gives.Pct = SkillPct(run, item, context.Skill, potential);
				var effects = item.TriggerEffects;
				if (effects != null && item.AssociatedSkill == context.Skill)
					for (var i = 0; i < effects.Length; i++)
						if (effects[i] != null && effects[i].TriggerType == ItemEffectTriggerType.DoubleLoot)
							gives.Special += effects[i].TriggerChancePercentage;
				if (IsBuffTool(item, context.Skill)) gives.Special += item.ProcChance;
				gives.Stacks = IsGuardianTool(item);
				return gives;
			}

			gives.Def = item.DefenceBonus + item.ArcheryDefenceBonus + item.MagicDefenceBonus;
			switch (context.Mode) {
				case GearMode.Melee:
					gives.Acc = item.AccuracyBonus;
					gives.Str = item.StrengthBonus;
					gives.AccPct = SkillPct(run, item, Skill.Rigour, potential);
					gives.DmgPct = SkillPct(run, item, Skill.Strength, potential);
					break;
				case GearMode.Archery:
					gives.Acc = item.ArcheryAccuracyBonus;
					gives.Str = item.ArcheryStrengthBonus;
					gives.AccPct = gives.DmgPct = SkillPct(run, item, Skill.Archery, potential);
					break;
				default:
					gives.Acc = item.MagicAccuracyBonus;
					gives.Str = item.MagicStrengthBonus;
					gives.AccPct = gives.DmgPct = SkillPct(run, item, Skill.Magic, potential);
					break;
			}

			if (item.EquipmentSlot == EquipmentSlot.RightHand) gives.Interval = item.AttackInterval;
			// A bonus against the monster being fought can sit on a shield as well as on a weapon.
			gives.Mult = WeaponBonus(run, item);
			return gives;
		}

		/// <summary>
		/// A guardian's tool: no speed of its own, but an extra effect for its skill. Worth holding
		/// when a toolbelt already uses the normal tool from the inventory.
		/// </summary>
		// The belts that use tools from the inventory: every belt does.
		private static bool IsToolbelt(Item item) {
			if (item == null || item.EquipmentSlot != EquipmentSlot.Belt) return false;
			return true; // any belt carries the tools, once the upgrade is bought
		}

		private static bool _saidToolbelt;

		// The skills each step of the toolbelt upgrade adds, in the order the steps are bought.
		private static List<List<Skill>> ToolbeltSteps() {
			var steps = new List<List<Skill>>();
			try {
				var table = ToolbeltHandler.TOOLBELT_SKILLS;
				if (table == null) return steps;
				var keys = new List<int>();
				foreach (var pair in table) keys.Add(pair.Key);
				keys.Sort();
				foreach (var key in keys) {
					var skills = new List<Skill>();
					var listed = table[key];
					for (var i = 0; listed != null && i < listed.Length; i++) skills.Add(listed[i]);
					steps.Add(skills);
				}
			} catch { /* none known */ }
			return steps;
		}

		private static bool IsToolbeltSkill(Skill skill) {
			foreach (var step in ToolbeltSteps()) if (step.Contains(skill)) return true;
			return false;
		}

		// Whether the toolbelt upgrade bought so far covers this skill.
		private static bool ToolbeltCovers(Skill skill) {
			try {
				var manager = Upgrades.UpgradeManager.Instance;
				var type = IdleMMOServer.Scripts.Shared.Upgrades.UpgradeType.upgrade_toolbelt;
				var bought = manager != null && manager.IsUnlocked(type) ? Math.Max(1, manager.GetNextTier(type)) : 0;
				var steps = ToolbeltSteps();
				if (!_saidToolbelt) {
					_saidToolbelt = true;
					var text = new System.Text.StringBuilder();
					for (var i = 0; i < steps.Count; i++) text.Append(i > 0 ? "; " : "").Append(i + 1).Append(": ").Append(string.Join(",", steps[i]));
					global::IdlePlus.Utilities.IdleLog.Info($"Toolbelt: {bought} of {steps.Count} steps bought. Steps: {text}");
				}
				for (var i = 0; i < steps.Count && i < bought; i++)
					if (steps[i].Contains(skill)) return true;
			} catch { /* treated as not covered */ }
			return false;
		}

		private static bool IsGuardianTool(Item item) =>
			item != null && item.IsTool && item.Name != null && item.Name.StartsWith("guardians_");

		private static bool IsBuffTool(Item item, Skill skill) {
			if (item == null || !item.IsTool || item.ProcChance <= 0) return false;
			if (item.AssociatedSkill == skill) return true;
			var requirement = item.LevelRequirement;
			return requirement != null && requirement.Skill == skill;
		}

		/// <summary>How much more a weapon does against the monster being fought (1 = nothing extra).</summary>
		private static float WeaponBonus(Run run, Item weapon) {
			var task = run.Context.Task;
			if (task == null) return 1f;
			var mult = 1f;
			try {
				var weakness = weapon.WeaponMonsterWeakness;
				if (weakness != null && weakness.WeakMonsters != null && weakness.DamageBoost > 0) {
					var monsters = weakness.WeakMonsters;
					for (var i = 0; i < monsters.Length; i++)
						if (monsters[i] == task.TaskId) { mult *= 1f + weakness.DamageBoost / 100f; break; }
				}
				if (weapon.EquipmentSlot != EquipmentSlot.RightHand) return mult;
				if (weapon.Style != AttackStyle.None && task.IsWeakToStyle(weapon.Style)) {
					mult *= (1f + WeaknessDamagePct / 100f) * (1f + WeaknessDefencePct / 200f);
					if (weapon.ExtraBoostAgainstWeakEnemiesPercentage > 0)
						mult *= 1f + weapon.ExtraBoostAgainstWeakEnemiesPercentage / 100f;
				}
				if (run.QuestMonster && weapon.ExtraBoostPercentageAgainstQuestMonsters > 0)
					mult *= 1f + weapon.ExtraBoostPercentageAgainstQuestMonsters / 100f;
			} catch { /* no bonus known */ }
			return mult;
		}

		private static bool WeaponFits(GearMode mode, Item weapon) {
			if (weapon == null) return true;
			switch (mode) {
				case GearMode.Archery: return weapon.Style == AttackStyle.Archery;
				case GearMode.Magic: return weapon.Style == AttackStyle.Magic;
				case GearMode.Melee: return weapon.Style != AttackStyle.Archery && weapon.Style != AttackStyle.Magic;
				default: return true;
			}
		}

		/// <summary>The worth of a whole set: a percentage for skilling, estimated damage over time for combat.</summary>
		private static double Value(Run run, Dictionary<EquipmentSlot, Gives> set, float toolbeltPct) {
			if (!run.Context.Combat) {
				double pct = 0;
				foreach (var pair in set) {
					var own = pair.Value.Pct;
					// A guardian's tool in hand adds to the tool the belt uses; a normal tool replaces it.
					if (pair.Key == EquipmentSlot.RightHand) {
						if (pair.Value.Stacks) own += toolbeltPct;
						else if (toolbeltPct > own) own = toolbeltPct;
					}
					pct += own;
				}
				if (!set.ContainsKey(EquipmentSlot.RightHand)) pct += toolbeltPct;
				return pct;
			}

			double acc = 0, str = 0, accPct = 0, dmgPct = 0, mult = 1;
			var interval = UnarmedInterval;
			foreach (var pair in set) {
				var g = pair.Value;
				acc += g.Acc; str += g.Str; accPct += g.AccPct; dmgPct += g.DmgPct;
				if (g.Mult > 0) mult *= g.Mult;
				if (pair.Key == EquipmentSlot.RightHand && g.Interval > 0) interval = g.Interval;
			}
			return Math.Max(1, str + 64) * Math.Max(1, acc + 64) * (1 + accPct / 100) * (1 + dmgPct / 100) * mult
			       / interval;
		}

		private static float Tie(Run run, Dictionary<EquipmentSlot, Gives> set) {
			var total = 0f;
			foreach (var pair in set) total += run.Context.Combat ? pair.Value.Def : pair.Value.Special;
			return total;
		}

		// Clearly better, or as good with more of the tie-breaker (defence / double loot).
		private static bool Better(double value, float tie, double thanValue, float thanTie) {
			var margin = Math.Max(Math.Abs(thanValue) * 1e-4, 1e-6);
			if (value > thanValue + margin) return true;
			return value >= thanValue - margin && tie > thanTie + 0.5f;
		}

		#endregion

		#region The item list

		private static readonly Dictionary<EquipmentSlot, List<Item>> Catalogue = new Dictionary<EquipmentSlot, List<Item>>();
		private static readonly Dictionary<int, Item> BaseOfEnchanted = new Dictionary<int, Item>();
		private static int _catalogueCount = -1;

		private static void LoadCatalogue() {
			var all = ItemDatabase.ItemList;
			if (all == null || all.Count == _catalogueCount) return;
			Catalogue.Clear();
			BaseOfEnchanted.Clear();
			foreach (var item in all._values) {
				if (item == null || item.EquipmentSlot == EquipmentSlot.None) continue;
				if (item.EnchantedVersionItemId > 0) BaseOfEnchanted[item.EnchantedVersionItemId] = item;
				// Only things a player can still get, and no skins or test items.
				if (item.Discontinued || item.Unobtainable) continue;
				if (item.CosmeticScrollEffect != ItemEffectType.None) continue;
				if (item.Category == ItemCategory.Pets) continue;
				if (item.StrengthBonus > 5000 || item.DefenceBonus > 5000) continue;
				if (!Catalogue.TryGetValue(item.EquipmentSlot, out var list))
					Catalogue[item.EquipmentSlot] = list = new List<Item>();
				list.Add(item);
			}
			_catalogueCount = all.Count;
		}

		private static bool Meets(Run run, Item item) {
			var skills = run.Data.Skills;
			if (item.MasteryCapeType == MasteryCapeType.Completionist) {
				var needed = 80 + 10 * CapeTier(item);
				foreach (Skill skill in Enum.GetValues(typeof(Skill))) {
					if (skill == Skill.None) continue;
					if (skills.GetLevel(skill) < needed) return false;
				}
				return true;
			}
			var requirement = item.LevelRequirement;
			if (requirement == null || requirement.Level <= 0 || requirement.Skill == Skill.None) return true;
			return skills.GetLevel(requirement.Skill) >= requirement.Level;
		}

		#endregion

		/// <summary>
		/// The most any gear in the game gives to a skill, whatever the player's levels:
		/// best tool, a guardian's tool on top where it has a percentage, outfit, cape,
		/// and jewellery enchanted for the skill.
		/// </summary>
		public static float MaxSkillPct(Skill skill) {
			var data = PlayerData.Instance;
			if (data == null) return 0f;
			LoadCatalogue();
			var run = new Run { Context = new GearContext { Mode = GearMode.Skilling, Skill = skill }, Data = data };
			var total = 0f;
			foreach (var slot in Slots) {
				if (slot == EquipmentSlot.Pet || slot == EquipmentSlot.LeftHand) continue;
				if (!Catalogue.TryGetValue(slot, out var items)) continue;
				float best = 0f, guardian = 0f;
				foreach (var item in items) {
					var pct = SkillPct(run, item, skill, true);
					if (slot == EquipmentSlot.RightHand) {
						if (!item.IsTool) continue;
						if (IsGuardianTool(item)) { if (pct > guardian) guardian = pct; continue; }
					}
					if (pct > best) best = pct;
				}
				total += best + guardian;
			}
			return total;
		}

		/// <summary>
		/// The best extras any gear in the game has for a skill: the gloves' chance of double
		/// loot and a guardian's tool's chance (both in percent, 0 when there is none).
		/// </summary>
		public static void MaxSkillExtras(Skill skill, out float doubleLoot, out float toolChance) {
			doubleLoot = 0f;
			toolChance = 0f;
			LoadCatalogue();
			if (Catalogue.TryGetValue(EquipmentSlot.Gloves, out var gloves))
				foreach (var item in gloves) {
					var effects = item.TriggerEffects;
					if (effects == null || item.AssociatedSkill != skill) continue;
					for (var i = 0; i < effects.Length; i++)
						if (effects[i] != null && effects[i].TriggerType == ItemEffectTriggerType.DoubleLoot &&
						    effects[i].TriggerChancePercentage > doubleLoot)
							doubleLoot = effects[i].TriggerChancePercentage;
				}
			if (Catalogue.TryGetValue(EquipmentSlot.RightHand, out var tools))
				foreach (var item in tools)
					if (IsBuffTool(item, skill) && item.ProcChance > toolChance) toolChance = item.ProcChance;
		}

		/// <summary>The most that enchanted gear adds to a skill: the best enchanted piece of every slot.</summary>
		public static float MaxEnchantPct() {
			LoadCatalogue();
			var total = 0f;
			foreach (var pair in Catalogue) {
				var best = 0f;
				foreach (var item in pair.Value) if (item.EnchantmentBoost > best) best = item.EnchantmentBoost;
				total += best;
			}
			return total;
		}

		/// <summary>Judges the player's gear for a context. Returns null when the game isn't ready.</summary>
		public static GearAdvice Evaluate(GearContext context) {
			var data = PlayerData.Instance;
			if (data == null || data.Equipment == null || data.Inventory == null || data.Skills == null) return null;
			LoadCatalogue();

			var run = new Run { Context = context, Data = data };
			try {
				var skills = PlayerEnchantments.GetEnchantableSkillTypes();
				if (skills != null) for (var i = 0; i < skills.Count; i++) run.Enchantable.Add(skills[i]);
			} catch { /* treated as: anything can be enchanted */ }
			if (context.Combat && context.Task != null) {
				try { run.QuestMonster = data.Quests != null && data.Quests.EnemyIsPartOfAnActiveQuest(context.Task); }
				catch { /* not a quest monster as far as we know */ }
			}

			// What is worn, and what is owned and wearable, by slot.
			var current = new Dictionary<EquipmentSlot, Item>();
			var owned = new Dictionary<EquipmentSlot, List<Item>>();
			var ownedIds = new HashSet<int>();
			foreach (var slot in Slots) {
				owned[slot] = new List<Item>();
				try {
					if (!data.Equipment.TryGetItemInEquipmentSlot(slot, out var worn) || worn == null) continue;
					if (context.Instead == null) current[slot] = worn;
					owned[slot].Add(worn);
					ownedIds.Add(worn.ItemId);
				} catch { /* slot not in use */ }
			}
			var hasPetSlot = owned[EquipmentSlot.Pet].Count > 0;
			if (context.Instead != null)
				foreach (var pair in context.Instead)
					if (pair.Value != null && owned.ContainsKey(pair.Key)) {
						current[pair.Key] = pair.Value;
						if (ownedIds.Add(pair.Value.ItemId)) owned[pair.Key].Add(pair.Value);
					}
			var bag = data.Inventory.InventoryItems;
			if (bag != null)
				for (var i = 0; i < bag.Length; i++) {
					var entry = bag[i];
					var item = entry != null ? entry.Item : null;
					if (item == null || entry.ItemAmount <= 0) continue;
					if (!owned.TryGetValue(item.EquipmentSlot, out var list)) continue;
					if (!ownedIds.Add(item.ItemId)) continue;
					if (item.EquipmentSlot == EquipmentSlot.Pet) hasPetSlot = true;
					if (Meets(run, item)) list.Add(item);
				}

			// A toolbelt uses the tools in the inventory by itself.
			var toolbelt = 0f;
			Item beltTool = null;
			Item beltItem = null;           // the toolbelt the set needs, when the belt does the work
			var beltNotBought = false;      // a toolbelt is owned, but not the upgrade for this skill
			var wornBeltWorks = false;
			if (!context.Combat) {
				var beltWorks = false;
				try { beltWorks = ToolbeltHandler.CanApplyToolbeltToCurrentTask(context.Skill); }
				catch { beltWorks = false; }
				wornBeltWorks = beltWorks;
				// The belt need not be worn now: owning one, with the upgrade for this skill, is enough
				// for the set to use it.
				current.TryGetValue(EquipmentSlot.Belt, out var wornBelt);
				var wornIsToolbelt = IsToolbelt(wornBelt);
				Item ownedBelt = wornIsToolbelt ? wornBelt : null;
				if (ownedBelt == null)
					foreach (var belt in owned[EquipmentSlot.Belt])
						if (IsToolbelt(belt) && (ownedBelt == null || belt.BaseValue > ownedBelt.BaseValue)) ownedBelt = belt;
				if ((!wornIsToolbelt || context.Instead != null) && ownedBelt != null) beltWorks = ToolbeltCovers(context.Skill);
				if (context.Instead != null) wornBeltWorks = wornIsToolbelt && beltWorks;
				if (beltWorks) beltItem = ownedBelt;
				else if (ownedBelt != null && IsToolbeltSkill(context.Skill)) beltNotBought = true;
				if (beltWorks) {
					try { toolbelt = ToolbeltHandler.GetBoostPercentageFromToolbelt(context.Skill, null); }
					catch { toolbelt = 0f; }
				}
				// With the belt and its upgrade, the best tool owned works from the inventory, so the
				// hand is free for something else. That includes the tool held now, once it is put away.
				if (beltWorks) {
					foreach (var tool in owned[EquipmentSlot.RightHand]) {
						if (!tool.IsTool || IsGuardianTool(tool)) continue;
						var pct = SkillPct(run, tool, context.Skill, false);
						if (pct > toolbelt || (beltTool == null && pct > 0f && pct >= toolbelt)) {
							toolbelt = pct;
							beltTool = tool;
						}
					}
					if (beltTool == null && toolbelt > 0f) {
						try { beltTool = ToolbeltHandler.GetBestToolAvailableFromInventoryForTask(context.Skill, null); }
						catch { beltTool = null; }
					}
				}
			}

			var wornGives = new Dictionary<EquipmentSlot, Gives>();
			foreach (var pair in current) wornGives[pair.Key] = Of(run, pair.Value, false);
			var wornValue = Value(run, wornGives, wornBeltWorks ? toolbelt : 0f);

			// The best set from what is owned, starting from what is worn so equal choices stay put.
			var best = new Dictionary<EquipmentSlot, Item>(current);
			var bestGives = new Dictionary<EquipmentSlot, Gives>(wornGives);
			for (var pass = 0; pass < 2; pass++) {
				if (context.Combat) PickHands(run, owned, best, bestGives);
				foreach (var slot in Slots) {
					if (context.Combat && slot == EquipmentSlot.RightHand) continue;
					if (slot == EquipmentSlot.LeftHand) {
						if (!context.Combat) continue;
						if (best.TryGetValue(EquipmentSlot.RightHand, out var weapon) && weapon.TwoHanded) continue;
					}
					PickSlot(run, slot, owned[slot], best, bestGives, toolbelt);
				}
			}
			if (beltItem != null) {
				best[EquipmentSlot.Belt] = beltItem;
				bestGives[EquipmentSlot.Belt] = Of(run, beltItem, false);
			}
			var bestValue = Value(run, bestGives, toolbelt);

			var advice = new GearAdvice { Context = context };
			foreach (var slot in Slots) {
				if (slot == EquipmentSlot.Pet && !hasPetSlot) continue;
				current.TryGetValue(slot, out var worn);
				best.TryGetValue(slot, out var pick);
				var entry = new SlotAdvice { Slot = slot, Current = worn, Best = pick };
				if (pick != null && bestGives.ContainsKey(slot)) {
					var does = bestGives[slot];
					entry.Helps = context.Combat || does.Pct > 0f || does.Special > 0f || (slot == EquipmentSlot.Belt && beltItem != null);
				}
				entry.Swap = (worn != null ? worn.ItemId : -1) != (pick != null ? pick.ItemId : -1);

				if (entry.Swap) {
					advice.Swaps++;
					entry.SwapNote = SwapNote(run, slot, current, wornGives, best, bestGives, toolbelt);
				} else if (!context.Combat && slot == EquipmentSlot.RightHand && worn != null && toolbelt > 0f &&
				           wornGives[slot].Stacks) {
					entry.CurrentNote = wornGives[slot].Pct > 0f
						? "+" + Pct(wornGives[slot].Pct) + " on top of your toolbelt's tool"
						: "Its extra effect, on top of your toolbelt's tool";
				}

				// The belt is part of the set whenever it is what makes the tools work.
				if (slot == EquipmentSlot.Belt && beltItem != null) {
					var what = beltTool != null ? "your " + ItemName(beltTool) : "your tools";
					if (entry.Swap) entry.SwapNote = "Needed: it makes " + what + " work from the inventory";
					else entry.CurrentNote = "Needed: it makes " + what + " work from the inventory";
				}
				if (slot == EquipmentSlot.RightHand && beltNotBought && pick != null && pick.IsTool && !entry.Swap && entry.CurrentNote == null)
					entry.CurrentNote = "Held: the toolbelt upgrade for " + SkillName(context.Skill) + " isn't bought";

				// The tool the belt uses from the inventory gets a line of its own under the hand;
				// a better normal tool is then that line's upgrade, not the hand's.
				var beltRow = slot == EquipmentSlot.RightHand && !context.Combat && beltTool != null && toolbelt > 0f &&
				              !(pick != null && pick.ItemId == beltTool.ItemId) &&
				              !(pick != null && !bestGives[slot].Stacks && bestGives[slot].Pct >= toolbelt);
				_guardianToolsOnly = beltRow;
				if (slot != EquipmentSlot.Pet) FindUpgrade(run, entry, ownedIds, best, bestGives, bestValue, toolbelt);
				_guardianToolsOnly = false;
				if (entry.Upgrade != null) advice.Upgrades++;

				// Leave out slots that have nothing to do with this skill.
				var matters = entry.Swap || entry.Upgrade != null || entry.CurrentNote != null;
				if (!matters && worn != null) {
					var g = wornGives[slot];
					matters = context.Combat || g.Pct > 0f || g.Special > 0f;
				}
				if (matters) advice.Slots.Add(entry);

				if (!beltRow) continue;
				var belt = new SlotAdvice {
					Slot = slot, Label = "Toolbelt tool", Current = beltTool, Best = beltTool,
					CurrentNote = "+" + Pct(toolbelt) + ", used from your inventory",
				};
				Item better = null;
				var betterPct = toolbelt;
				if (Catalogue.TryGetValue(EquipmentSlot.RightHand, out var tools))
					foreach (var tool in tools) {
						if (!tool.IsTool || IsGuardianTool(tool) || ownedIds.Contains(tool.ItemId)) continue;
						var pct = SkillPct(run, tool, context.Skill, false);
						if (pct <= betterPct + 0.005f || !Meets(run, tool)) continue;
						better = tool; betterPct = pct;
					}
				if (better != null) {
					belt.Upgrade = better;
					belt.UpgradeText = ItemName(better);
					belt.UpgradeNote = "+" + Pct(betterPct - toolbelt) +
					                   (better.CanNotBeTraded ? ", can't be bought from players" : "");
					advice.Upgrades++;
				}
				advice.Slots.Add(belt);
			}

			advice.WornValue = wornValue;
			advice.BestValue = bestValue;
			advice.Summary = Summary(context, wornValue, bestValue, advice);
			return advice;
		}

		private static void PickSlot(Run run, EquipmentSlot slot, List<Item> candidates,
			Dictionary<EquipmentSlot, Item> best, Dictionary<EquipmentSlot, Gives> gives, float toolbelt) {
			best.TryGetValue(slot, out var pick);
			var had = gives.TryGetValue(slot, out var pickGives);
			var pickValue = Value(run, gives, toolbelt);
			var pickTie = Tie(run, gives);

			// Taking the item off is a choice too: some armour lowers another style's accuracy.
			for (var i = -1; i < candidates.Count; i++) {
				var candidate = i < 0 ? null : candidates[i];
				if ((candidate != null ? candidate.ItemId : -1) == (pick != null ? pick.ItemId : -1)) continue;
				if (candidate == null && !run.Context.Combat) continue;
				var g = Of(run, candidate, false);
				if (candidate == null) gives.Remove(slot); else gives[slot] = g;
				var value = Value(run, gives, toolbelt);
				var tie = Tie(run, gives);
				if (Better(value, tie, pickValue, pickTie)) {
					pick = candidate; pickGives = g; had = candidate != null; pickValue = value; pickTie = tie;
				}
			}
			if (pick == null) { best.Remove(slot); gives.Remove(slot); }
			else { best[slot] = pick; gives[slot] = had ? pickGives : Of(run, pick, false); }
		}

		// The weapon and the off hand belong together: a two-handed weapon leaves no room for a shield.
		private static void PickHands(Run run, Dictionary<EquipmentSlot, List<Item>> owned,
			Dictionary<EquipmentSlot, Item> best, Dictionary<EquipmentSlot, Gives> gives) {
			best.TryGetValue(EquipmentSlot.RightHand, out var keptRight);
			best.TryGetValue(EquipmentSlot.LeftHand, out var keptLeft);
			var keptValue = Value(run, gives, 0f);

			var rights = new List<Item> { null };
			foreach (var weapon in owned[EquipmentSlot.RightHand])
				if (WeaponFits(run.Context.Mode, weapon)) rights.Add(weapon);
			var lefts = new List<Item> { null };
			lefts.AddRange(owned[EquipmentSlot.LeftHand]);

			var options = new List<(Item right, Item left, double value, float tie)>();
			double top = 0;
			foreach (var right in rights)
				foreach (var left in lefts) {
					if (right != null && right.TwoHanded && left != null) continue;
					Set(run, gives, EquipmentSlot.RightHand, right);
					Set(run, gives, EquipmentSlot.LeftHand, left);
					var value = Value(run, gives, 0f);
					options.Add((right, left, value, Tie(run, gives)));
					if (value > top) top = value;
				}

			// Close enough to the best (a faster or a heavier weapon is the player's call): keep it.
			var pickRight = keptRight; var pickLeft = keptLeft;
			if (keptValue < top * 0.97) {
				double pickValue = -1; var pickTie = float.MinValue;
				foreach (var option in options) {
					if (option.value < top * 0.99) continue;
					if (option.tie < pickTie || (Math.Abs(option.tie - pickTie) < 0.5f && option.value <= pickValue)) continue;
					pickRight = option.right; pickLeft = option.left; pickValue = option.value; pickTie = option.tie;
				}
			}
			Set(run, gives, EquipmentSlot.RightHand, pickRight);
			Set(run, gives, EquipmentSlot.LeftHand, pickLeft);
			SetItem(best, EquipmentSlot.RightHand, pickRight);
			SetItem(best, EquipmentSlot.LeftHand, pickLeft);
		}

		private static void Set(Run run, Dictionary<EquipmentSlot, Gives> gives, EquipmentSlot slot, Item item) {
			if (item == null) gives.Remove(slot); else gives[slot] = Of(run, item, false);
		}

		private static void SetItem(Dictionary<EquipmentSlot, Item> set, EquipmentSlot slot, Item item) {
			if (item == null) set.Remove(slot); else set[slot] = item;
		}

		private static string SwapNote(Run run, EquipmentSlot slot, Dictionary<EquipmentSlot, Item> current,
			Dictionary<EquipmentSlot, Gives> wornGives, Dictionary<EquipmentSlot, Item> best,
			Dictionary<EquipmentSlot, Gives> bestGives, float toolbelt) {
			// What this change alone does to what is worn now (both hands together).
			var trial = new Dictionary<EquipmentSlot, Gives>(wornGives);
			var hand = slot == EquipmentSlot.RightHand || slot == EquipmentSlot.LeftHand;
			foreach (var s in hand && run.Context.Combat
				         ? new[] { EquipmentSlot.RightHand, EquipmentSlot.LeftHand } : new[] { slot }) {
				if (bestGives.TryGetValue(s, out var g)) trial[s] = g; else trial.Remove(s);
			}
			var before = Value(run, wornGives, toolbelt);
			var after = Value(run, trial, toolbelt);

			if (!run.Context.Combat) {
				var gain = after - before;
				if (gain > 0.005) return "+" + Pct((float)gain) + " " + SkillName(run.Context.Skill).ToLowerInvariant();
				bestGives.TryGetValue(slot, out var picked);
				if (best.TryGetValue(slot, out var held) && IsBuffTool(held, run.Context.Skill))
					return "Its extra effect; your toolbelt keeps using your tool";
				return picked.Special > 0f ? Pct(picked.Special) + " chance of double loot" : null;
			}

			if (slot == EquipmentSlot.LeftHand && !best.ContainsKey(slot) &&
			    best.TryGetValue(EquipmentSlot.RightHand, out var weapon) && weapon.TwoHanded)
				return "The weapon needs both hands";
			var change = before > 0 ? (after / before - 1) * 100 : 0;
			if (change >= 0.05) return "about +" + change.ToString("0.#", CultureInfo.InvariantCulture) + "% damage";
			return "more defence";
		}

		private static bool _guardianToolsOnly;

		private static void FindUpgrade(Run run, SlotAdvice entry, HashSet<int> ownedIds,
			Dictionary<EquipmentSlot, Item> best, Dictionary<EquipmentSlot, Gives> bestGives, double bestValue,
			float toolbelt) {
			var slot = entry.Slot;
			if (!Catalogue.TryGetValue(slot, out var candidates)) return;
			var combat = run.Context.Combat;
			best.TryGetValue(EquipmentSlot.RightHand, out var weapon);
			if (combat && slot == EquipmentSlot.LeftHand && weapon != null && weapon.TwoHanded) return;
			if (!combat && slot == EquipmentSlot.LeftHand) return;

			var trial = new Dictionary<EquipmentSlot, Gives>(bestGives);
			Item pick = null;
			var pickValue = bestValue;
			var pickTie = Tie(run, bestGives);
			var pickEnchant = false;
			var pickNear = -1;       // how close the player is to having it already

			foreach (var candidate in candidates) {
				var isOwned = ownedIds.Contains(candidate.ItemId);
				var g = Of(run, candidate, true);
				if (isOwned) {
					// Owned already: only of interest if an enchantment would add to it.
					var now = Of(run, candidate, false);
					if (g.Pct <= now.Pct && g.AccPct <= now.AccPct && g.DmgPct <= now.DmgPct) continue;
				}
				if (!isOwned && !Meets(run, candidate)) continue;
				if (combat && slot == EquipmentSlot.RightHand) {
					if (!WeaponFits(run.Context.Mode, candidate)) continue;
					if (candidate.TwoHanded) trial.Remove(EquipmentSlot.LeftHand);
					else if (bestGives.TryGetValue(EquipmentSlot.LeftHand, out var shield)) trial[EquipmentSlot.LeftHand] = shield;
				}
				if (!combat && slot == EquipmentSlot.RightHand && !candidate.IsTool) continue;
				if (_guardianToolsOnly && slot == EquipmentSlot.RightHand && !IsGuardianTool(candidate)) continue;

				trial[slot] = g;
				var value = Value(run, trial, toolbelt);
				var tie = Tie(run, trial);
				// Between equals, the one the player already has (to enchant) comes first.
				var near = isOwned ? 2
					: BaseOfEnchanted.TryGetValue(candidate.ItemId, out var plainItem) && ownedIds.Contains(plainItem.ItemId) ? 1 : 0;
				if (!Better(value, tie, pickValue, pickTie)) {
					if (pick == null || near <= pickNear || Better(pickValue, pickTie, value, tie)) continue;
				}
				pick = candidate; pickValue = value; pickTie = tie; pickNear = near;
				pickEnchant = candidate.EnchantmentBoost > 0f && (g.Pct > 0f || g.AccPct > 0f || g.DmgPct > 0f);
			}
			if (pick == null) return;

			entry.Upgrade = pick;
			var name = ItemName(pick);
			if (pickEnchant) {
				var scrolls = combat
					? (run.Context.Mode == GearMode.Melee ? "Attack and Strength" : run.Context.Mode.ToString())
					: SkillName(run.Context.Skill);
				if (ownedIds.Contains(pick.ItemId)) entry.UpgradeText = "Enchant your " + name + " with " + scrolls;
				else if (BaseOfEnchanted.TryGetValue(pick.ItemId, out var plain) && ownedIds.Contains(plain.ItemId))
					entry.UpgradeText = "Enchant your " + ItemName(plain) + " with " + scrolls;
				else entry.UpgradeText = name + ", enchanted with " + scrolls;
			} else entry.UpgradeText = name;

			string gain;
			if (!combat)
				gain = pickValue - bestValue > 0.005 ? "+" + Pct((float)(pickValue - bestValue))
					: IsBuffTool(pick, run.Context.Skill) ? "extra effect, on top of your toolbelt's tool"
					: "double loot chance";
			else {
				var change = bestValue > 0 ? (pickValue / bestValue - 1) * 100 : 0;
				gain = change >= 0.05
					? "about +" + change.ToString("0.#", CultureInfo.InvariantCulture) + "% damage"
					: "more defence";
			}
			entry.UpgradeNote = gain + (pick.CanNotBeTraded && !pickEnchant ? ", can't be bought from players" : "");
		}

		private static string Summary(GearContext context, double worn, double best, GearAdvice advice) {
			string text;
			if (!context.Combat) {
				text = (context.Instead != null ? "Your loadout <b>" + context.InsteadName + "</b>" : "What you wear") + " gives <b>+" + Pct((float)worn) + "</b> to " + SkillName(context.Skill) + ".";
				if (advice.Swaps > 0)
					text += " With the best gear you own it would be <b><color=#F5C04A>+" + Pct((float)best) + "</color></b>.";
				else text += " <color=#7CD992>That is the best you own.</color>";
			} else {
				if (advice.Swaps > 0 && best > 0) {
					var behind = (1 - worn / best) * 100;
					text = behind >= 0.05
						? "The best gear you own would do about <b><color=#F5C04A>" +
						  (best / Math.Max(worn, 1e-9) * 100 - 100).ToString("0.#", CultureInfo.InvariantCulture) +
						  "% more damage</color></b> than what you wear."
						: "You own gear with the same attack and more defence.";
				} else text = "<color=#7CD992>You are wearing the best " + context.Mode.ToString().ToLowerInvariant() +
				              " gear you own.</color>";
			}
			if (advice.Upgrades > 0)
				text += "  " + advice.Upgrades + (advice.Upgrades == 1 ? " slot has" : " slots have") +
				        " something better you could get at your level.";
			return text;
		}

		private static string Pct(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "%";
	}
}
