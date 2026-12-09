using System.Collections.Generic;
using Databases;
using IdleMMOServer.Scripts.Shared.Data.Items;
using Player;
using Scripts.Shared.Data.Content.Skills;

namespace IdlePlus.BestInSlot {

	// What the loadout advisor needs from the gear advisor: the gear owned, and what an item
	// gives to a combat skill in percent.
	public static partial class GearAdvisor {

		public class CombatGear {
			public readonly Dictionary<EquipmentSlot, Item> Worn = new Dictionary<EquipmentSlot, Item>();
			public readonly Dictionary<EquipmentSlot, List<Item>> Owned = new Dictionary<EquipmentSlot, List<Item>>();
		}

		private static Run _percentRun;

		/// <summary>Everything worn or in the inventory that the player may wear, by slot.</summary>
		public static CombatGear OwnedGear() {
			var data = PlayerData.Instance;
			if (data == null || data.Equipment == null || data.Inventory == null || data.Skills == null) return null;
			LoadCatalogue();
			var run = new Run { Context = new GearContext { Mode = GearMode.Melee }, Data = data };
			try {
				var skills = PlayerEnchantments.GetEnchantableSkillTypes();
				if (skills != null) for (var i = 0; i < skills.Count; i++) run.Enchantable.Add(skills[i]);
			} catch { /* treated as: anything can be enchanted */ }
			_percentRun = run;

			var gear = new CombatGear();
			var ids = new HashSet<int>();
			foreach (var slot in Slots) {
				gear.Owned[slot] = new List<Item>();
				try {
					if (!data.Equipment.TryGetItemInEquipmentSlot(slot, out var worn) || worn == null) continue;
					gear.Worn[slot] = worn;
					gear.Owned[slot].Add(worn);
					ids.Add(worn.ItemId);
				} catch { /* slot not in use */ }
			}
			var bag = data.Inventory.InventoryItems;
			if (bag != null)
				for (var i = 0; i < bag.Length; i++) {
					var entry = bag[i];
					var item = entry != null ? entry.Item : null;
					if (item == null || entry.ItemAmount <= 0) continue;
					if (!gear.Owned.TryGetValue(item.EquipmentSlot, out var list)) continue;
					if (!ids.Add(item.ItemId)) continue;
					if (Meets(run, item)) list.Add(item);
				}
			return gear;
		}

		/// <summary>Adds every item in the game that the player's levels allow to the lists of a slot.</summary>
		public static void AddEverything(CombatGear gear) {
			if (_percentRun == null) return;
			LoadCatalogue();
			foreach (var slot in Slots) {
				if (!Catalogue.TryGetValue(slot, out var every) || !gear.Owned.TryGetValue(slot, out var list)) continue;
				var have = new HashSet<int>();
				foreach (var item in list) have.Add(item.ItemId);
				foreach (var item in every)
					if (have.Add(item.ItemId) && Meets(_percentRun, item)) list.Add(item);
			}
		}

		/// <summary>The percentage an item gives to a skill, enchantment included. Call OwnedGear first.</summary>
		public static float PercentFor(Item item, Skill skill) =>
			item == null || _percentRun == null ? 0f : SkillPct(_percentRun, item, skill, false);

		public static bool WeaponSuits(GearMode mode, Item weapon) => WeaponFits(mode, weapon);
	}
}
