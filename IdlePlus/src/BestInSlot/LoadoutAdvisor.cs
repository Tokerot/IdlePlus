using System;
using System.Collections.Generic;
using System.Diagnostics;
using Databases;
using IdleMMOServer.Scripts.Shared.Combat;
using IdleMMOServer.Scripts.Shared.Data.Items;
using IdlePlus.Utilities;
using Player;
using Scripts.Shared.Data.Content.Skills;
using Tasks;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// Works out, for every enemy and every floor of the Arcane Tower, which of the gear the
	/// player has does the most damage, and which of those sets are worth keeping as combat
	/// loadouts.
	///
	/// The damage is the game's own estimate (the one behind its DPS button). To ask it about
	/// gear that isn't worn, the list of worn items the estimate reads is swapped for the set
	/// in question for the length of that one call and put back straight after. That happens
	/// inside this computer's memory only: nothing is equipped, no screen changes and nothing
	/// is sent to the server. Loadouts themselves live on the server, so the mod never makes
	/// or assigns one; it only shows what would be best.
	/// </summary>
	public static class LoadoutAdvisor {

		public class Foe {
			public JobTask Task;
			public ICombatTask Combat;
			public AttackStyle Weakness;
		}

		public class Target {
			public string Name;
			public int TaskId = -1;                             // an enemy
			public readonly List<int> Floors = new List<int>(); // or floors of the tower
			public readonly List<Foe> Foes = new List<Foe>();
			public Dictionary<EquipmentSlot, Item> Best;
			public GearMode Mode;
			public double BestDps;
			public double AssignedDps = -1;                     // -1: no loadout assigned
			public string AssignedName;
			public Suggestion Group;
			// The best owned set of each style that was searched, kept so a later check can start from it.
			public readonly Dictionary<GearMode, Dictionary<EquipmentSlot, Item>> ModeSets = new Dictionary<GearMode, Dictionary<EquipmentSlot, Item>>();
			public readonly Dictionary<GearMode, double> ModeDps = new Dictionary<GearMode, double>();
			public Dictionary<EquipmentSlot, Item> Possible;    // the best from every item in the game
			public GearMode PossibleMode;
			public double PossibleDps;
			public bool Topped => PossibleDps <= BestDps / Close;  // what is owned is as good as it gets
			public bool Tower => Floors.Count > 0;
			public bool Fine => AssignedDps >= BestDps * Close;
		}

		public class Suggestion {
			public Dictionary<EquipmentSlot, Item> Set;
			public GearMode Mode;
			public string Key;
			public string Existing;                             // a loadout the player has that does the job
			public readonly List<Target> Targets = new List<Target>();
			public int Open;                                    // targets that could do better than they do now
			public bool OfAll;                                  // made from every item in the game, owned or not
		}

		private class Owned {
			public int Id;
			public string Name;
			public Dictionary<EquipmentSlot, Item> Set;
		}

		private const double Close = 0.995;       // within half a percent counts as the same
		private const double Clearly = 1.0001;
		private const double FrameBudgetMs = 14;

		public static readonly List<Target> Targets = new List<Target>();
		public static readonly List<Suggestion> Suggestions = new List<Suggestion>();
		private static readonly Dictionary<int, Target> ByEnemy = new Dictionary<int, Target>();
		private static readonly Dictionary<int, Target> ByFloor = new Dictionary<int, Target>();

		public static bool Working { get; private set; }
		public static bool Finished { get; private set; }
		public static int Done { get; private set; }
		public static string Problem { get; private set; }
		public static int Evaluations { get; private set; }

		private static IEnumerator<int> _work;
		private static GearAdvisor.CombatGear _gear;
		private static readonly Stopwatch Clock = new Stopwatch();

		/// <summary>0: not known, 1: the assigned loadout is as good as it gets, 2: something better is owned.</summary>
		public static int EnemyStatus(int taskId) =>
			Finished && ByEnemy.TryGetValue(taskId, out var target) ? (target.Fine ? 1 : 2) : 0;

		public static int FloorStatus(int floor) =>
			Finished && ByFloor.TryGetValue(floor, out var target) ? (target.Fine ? 1 : 2) : 0;

		#region Asking the game

		private static PlayerData _data;
		private static ICombatant _combatant;
		private static Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, Item> _scratchItems;
		private static Il2CppSystem.Collections.Generic.Dictionary<Skill, float> _scratchBoosts;
		private static readonly Skill[] AllSkills = (Skill[])Enum.GetValues(typeof(Skill));
		private static float[] _baseBoosts;       // the game's boosts with what is worn taken out
		private static bool[] _hasBoost;
		private static readonly int[] BaseTotals = new int[9];
		private static readonly Dictionary<int, int[]> TotalsOf = new Dictionary<int, int[]>();
		private static readonly Dictionary<int, float[]> BoostsOf = new Dictionary<int, float[]>();

		private static int[] ItemTotals(Item item) {
			if (TotalsOf.TryGetValue(item.ItemId, out var totals)) return totals;
			totals = new[] {
				item.StrengthBonus, item.AccuracyBonus, item.ArcheryAccuracyBonus, item.ArcheryStrengthBonus,
				item.MagicAccuracyBonus, item.MagicStrengthBonus, item.DefenceBonus, item.ArcheryDefenceBonus,
				item.MagicDefenceBonus,
			};
			TotalsOf[item.ItemId] = totals;
			return totals;
		}

		private static float[] ItemBoosts(Item item) {
			if (BoostsOf.TryGetValue(item.ItemId, out var boosts)) return boosts;
			boosts = new float[AllSkills.Length];
			for (var i = 0; i < AllSkills.Length; i++)
				if (AllSkills[i] != Skill.None) boosts[i] = GearAdvisor.PercentFor(item, AllSkills[i]);
			BoostsOf[item.ItemId] = boosts;
			return boosts;
		}

		private static void ReadTotals(global::Equipment.PlayerEquipmentBonuses bonuses, int[] into) {
			into[0] = bonuses.TotalStrengthBonus; into[1] = bonuses.TotalAccuracyBonus;
			into[2] = bonuses.TotalArcheryAccuracyBonus; into[3] = bonuses.TotalArcheryStrengthBonus;
			into[4] = bonuses.TotalMagicAccuracyBonus; into[5] = bonuses.TotalMagicStrengthBonus;
			into[6] = bonuses.TotalDefenceBonus; into[7] = bonuses.TotalArcheryDefenceBonus;
			into[8] = bonuses.TotalMagicDefenceBonus;
		}

		private static void WriteTotals(global::Equipment.PlayerEquipmentBonuses bonuses, int[] from) {
			bonuses.TotalStrengthBonus = from[0]; bonuses.TotalAccuracyBonus = from[1];
			bonuses.TotalArcheryAccuracyBonus = from[2]; bonuses.TotalArcheryStrengthBonus = from[3];
			bonuses.TotalMagicAccuracyBonus = from[4]; bonuses.TotalMagicStrengthBonus = from[5];
			bonuses.TotalDefenceBonus = from[6]; bonuses.TotalArcheryDefenceBonus = from[7];
			bonuses.TotalMagicDefenceBonus = from[8];
		}

		// What the game's numbers hold besides the worn items (potions, upgrades and the like):
		// kept as they are when the items are swapped.
		private static void Prepare() {
			_data = PlayerData.Instance;
			_combatant = _data.Combatant;
			_scratchItems = new Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, Item>();
			_scratchBoosts = new Il2CppSystem.Collections.Generic.Dictionary<Skill, float>();
			TotalsOf.Clear();
			BoostsOf.Clear();

			var bonuses = _data.EquipmentBonuses;
			ReadTotals(bonuses, BaseTotals);
			_baseBoosts = new float[AllSkills.Length];
			_hasBoost = new bool[AllSkills.Length];
			var real = bonuses._skillBoosts;
			for (var i = 0; i < AllSkills.Length; i++)
				if (real != null && real.TryGetValue(AllSkills[i], out var value)) { _baseBoosts[i] = value; _hasBoost[i] = true; }
			foreach (var pair in _gear.Worn) {
				var totals = ItemTotals(pair.Value);
				for (var i = 0; i < 9; i++) BaseTotals[i] -= totals[i];
				var boosts = ItemBoosts(pair.Value);
				for (var i = 0; i < boosts.Length; i++) _baseBoosts[i] -= boosts[i];
			}
		}

		private static readonly int[] TrialTotals = new int[9];
		private static readonly System.Text.StringBuilder Samples = new System.Text.StringBuilder();
		private static readonly Skill[] SampleSkills = { Skill.Rigour, Skill.Strength, Skill.Defence, Skill.Archery, Skill.Magic };
		private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

		// What was asked and answered, kept so the search can be made quicker later.
		// Only for working on the mod: an empty file dev/record-loadouts.txt switches it on.
		private static readonly bool Recording =
			System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev", "record-loadouts.txt"));

		private static void SaveRecord() {
			if (!Recording) return;
			try {
				var folder = System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev");
				System.IO.Directory.CreateDirectory(folder);
				System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "loadout-estimates.csv"),
					"task,weakness,weapon,weaponStyle,weaponInterval,attackInterval,stance,str,acc,archAcc,archStr,magAcc,magStr,def,archDef,magDef," +
					"pctRigour,pctStrength,pctDefence,pctArchery,pctMagic,dps,hitChance,items\n" + Samples);

				var text = new System.Text.StringBuilder();
				text.Append("levels");
				foreach (var skill in new[] { Skill.Rigour, Skill.Strength, Skill.Defence, Skill.Archery, Skill.Magic, Skill.Health })
					text.Append(' ').Append(skill).Append('=').Append(_data.Skills.GetLevel(skill));
				text.Append("\nstances melee=").Append(_data.ActiveCombatStyle).Append(" archery=").Append(_data.ActiveArcheryCombatStyle)
					.Append(" magic=").Append(_data.ActiveMagicCombatStyle).Append("\nbase totals");
				for (var i = 0; i < 9; i++) text.Append(' ').Append(BaseTotals[i]);
				text.Append("\n\nENEMIES id,name,weakness,health,rigour,strength,defence,archery,magic,defBonus,archDefBonus,magDefBonus,tower\n");
				foreach (var target in Targets)
					foreach (var foe in target.Foes) {
						var t = foe.Task;
						text.Append(t.TaskId).Append(',').Append(t.Name).Append(',').Append(foe.Weakness).Append(',').Append(t.EnemyHealth).Append(',')
							.Append(t.EnemyRigourLevel).Append(',').Append(t.EnemyStrengthLevel).Append(',').Append(t.EnemyDefenceLevel).Append(',')
							.Append(t.EnemyArcheryLevel).Append(',').Append(t.EnemyMagicLevel).Append(',').Append(t.EnemyDefenceBonus).Append(',')
							.Append(t.EnemyArcheryDefenceBonus).Append(',').Append(t.EnemyMagicDefenceBonus).Append(',').Append(target.Name).Append('\n');
					}
				text.Append("\nRESULTS\n");
				foreach (var suggestion in Suggestions) {
					text.Append("== ").Append(suggestion.Mode).Append(" existing=").Append(suggestion.Existing ?? "-").Append(" items:");
					foreach (var pair in suggestion.Set) text.Append(' ').Append(pair.Key).Append('=').Append(pair.Value.Name).Append('#').Append(pair.Value.ItemId);
					text.Append('\n');
					foreach (var target in suggestion.Targets)
						text.Append("   ").Append(target.Name).Append(" best=").Append(target.BestDps.ToString("0.###", Invariant))
							.Append(" assigned=").Append(target.AssignedDps.ToString("0.###", Invariant)).Append(' ').Append(target.AssignedName ?? "-").Append('\n');
				}
				System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "loadout-results.txt"), text.ToString());
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't save the record of the estimates.", e); }
		}
		private static readonly int[] RealTotals = new int[9];

		/// <summary>The game's damage estimate with a set of gear, added up over the enemies.</summary>
		private static double Dps(Dictionary<EquipmentSlot, Item> set, List<Foe> foes) {
			Evaluations++;
			var equipment = _data.Equipment;
			var bonuses = _data.EquipmentBonuses;
			var realItems = equipment._equippedItems;
			var realBoosts = bonuses._skillBoosts;
			var realAmmo = equipment._equippedAmmunitionAmount;
			ReadTotals(bonuses, RealTotals);

			Array.Copy(BaseTotals, TrialTotals, 9);
			var trialBoosts = (float[])_baseBoosts.Clone();
			_scratchItems.Clear();
			var ammo = false;
			foreach (var pair in set) {
				_scratchItems[pair.Key] = pair.Value;
				if (pair.Key == EquipmentSlot.Ammunition) ammo = true;
				var totals = ItemTotals(pair.Value);
				for (var i = 0; i < 9; i++) TrialTotals[i] += totals[i];
				var boosts = ItemBoosts(pair.Value);
				for (var i = 0; i < boosts.Length; i++) trialBoosts[i] += boosts[i];
			}
			_scratchBoosts.Clear();
			for (var i = 0; i < AllSkills.Length; i++)
				if (_hasBoost[i] || Math.Abs(trialBoosts[i]) > 0.0001f) _scratchBoosts[AllSkills[i]] = trialBoosts[i];

			double total = 0;
			try {
				equipment._equippedItems = _scratchItems;
				equipment._equippedAmmunitionAmount = ammo ? Math.Max(1, realAmmo) : 0;
				bonuses._skillBoosts = _scratchBoosts;
				WriteTotals(bonuses, TrialTotals);
				foreach (var foe in foes) total += CombatDpsEstimator.ExpectedDps(_combatant, foe.Combat, foe.Weakness);
				if (Recording && foes.Count == 1 && Evaluations % 4 == 0 && Samples.Length < 12000000) {
					var foe = foes[0];
					var hit = CombatDpsEstimator.PlayerHitChance(_combatant, foe.Combat, foe.Weakness);
					set.TryGetValue(EquipmentSlot.RightHand, out var weapon);
					Samples.Append(foe.Task.TaskId).Append(',').Append((int)foe.Weakness).Append(',')
						.Append(weapon != null ? weapon.ItemId : 0).Append(',')
						.Append(weapon != null ? (int)weapon.Style : 0).Append(',')
						.Append(weapon != null ? weapon.AttackInterval : 0).Append(',')
						.Append(_combatant.GetAttackInterval()).Append(',').Append((int)_combatant.GetCombatStyle());
					for (var i = 0; i < 9; i++) Samples.Append(',').Append(TrialTotals[i]);
					foreach (var skill in SampleSkills) {
						var at = Array.IndexOf(AllSkills, skill);
						Samples.Append(',').Append(trialBoosts[at].ToString("0.###", Invariant));
					}
					Samples.Append(',').Append(total.ToString("R", Invariant)).Append(',').Append(hit.ToString("R", Invariant)).Append(',');
					var first = true;
					foreach (var pair in set) { if (!first) Samples.Append(' '); first = false; Samples.Append(pair.Value.ItemId); }
					Samples.Append('\n');
				}
			} finally {
				equipment._equippedItems = realItems;
				equipment._equippedAmmunitionAmount = realAmmo;
				bonuses._skillBoosts = realBoosts;
				WriteTotals(bonuses, RealTotals);
			}
			return total;
		}

		/// <summary>
		/// What the target's best set does with the player's potions switched off for the length of
		/// the estimate (in memory only, like the gear), and whether another style's set would then
		/// do better. False when there are no potions running or the estimate didn't react to them.
		/// </summary>
		public static bool PotionCheck(Target target, out double with, out double without, out GearMode otherMode, out double otherDps) {
			with = without = otherDps = 0;
			otherMode = target.Mode;
			try {
				if (!Finished || Working || Refreshing || target.Best == null || target.Foes.Count == 0) return false;
				if (PlayerData.Instance == null || PlayerData.Instance.Combatant == null) return false;
				var potions = PlayerData.Instance.Potions;
				if (potions == null || !potions.HasAnyActiveEffects) return false;
				_gear = GearAdvisor.OwnedGear();
				if (_gear == null) return false;
				Prepare();
				with = Dps(target.Best, target.Foes);

				var realActive = potions._activeEffects;
				var realSeconds = potions._PotionSeconds_k__BackingField;
				try {
					potions._activeEffects = new Il2CppSystem.Collections.Generic.HashSet<PotionType>();
					potions._PotionSeconds_k__BackingField = new Il2CppSystem.Collections.Generic.Dictionary<PotionType, int>();
					without = Dps(target.Best, target.Foes);
					foreach (var pair in target.ModeSets) {
						if (pair.Key == target.Mode || pair.Value == null) continue;
						var dps = Dps(pair.Value, target.Foes);
						if (dps > otherDps) { otherDps = dps; otherMode = pair.Key; }
					}
				} finally {
					potions._activeEffects = realActive;
					potions._PotionSeconds_k__BackingField = realSeconds;
				}
				IdleLog.Info($"Best loadouts: {target.Name} with potions {with:0.###}, without {without:0.###}, best other style without {otherMode} {otherDps:0.###}.");
				return Math.Abs(with - without) > Math.Max(1e-6, with * 1e-4);
			} catch (Exception e) {
				IdleLog.Error("Best loadouts: the check without potions failed.", e);
				return false;
			}
		}

		// The swap must give the game's own answer for what is worn, and a different one for no gear.
		private static bool Check(List<Foe> foes) {
			double plain = 0;
			foreach (var foe in foes) plain += CombatDpsEstimator.ExpectedDps(_combatant, foe.Combat, foe.Weakness);
			var swapped = Dps(_gear.Worn, foes);
			var bare = Dps(new Dictionary<EquipmentSlot, Item>(), foes);
			IdleLog.Info($"Best loadouts: the game's estimate against {foes[0].Task.Name} is {plain:0.###} as worn, " +
			             $"{swapped:0.###} through the swap, {bare:0.###} with nothing on.");
			if (Math.Abs(plain - swapped) > Math.Max(0.01, plain * 0.002)) {
				Problem = "The game's damage estimate gave a different answer for the gear you are wearing than it does " +
				          "itself, so the results can't be trusted. Nothing is shown.";
				return false;
			}
			if (_gear.Worn.Count > 0 && Math.Abs(plain - bare) < 1e-6) {
				Problem = "The game's damage estimate didn't react to other gear, so other sets can't be compared.";
				return false;
			}
			return true;
		}

		#endregion

		#region The search

		private static readonly GearMode[] Modes = { GearMode.Melee, GearMode.Archery, GearMode.Magic };

		private static float Score(GearMode mode, Item item) {
			float score;
			switch (mode) {
				case GearMode.Archery: score = item.ArcheryAccuracyBonus + item.ArcheryStrengthBonus; break;
				case GearMode.Magic: score = item.MagicAccuracyBonus + item.MagicStrengthBonus; break;
				default: score = item.AccuracyBonus + item.StrengthBonus; break;
			}
			if (item.EquipmentSlot == EquipmentSlot.RightHand && item.AttackInterval > 0)
				score = (score + 64f) * 4000f / item.AttackInterval;
			return score;
		}

		private static bool Special(GearMode mode, Item item) {
			try {
				var weakness = item.WeaponMonsterWeakness;
				if (weakness != null && weakness.DamageBoost > 0) return true;
				if (item.ExtraBoostAgainstWeakEnemiesPercentage > 0 || item.ExtraBoostPercentageAgainstQuestMonsters > 0) return true;
			} catch { /* nothing special */ }
			switch (mode) {
				case GearMode.Archery: return GearAdvisor.PercentFor(item, Skill.Archery) > 0f;
				case GearMode.Magic: return GearAdvisor.PercentFor(item, Skill.Magic) > 0f;
				default: return GearAdvisor.PercentFor(item, Skill.Rigour) > 0f || GearAdvisor.PercentFor(item, Skill.Strength) > 0f;
			}
		}

		private static void Stats(GearMode mode, Item item, out int accuracy, out int strength) {
			switch (mode) {
				case GearMode.Archery: accuracy = item.ArcheryAccuracyBonus; strength = item.ArcheryStrengthBonus; break;
				case GearMode.Magic: accuracy = item.MagicAccuracyBonus; strength = item.MagicStrengthBonus; break;
				default: accuracy = item.AccuracyBonus; strength = item.StrengthBonus; break;
			}
		}

		private class Info {
			public int Accuracy, Strength, Weak, Quest;
			public float First, Second;
			public bool Odd;
		}

		private static readonly Dictionary<long, Info> Infos = new Dictionary<long, Info>();

		private static Info InfoOf(GearMode mode, Item item) {
			var key = (long)mode * 100000000L + item.ItemId;
			if (Infos.TryGetValue(key, out var info)) return info;
			info = new Info();
			Stats(mode, item, out info.Accuracy, out info.Strength);
			try {
				var weakness = item.WeaponMonsterWeakness;
				info.Odd = weakness != null && weakness.DamageBoost > 0;
				var defensive = item.MonsterDefensiveBoost;
				if (defensive != null && defensive.DamageBoost > 0) info.Odd = true;
				if (item.ProcChance > 0) info.Odd = true;
				info.Weak = item.ExtraBoostAgainstWeakEnemiesPercentage;
				info.Quest = item.ExtraBoostPercentageAgainstQuestMonsters;
			} catch { info.Odd = true; }
			switch (mode) {
				case GearMode.Archery: info.First = GearAdvisor.PercentFor(item, Skill.Archery); break;
				case GearMode.Magic: info.First = GearAdvisor.PercentFor(item, Skill.Magic); break;
				default:
					info.First = GearAdvisor.PercentFor(item, Skill.Rigour);
					info.Second = GearAdvisor.PercentFor(item, Skill.Strength);
					break;
			}
			Infos[key] = info;
			return info;
		}

		// True when a is at least as good as b in everything that counts for damage, so b needs no
		// estimate of its own; b may be an empty slot. An item with an effect of its own kind
		// (extra damage to certain monsters, a chance effect) is never counted out this way.
		private static bool Dominates(GearMode mode, Item a, Item b) {
			if (a == null) return false;
			var first = InfoOf(mode, a);
			if (b == null)
				return first.Accuracy >= 0 && first.Strength >= 0 && first.First >= 0f && first.Second >= 0f;
			var second = InfoOf(mode, b);
			if (second.Odd) return false;
			if (first.Accuracy < second.Accuracy || first.Strength < second.Strength) return false;
			if (first.First < second.First || first.Second < second.Second) return false;
			if (first.Weak < second.Weak || first.Quest < second.Quest) return false;
			if (a.EquipmentSlot != EquipmentSlot.RightHand) return true;
			return a.Style == b.Style && a.TwoHanded == b.TwoHanded && a.AttackInterval <= b.AttackInterval;
		}

		// The best set found for the enemy before, by style: the next search starts from it.
		private static readonly Dictionary<GearMode, Dictionary<EquipmentSlot, Item>> LastBest =
			new Dictionary<GearMode, Dictionary<EquipmentSlot, Item>>();

		private static readonly Dictionary<string, List<Item>> CandidateCache = new Dictionary<string, List<Item>>();

		// The items of a slot worth trying for a style: anything with a special effect, and the strongest few.
		private static List<Item> Candidates(GearMode mode, EquipmentSlot slot) {
			var key = mode + ":" + slot;
			if (CandidateCache.TryGetValue(key, out var list)) return list;
			list = new List<Item>();
			var plain = new List<Item>();
			foreach (var item in _gear.Owned[slot]) {
				if (_only != null && !_only.Contains(item.ItemId)) continue;
				if (slot == EquipmentSlot.RightHand && !GearAdvisor.WeaponSuits(mode, item)) continue;
				if (Special(mode, item) || Score(mode, item) > 0f) plain.Add(item);
			}
			// Only those no other one matches or beats in every way.
			plain.Sort((a, b) => Score(mode, b).CompareTo(Score(mode, a)));
			for (var i = 0; i < plain.Count; i++) {
				var beaten = false;
				for (var j = 0; j < plain.Count && !beaten; j++) {
					if (i == j || !Dominates(mode, plain[j], plain[i])) continue;
					beaten = !Dominates(mode, plain[i], plain[j]) || j < i;
				}
				if (!beaten) list.Add(plain[i]);
			}
			CandidateCache[key] = list;
			return list;
		}

		private static Dictionary<EquipmentSlot, Item> _found;
		private static double _foundDps;

		private static IEnumerator<int> Search(Target target, GearMode mode) {
			_found = null;
			_foundDps = 0;
			var rights = Candidates(mode, EquipmentSlot.RightHand);
			if (rights.Count == 0 && mode != GearMode.Melee && _only == null) yield break;

			// From what is worn, so that slots which make no difference stay as they are.
			var carried = LastBest.TryGetValue(mode, out var before);
			var set = new Dictionary<EquipmentSlot, Item>(carried ? before : _gear.Worn);
			if (set.TryGetValue(EquipmentSlot.RightHand, out var held) && !GearAdvisor.WeaponSuits(mode, held)) {
				set.Remove(EquipmentSlot.RightHand);
				if (rights.Count > 0) set[EquipmentSlot.RightHand] = rights[0];
			}
			if (set.TryGetValue(EquipmentSlot.RightHand, out held) && held.TwoHanded) set.Remove(EquipmentSlot.LeftHand);
			var current = Dps(set, target.Foes);
			yield return 0;
			// A style whose best set for the last enemy is far behind here won't catch up.
			if (carried && current < _toBeat * 0.6) yield break;
			var stale = false;

			var lefts = Candidates(mode, EquipmentSlot.LeftHand);
			for (var pass = 0; pass < 2; pass++) {
				var changed = false;

				if (stale) { current = Dps(set, target.Foes); stale = false; yield return 0; }
				// Both hands together: a two-handed weapon leaves no room for a shield.
				set.TryGetValue(EquipmentSlot.RightHand, out var bestRight);
				set.TryGetValue(EquipmentSlot.LeftHand, out var bestLeft);
				var spare = bestLeft ?? (lefts.Count > 0 ? lefts[0] : null);
				for (var r = 0; r < rights.Count; r++) {
					var right = rights[r];
					if (right == bestRight) continue;
					if (bestRight != null && Dominates(mode, bestRight, right)) continue;
					var left = right.TwoHanded ? null : spare;
					var trial = new Dictionary<EquipmentSlot, Item>(set) { [EquipmentSlot.RightHand] = right };
					if (left == null) trial.Remove(EquipmentSlot.LeftHand); else trial[EquipmentSlot.LeftHand] = left;
					var dps = Dps(trial, target.Foes);
					yield return 0;
					if (dps <= current * Clearly) continue;
					current = dps; bestRight = right; bestLeft = left; changed = true;
				}
				if (bestRight != null && !bestRight.TwoHanded)
					for (var l = 0; l < lefts.Count; l++) {
						var left = lefts[l];
						if (left == bestLeft) continue;
						if (bestLeft != null && Dominates(mode, bestLeft, left)) continue;
						var trial = new Dictionary<EquipmentSlot, Item>(set) { [EquipmentSlot.RightHand] = bestRight, [EquipmentSlot.LeftHand] = left };
						var dps = Dps(trial, target.Foes);
						yield return 0;
						if (dps <= current * Clearly) continue;
						current = dps; bestLeft = left; changed = true;
					}
				if (bestRight == null) set.Remove(EquipmentSlot.RightHand); else set[EquipmentSlot.RightHand] = bestRight;
				if (bestLeft == null) set.Remove(EquipmentSlot.LeftHand); else set[EquipmentSlot.LeftHand] = bestLeft;

				foreach (var slot in GearAdvisor.Slots) {
					if (slot == EquipmentSlot.RightHand || slot == EquipmentSlot.LeftHand) continue;
					var options = Candidates(mode, slot);
					set.TryGetValue(slot, out var pick);
					for (var i = 0; i < options.Count; i++) {
						var option = options[i];
						if (option == pick) continue;
						// Two plain items, one at least as good as the other in every way: no need to ask.
						if (Dominates(mode, pick, option)) continue;
						if (pick == null || !InfoOf(mode, pick).Odd) {
							if (Dominates(mode, option, pick)) {
								pick = option; set[slot] = option; stale = true; changed = true;
								continue;
							}
						}
						if (stale) { current = Dps(set, target.Foes); stale = false; yield return 0; }
						var trial = new Dictionary<EquipmentSlot, Item>(set) { [slot] = option };
						var dps = Dps(trial, target.Foes);
						yield return 0;
						if (dps <= current * Clearly) continue;
						current = dps; pick = option; changed = true;
					}
					if (pick == null) set.Remove(slot); else set[slot] = pick;
				}
				if (!changed) break;
			}
			if (stale) { current = Dps(set, target.Foes); yield return 0; }
			LastBest[mode] = new Dictionary<EquipmentSlot, Item>(set);
			_found = set;
			_foundDps = current;
		}

		private static string KeyOf(Dictionary<EquipmentSlot, Item> set) {
			var ids = new List<int>();
			foreach (var pair in set) ids.Add(pair.Value.ItemId);
			ids.Sort();
			return string.Join(",", ids);
		}

		private static IEnumerator<int> Work() {
			// The best set for each enemy, over the three styles.
			foreach (var target in Targets) {
				_toBeat = 0;
				foreach (var mode in Modes) {
					var search = Search(target, mode);
					while (search.MoveNext()) yield return 0;
					if (_found != null) { target.ModeSets[mode] = _found; target.ModeDps[mode] = _foundDps; }
					if (_found == null || _foundDps <= target.BestDps * Clearly) continue;
					target.Best = _found; target.BestDps = _foundDps; target.Mode = mode;
					_toBeat = target.BestDps;
				}
				Done++;
			}

			var ordered = new List<Suggestion>();
			var grouping = GroupUp(false, ordered);
			while (grouping.MoveNext()) yield return 0;

			var reading = ReadLoadouts(ordered);
			while (reading.MoveNext()) yield return 0;
			OwnedSeconds = Clock.Elapsed.TotalSeconds;
			OwnedEvaluations = Evaluations;

			// The same again with every item in the game that the player's levels allow.
			Stage = 2; Done = 0;
			OwnedIds.Clear();
			foreach (var list in _gear.Owned.Values) foreach (var item in list) OwnedIds.Add(item.ItemId);
			GearAdvisor.AddEverything(_gear);
			CandidateCache.Clear();
			foreach (var target in Targets) {
				if (target.Best == null) { Done++; continue; }
				target.Possible = target.Best; target.PossibleDps = target.BestDps; target.PossibleMode = target.Mode;
				_toBeat = target.BestDps;
				foreach (var mode in Modes) {
					var search = Search(target, mode);
					while (search.MoveNext()) yield return 0;
					if (_found == null || _foundDps <= target.PossibleDps * Clearly) continue;
					target.Possible = _found; target.PossibleDps = _foundDps; target.PossibleMode = mode;
					_toBeat = target.PossibleDps;
				}
				Done++;
			}
			var all = new List<Suggestion>();
			grouping = GroupUp(true, all);
			while (grouping.MoveNext()) yield return 0;
			PossibleSuggestions.Clear();
			foreach (var group in all) {
				if (group.Targets.Count == 0) continue;
				group.OfAll = true;
				foreach (var target in group.Targets) if (!target.Topped) group.Open++;
				PossibleSuggestions.Add(group);
			}
			PossibleSuggestions.Sort((a, b) => a.Open != b.Open ? b.Open.CompareTo(a.Open) : b.Targets.Count.CompareTo(a.Targets.Count));
			var having = FindExisting(PossibleSuggestions, true);
			while (having.MoveNext()) yield return 0;
		}

		#region A quick check: only what changed

		private static HashSet<int> _only;   // while set, only these items are tried (the ones newly owned)
		private static string _context;
		public static bool Quick { get; private set; }

		// Everything the results depend on besides the gear owned: the game's items and enemies, the
		// player's levels, stances and whatever else adds to the combat stats (potions and the like).
		private static string Context() {
			var text = new System.Text.StringBuilder();
			text.Append(ItemDatabase.ItemList.Count).Append('/');
			long levels = 0;
			foreach (var skill in AllSkills) levels = levels * 31 + _data.Skills.GetLevel(skill);
			text.Append(levels).Append('/').Append((int)_data.ActiveCombatStyle).Append((int)_data.ActiveArcheryCombatStyle)
				.Append((int)_data.ActiveMagicCombatStyle).Append('/');
			for (var i = 0; i < 9; i++) text.Append(BaseTotals[i]).Append(',');
			foreach (var boost in _baseBoosts) text.Append(boost.ToString("0.##", Invariant)).Append(',');
			long foes = 0;
			var count = 0;
			foreach (var target in Targets)
				foreach (var foe in target.Foes) {
					var t = foe.Task;
					count++;
					foes = foes * 131 + t.TaskId + 3L * t.EnemyHealth + 7L * t.EnemyDefenceLevel + 11L * t.EnemyDefenceBonus +
					       13L * t.EnemyArcheryDefenceBonus + 17L * t.EnemyMagicDefenceBonus + 19L * (int)foe.Weakness;
				}
			text.Append('/').Append(Targets.Count).Append(':').Append(count).Append(':').Append(foes);
			return text.ToString();
		}

		// Starts a check that reuses the saved results. False when a full one is needed instead.
		private static bool TryQuick(List<Target> gathered) {
			if (!Finished || Working || _context == null || Targets.Count == 0) return false;
			try {
				var byEnemy = new Dictionary<int, Target>();
				var byFloor = new Dictionary<int, Target>();
				var fresh = 0;
				foreach (var target in gathered) {
					if (target.Foes.Count == 0) continue;
					fresh++;
					if (target.Tower) foreach (var floor in target.Floors) byFloor[floor] = target;
					else byEnemy[target.TaskId] = target;
				}
				if (fresh != Targets.Count) return false;
				foreach (var target in Targets) {
					Target now;
					if (target.Tower ? !byFloor.TryGetValue(target.Floors[0], out now) : !byEnemy.TryGetValue(target.TaskId, out now)) return false;
					if (target.Tower && now.Floors.Count != target.Floors.Count) return false;
					if (target.ModeSets.Count == 0) return false;
					target.Foes.Clear();
					target.Foes.AddRange(now.Foes);
				}
				_gear = GearAdvisor.OwnedGear();
				if (_gear == null || PlayerData.Instance == null || PlayerData.Instance.Combatant == null) return false;
				Prepare();
				var context = Context();
				if (context != _context) {
					IdleLog.Info("Best loadouts: something besides your gear changed (levels, potions, stance or the game itself), so everything is checked.");
					return false;
				}

				var added = new HashSet<int>();
				var now2 = new HashSet<int>();
				var weapon = false;
				foreach (var list in _gear.Owned.Values)
					foreach (var item in list) {
						now2.Add(item.ItemId);
						if (OwnedIds.Contains(item.ItemId)) continue;
						added.Add(item.ItemId);
						if (item.EquipmentSlot == EquipmentSlot.RightHand) weapon = true;
					}
				var removed = new HashSet<int>();
				foreach (var id in OwnedIds) if (!now2.Contains(id)) removed.Add(id);

				Problem = null; Done = 0; Stage = 1; Refreshing = false; Quick = true; Finished = false;
				LastBest.Clear(); Infos.Clear(); CandidateCache.Clear();
				Clock.Restart();
				_work = QuickWork(added, removed, weapon, now2);
				Working = true;
				IdleLog.Info($"Best loadouts: quick check, {added.Count} items new and {removed.Count} gone since last time.");
				return true;
			} catch (Exception e) {
				IdleLog.Error("Best loadouts: the quick check couldn't start, checking everything.", e);
				return false;
			}
		}

		private static IEnumerator<int> QuickWork(HashSet<int> added, HashSet<int> removed, bool weapon, HashSet<int> owned) {
			var before = Evaluations;
			var searched = 0;
			if (added.Count > 0 || removed.Count > 0) {
				foreach (var target in Targets) {
					// A set that lost an item, or a new weapon to weigh: this enemy is searched afresh.
					var afresh = weapon;
					if (!afresh)
						foreach (var set in target.ModeSets.Values)
							foreach (var item in set.Values) if (removed.Contains(item.ItemId)) afresh = true;
					if (afresh) {
						if (_only != null) { _only = null; CandidateCache.Clear(); LastBest.Clear(); }
						searched++;
						target.ModeSets.Clear(); target.ModeDps.Clear();
						target.Best = null; target.BestDps = 0;
						_toBeat = 0;
						foreach (var mode in Modes) {
							var search = Search(target, mode);
							while (search.MoveNext()) yield return 0;
							if (_found != null) { target.ModeSets[mode] = _found; target.ModeDps[mode] = _foundDps; }
							if (_found == null || _foundDps <= target.BestDps * Clearly) continue;
							target.Best = _found; target.BestDps = _foundDps; target.Mode = mode;
							_toBeat = target.BestDps;
						}
					} else if (added.Count > 0) {
						// Only the new items are tried, in the best set of each style there already is.
						if (_only == null) { _only = added; CandidateCache.Clear(); }
						foreach (var mode in Modes) {
							if (!target.ModeSets.TryGetValue(mode, out var seed)) continue;
							var any = false;
							foreach (var slot in GearAdvisor.Slots) if (Candidates(mode, slot).Count > 0) any = true;
							if (!any) continue;
							LastBest[mode] = new Dictionary<EquipmentSlot, Item>(seed);
							_toBeat = 0;
							var search = Search(target, mode);
							while (search.MoveNext()) yield return 0;
							if (_found == null) continue;
							target.ModeSets[mode] = _found; target.ModeDps[mode] = _foundDps;
						}
						target.Best = null; target.BestDps = 0;
						foreach (var mode in Modes) {
							if (!target.ModeDps.TryGetValue(mode, out var dps) || dps <= target.BestDps * Clearly) continue;
							target.Best = target.ModeSets[mode]; target.BestDps = dps; target.Mode = mode;
						}
					}
					Done++;
				}
				_only = null;
				CandidateCache.Clear();
				OwnedIds.Clear();
				foreach (var id in owned) OwnedIds.Add(id);

				foreach (var target in Targets) { target.AssignedDps = -1; target.AssignedName = null; target.Group = null; }
				var ordered = new List<Suggestion>();
				var grouping = GroupUp(false, ordered);
				while (grouping.MoveNext()) yield return 0;
				var reading = ReadLoadouts(ordered);
				while (reading.MoveNext()) yield return 0;

				// Owned gear that now beats the old best of all items is the best of all items.
				foreach (var target in Targets) {
					if (target.Best == null || target.BestDps <= target.PossibleDps) continue;
					target.Possible = target.Best; target.PossibleDps = target.BestDps; target.PossibleMode = target.Mode;
				}
				var all = new List<Suggestion>();
				grouping = GroupUp(true, all);
				while (grouping.MoveNext()) yield return 0;
				PossibleSuggestions.Clear();
				foreach (var group in all) {
					if (group.Targets.Count == 0) continue;
					group.OfAll = true;
					foreach (var target in group.Targets) if (!target.Topped) group.Open++;
					PossibleSuggestions.Add(group);
				}
				PossibleSuggestions.Sort((a, b) => a.Open != b.Open ? b.Open.CompareTo(a.Open) : b.Targets.Count.CompareTo(a.Targets.Count));
			} else {
				foreach (var target in Targets) { target.AssignedDps = -1; target.AssignedName = null; }
				var reading = ReadLoadouts(new List<Suggestion>(Suggestions));
				while (reading.MoveNext()) yield return 0;
			}
			var having = FindExisting(PossibleSuggestions, true);
			while (having.MoveNext()) yield return 0;
			IdleLog.Info($"Best loadouts: quick check done, {searched} enemies searched afresh, {Evaluations - before} estimates in {Clock.Elapsed.TotalSeconds:0.0} s.");
		}

		#endregion

		private static readonly List<Owned> Loadouts = new List<Owned>();
		private static string _stamp;

		/// <summary>The player's loadouts and what they are set for, as one text: it changes when any of that does.</summary>
		private static string Stamp() {
			try {
				var store = PlayerData.Instance.CombatLoadouts;
				if (store == null || store.Loadouts == null) return null;
				var text = new System.Text.StringBuilder();
				foreach (var pair in store.Loadouts) {
					if (pair.Value == null) continue;
					text.Append(pair.Key).Append('=').Append(pair.Value.Name).Append(':');
					var items = pair.Value.Items;
					for (var i = 0; items != null && i < items.Count; i++) text.Append(items[i]).Append(',');
					text.Append(';');
				}
				text.Append('|');
				foreach (var pair in store.EnemyTaskLoadouts) text.Append(pair.Key).Append('>').Append(pair.Value).Append(',');
				text.Append('|');
				foreach (var pair in store.TowerFloorLoadouts) text.Append(pair.Key).Append('>').Append(pair.Value).Append(',');
				return text.ToString();
			} catch { return null; }
		}

		/// <summary>True when the player's loadouts or what they are set for changed since they were last read.</summary>
		public static bool LoadoutsChanged {
			get {
				if (!Finished || Working) return false;
				var now = Stamp();
				return now != null && now != _stamp;
			}
		}

		public static bool Refreshing { get; private set; }
		public static string CurrentStamp => Stamp();

		/// <summary>
		/// Reads the player's loadouts again and judges them against the results there already are,
		/// without searching for gear again. The enemies given supply what the saved results lack.
		/// </summary>
		public static void Refresh(List<Target> gathered) {
			if (!Finished || Working) return;
			try {
				var byEnemy = new Dictionary<int, Target>();
				var byFloor = new Dictionary<int, Target>();
				foreach (var target in gathered) {
					if (target.Tower) foreach (var floor in target.Floors) byFloor[floor] = target;
					else byEnemy[target.TaskId] = target;
				}
				foreach (var target in Targets) {
					Target fresh;
					if (target.Tower ? !byFloor.TryGetValue(target.Floors[0], out fresh) : !byEnemy.TryGetValue(target.TaskId, out fresh)) continue;
					target.Foes.Clear();
					target.Foes.AddRange(fresh.Foes);
				}
				_gear = GearAdvisor.OwnedGear();
				if (_gear == null || PlayerData.Instance == null || PlayerData.Instance.Combatant == null) return;
				Prepare();
				_stamp = Stamp(); // also when it fails, so that it isn't tried over and over
				Clock.Restart();
				Refreshing = true;
				_work = RefreshWork();
				Working = true;
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read your loadouts again.", e); }
		}

		private static IEnumerator<int> RefreshWork() {
			var before = Evaluations;
			foreach (var target in Targets) { target.AssignedDps = -1; target.AssignedName = null; }
			var reading = ReadLoadouts(new List<Suggestion>(Suggestions));
			while (reading.MoveNext()) yield return 0;
			var having = FindExisting(PossibleSuggestions, true);
			while (having.MoveNext()) yield return 0;
			IdleLog.Info($"Best loadouts: read your {Loadouts.Count} loadouts again, {Evaluations - before} estimates in {Clock.Elapsed.TotalSeconds:0.0} s.");
			Evaluations = before; // the enemy list of the window stays as it is
		}

		// The loadouts the player has, what is set where, and which suggestion each already covers.
		private static IEnumerator<int> ReadLoadouts(List<Suggestion> ordered) {
			_stamp = Stamp();
			Loadouts.Clear();
			var loadouts = _data.CombatLoadouts;
			try {
				if (loadouts != null && loadouts.Loadouts != null)
					foreach (var pair in loadouts.Loadouts) {
						var loadout = pair.Value;
						if (loadout == null || loadout.Items == null) continue;
						var set = new Dictionary<EquipmentSlot, Item>();
						for (var i = 0; i < loadout.Items.Count; i++)
							if (ItemDatabase.ItemList.TryGetValue(loadout.Items[i], out var item) && item != null &&
							    item.EquipmentSlot != EquipmentSlot.None) set[item.EquipmentSlot] = item;
						Loadouts.Add(new Owned { Id = loadout.Id, Name = loadout.Name, Set = set });
					}
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't read your loadouts.", e); }

			foreach (var target in Targets) {
				if (target.Best == null || target.Foes.Count == 0) continue;
				var id = -1;
				try {
					if (!target.Tower) { if (!loadouts.EnemyTaskLoadouts.TryGetValue(target.TaskId >= LoadoutGuide.MadeUpIds ? (target.TaskId - LoadoutGuide.MadeUpIds) / 10 : target.TaskId, out id)) id = -1; }
					else if (!loadouts.TowerFloorLoadouts.TryGetValue(target.Floors[0], out id)) id = -1;
				} catch { id = -1; }
				var assigned = Loadouts.Find(o => o.Id == id);
				if (assigned == null) continue;
				target.AssignedName = assigned.Name;
				target.AssignedDps = Dps(assigned.Set, target.Foes);
				yield return 0;
			}

			Suggestions.Clear();
			foreach (var group in ordered) {
				if (group.Targets.Count == 0) continue;
				group.Open = 0;
				foreach (var target in group.Targets) if (!target.Fine) group.Open++;
				Suggestions.Add(group);
			}
			var having = FindExisting(Suggestions, false);
			while (having.MoveNext()) yield return 0;
			Suggestions.Sort((a, b) => a.Open != b.Open ? b.Open.CompareTo(a.Open) : b.Targets.Count.CompareTo(a.Targets.Count));
		}

		// A loadout the player already has that is as good for everything a suggestion is for.
		private static IEnumerator<int> FindExisting(List<Suggestion> groups, bool ofAll) {
			foreach (var group in groups) {
				group.Existing = null;
				var key = KeyOf(group.Set);
				foreach (var have in Loadouts) {
					var fits = true;
					if (KeyOf(have.Set) != key)
						foreach (var target in group.Targets) {
							if (target.Foes.Count == 0) { fits = false; break; }
							var dps = Dps(have.Set, target.Foes);
							yield return 0;
							if (dps >= (ofAll ? target.PossibleDps : target.BestDps) * Close) continue;
							fits = false;
							break;
						}
					if (!fits) continue;
					group.Existing = have.Name;
					break;
				}
			}
		}

		// Sets that are the same, or as good as the same, become one loadout: the most wanted first.
		private static IEnumerator<int> GroupUp(bool ofAll, List<Suggestion> ordered) {
			var groups = new Dictionary<string, Suggestion>();
			foreach (var target in Targets) {
				var best = ofAll ? target.Possible : target.Best;
				if (best == null) continue;
				var key = KeyOf(best);
				if (!groups.TryGetValue(key, out var group))
					groups[key] = group = new Suggestion { Set = best, Mode = ofAll ? target.PossibleMode : target.Mode, Key = key };
				group.Targets.Add(target);
			}
			ordered.AddRange(groups.Values);
			ordered.Sort((a, b) => b.Targets.Count.CompareTo(a.Targets.Count));
			foreach (var group in ordered) group.Targets.Clear();
			foreach (var target in Targets) {
				var best = ofAll ? target.Possible : target.Best;
				if (best == null) continue;
				var most = ofAll ? target.PossibleDps : target.BestDps;
				var own = KeyOf(best);
				foreach (var group in ordered) {
					double dps;
					if (group.Key == own) dps = most;
					else { dps = Dps(group.Set, target.Foes); yield return 0; }
					if (dps < most * Close) continue;
					if (!ofAll) target.Group = group;
					group.Targets.Add(target);
					break;
				}
			}
		}

		public static readonly HashSet<int> OwnedIds = new HashSet<int>();
		private static double _toBeat;
		public static readonly List<Suggestion> PossibleSuggestions = new List<Suggestion>();
		public static int Stage = 1;
		public static double OwnedSeconds;
		public static int OwnedEvaluations;

		#endregion

		#region Kept between sessions

		/// <summary>When the results shown were worked out (UTC), or null when there are none.</summary>
		public static DateTime? CheckedAt { get; private set; }

		// One file a character, so that several accounts on one computer don't overwrite each other.
		private static string ResultsFile {
			get {
				var name = PlayerData.Instance != null ? PlayerData.Instance.Username : null;
				var safe = new System.Text.StringBuilder();
				foreach (var c in name ?? "") safe.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
				return System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "best-loadouts-" + safe + ".txt");
			}
		}

		private static string Ids(Dictionary<EquipmentSlot, Item> set) {
			if (set == null) return "-";
			var ids = new List<string>();
			foreach (var pair in set) ids.Add(pair.Value.ItemId.ToString(Invariant));
			return ids.Count == 0 ? "-" : string.Join(",", ids);
		}

		private static Dictionary<EquipmentSlot, Item> SetOf(string ids) {
			if (ids == "-") return null;
			var set = new Dictionary<EquipmentSlot, Item>();
			foreach (var part in ids.Split(','))
				if (int.TryParse(part, out var id) && ItemDatabase.ItemList.TryGetValue(id, out var item) && item != null)
					set[item.EquipmentSlot] = item;
			return set;
		}

		private static string Clean(string text) => string.IsNullOrEmpty(text) ? "" : text.Replace('\t', ' ').Replace('\n', ' ');

		private static void SaveResults() {
			try {
				var text = new System.Text.StringBuilder();
				text.Append("v2\n").Append(Clean(_data.Username)).Append('\n')
					.Append(CheckedAt.Value.Ticks.ToString(Invariant)).Append('\n');
				var owned = new List<string>();
				foreach (var id in OwnedIds) owned.Add(id.ToString(Invariant));
				text.Append(string.Join(",", owned)).Append('\n');
				text.Append(Clean(_context)).Append('\n');
				var index = new Dictionary<Target, int>();
				foreach (var target in Targets) {
					index[target] = index.Count;
					var floors = new List<string>();
					foreach (var floor in target.Floors) floors.Add(floor.ToString(Invariant));
					text.Append("T\t").Append(target.TaskId).Append('\t').Append(floors.Count == 0 ? "-" : string.Join(",", floors)).Append('\t')
						.Append((int)target.Mode).Append('\t').Append(target.BestDps.ToString("R", Invariant)).Append('\t').Append(Ids(target.Best)).Append('\t')
						.Append((int)target.PossibleMode).Append('\t').Append(target.PossibleDps.ToString("R", Invariant)).Append('\t').Append(Ids(target.Possible)).Append('\t')
						.Append(target.AssignedDps.ToString("R", Invariant)).Append('\t').Append(Clean(target.Name)).Append('\t').Append(Clean(target.AssignedName)).Append('\n');
					foreach (var pair in target.ModeSets)
						text.Append("M\t").Append(index[target]).Append('\t').Append((int)pair.Key).Append('\t')
							.Append(target.ModeDps[pair.Key].ToString("R", Invariant)).Append('\t').Append(Ids(pair.Value)).Append('\n');
				}
				foreach (var list in new[] { Suggestions, PossibleSuggestions })
					foreach (var group in list) {
						var members = new List<string>();
						foreach (var target in group.Targets) if (index.TryGetValue(target, out var at)) members.Add(at.ToString(Invariant));
						text.Append("S\t").Append(group.OfAll ? 1 : 0).Append('\t').Append((int)group.Mode).Append('\t').Append(group.Open).Append('\t')
							.Append(Ids(group.Set)).Append('\t').Append(string.Join(",", members)).Append('\t').Append(Clean(group.Existing)).Append('\n');
					}
				SharedFiles.WriteAllText(ResultsFile, text.ToString());
			} catch (Exception e) { IdleLog.Error("Best loadouts: couldn't save the results.", e); }
		}

		/// <summary>Brings back the results of the last check by this player, if there are any.</summary>
		public static bool LoadResults() {
			if (Working || Finished) return false;
			try {
				var data = PlayerData.Instance;
				if (data == null || string.IsNullOrEmpty(data.Username) || ItemDatabase.ItemList == null) return false;
				var saved = SharedFiles.ReadAllText(ResultsFile);
				if (string.IsNullOrEmpty(saved)) return false;
				var lines = saved.Split('\n');
				if (lines.Length < 6 || lines[0] != "v2" || lines[1] != Clean(data.Username)) return false;

				var targets = new List<Target>();
				var owned = new List<Suggestion>();
				var all = new List<Suggestion>();
				for (var i = 5; i < lines.Length; i++) {
					var f = lines[i].Split('\t');
					if (f[0] == "M" && f.Length >= 5) {
						var set = SetOf(f[4]);
						if (set == null) continue;
						var mode = (GearMode)int.Parse(f[2], Invariant);
						var of = targets[int.Parse(f[1], Invariant)];
						of.ModeSets[mode] = set;
						of.ModeDps[mode] = double.Parse(f[3], Invariant);
						continue;
					}
					if (f[0] == "T" && f.Length >= 12) {
						var target = new Target { TaskId = int.Parse(f[1], Invariant), Name = f[10], AssignedName = f[11].Length > 0 ? f[11] : null };
						if (f[2] != "-") foreach (var floor in f[2].Split(',')) target.Floors.Add(int.Parse(floor, Invariant));
						target.Mode = (GearMode)int.Parse(f[3], Invariant);
						target.BestDps = double.Parse(f[4], Invariant);
						target.Best = SetOf(f[5]);
						target.PossibleMode = (GearMode)int.Parse(f[6], Invariant);
						target.PossibleDps = double.Parse(f[7], Invariant);
						target.Possible = SetOf(f[8]);
						target.AssignedDps = double.Parse(f[9], Invariant);
						targets.Add(target);
					} else if (f[0] == "S" && f.Length >= 7) {
						var set = SetOf(f[4]);
						if (set == null) continue;
						var group = new Suggestion {
							OfAll = f[1] == "1", Mode = (GearMode)int.Parse(f[2], Invariant), Open = int.Parse(f[3], Invariant),
							Set = set, Key = KeyOf(set), Existing = f[6].Length > 0 ? f[6] : null,
						};
						if (f[5].Length > 0)
							foreach (var at in f[5].Split(',')) {
								var target = targets[int.Parse(at, Invariant)];
								group.Targets.Add(target);
								if (!group.OfAll) target.Group = group;
							}
						(group.OfAll ? all : owned).Add(group);
					}
				}
				if (targets.Count == 0) return false;

				Targets.Clear(); Suggestions.Clear(); PossibleSuggestions.Clear(); ByEnemy.Clear(); ByFloor.Clear(); OwnedIds.Clear();
				Targets.AddRange(targets); Suggestions.AddRange(owned); PossibleSuggestions.AddRange(all);
				foreach (var target in Targets) {
					if (target.Tower) foreach (var floor in target.Floors) ByFloor[floor] = target;
					else ByEnemy[target.TaskId] = target;
				}
				foreach (var part in lines[3].Split(',')) if (int.TryParse(part, out var id)) OwnedIds.Add(id);
				CheckedAt = new DateTime(long.Parse(lines[2], Invariant), DateTimeKind.Utc);
				_context = lines[4].Length > 0 ? lines[4] : null;
				Problem = null; Stage = 2; Done = Targets.Count; Evaluations = 1;
				Finished = true;
				IdleLog.Info($"Best loadouts: brought back the check of {CheckedAt.Value.ToLocalTime():g} ({Targets.Count} enemies and floors).");
				return true;
			} catch (Exception e) {
				IdleLog.Error("Best loadouts: couldn't read the saved results.", e);
				return false;
			}
		}

		/// <summary>True when the gear worn or carried is no longer what it was at the last check.</summary>
		public static bool GearChanged() {
			if (!Finished || OwnedIds.Count == 0) return false;
			try {
				var gear = GearAdvisor.OwnedGear();
				if (gear == null) return false;
				var count = 0;
				foreach (var list in gear.Owned.Values)
					foreach (var item in list) {
						if (!OwnedIds.Contains(item.ItemId)) return true;
						count++;
					}
				return count != OwnedIds.Count;
			} catch { return false; }
		}

		#endregion

		/// <summary>Starts over with the enemies given. The work is spread over the coming frames.</summary>
		public static void Start(List<Target> targets, bool full = false) {
			if (!full && TryQuick(targets)) return;
			_only = null; Quick = false;
			Working = false; Finished = false; Refreshing = false; Problem = null; Done = 0; Evaluations = 0;
			Samples.Clear();
			LastBest.Clear(); Infos.Clear(); PossibleSuggestions.Clear(); Stage = 1;
			Targets.Clear(); Suggestions.Clear(); ByEnemy.Clear(); ByFloor.Clear(); CandidateCache.Clear();
			_work = null;
			try {
				_gear = GearAdvisor.OwnedGear();
				if (_gear == null || PlayerData.Instance == null || PlayerData.Instance.Combatant == null) {
					Problem = "The game isn't ready yet.";
					return;
				}
				foreach (var target in targets) {
					if (target.Foes.Count == 0) continue;
					Targets.Add(target);
					if (target.Tower) foreach (var floor in target.Floors) ByFloor[floor] = target;
					else ByEnemy[target.TaskId] = target;
				}
				if (Targets.Count == 0) { Problem = "No enemies were found to check."; return; }
				Prepare();
				_context = Context();
				if (!Check(Targets[0].Foes)) return;
				Clock.Restart();
				_work = Work();
				Working = true;
			} catch (Exception e) {
				Problem = "Something went wrong while starting. The log has the details.";
				IdleLog.Error("Best loadouts couldn't start.", e);
			}
		}

		/// <summary>Called every frame: does a few milliseconds of the work.</summary>
		public static void Tick() {
			if (!Working || _work == null) return;
			var frame = Stopwatch.StartNew();
			try {
				while (frame.Elapsed.TotalMilliseconds < FrameBudgetMs) {
					if (_work.MoveNext()) continue;
					Working = false; Finished = true; _work = null;
					if (Refreshing) { Refreshing = false; SaveResults(); break; }
					if (Quick) { Quick = false; CheckedAt = DateTime.UtcNow; SaveResults(); break; }
					SaveRecord();
					CheckedAt = DateTime.UtcNow;
					SaveResults();
					IdleLog.Info($"Best loadouts: {Targets.Count} enemies and floors, {Suggestions.Count} loadouts, " +
					             $"{PossibleSuggestions.Count} from all items, {Evaluations} estimates in {Clock.Elapsed.TotalSeconds:0.0} s " +
					             $"(owned gear alone: {OwnedEvaluations} in {OwnedSeconds:0.0} s).");
					break;
				}
			} catch (Exception e) {
				Working = false; _work = null; _only = null;
				if (Quick) { Quick = false; Finished = false; }
				if (Refreshing) { Refreshing = false; IdleLog.Error("Best loadouts: reading your loadouts again failed.", e); return; }
				Problem = "Something went wrong while comparing gear. The log has the details.";
				IdleLog.Error("Best loadouts failed.", e);
			}
		}
	}
}
