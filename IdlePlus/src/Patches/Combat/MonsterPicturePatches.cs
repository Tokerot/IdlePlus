using System;
using System.Collections.Generic;
using Assets.Scripts.Tasks;
using Combat;
using Databases;
using HarmonyLib;
using IdlePlus.TexturePack;
using IdlePlus.Utilities;
using Popups;
using Tasks;
using UnityEngine;

namespace IdlePlus.Patches.Combat {

	/// <summary>
	/// A texture pack's monster pictures were only used on the combat page's
	/// cards and in the fight itself. These cover the other places a monster's
	/// picture is shown: the screen you get after clicking a monster (before
	/// the fight starts), the monsters listed on the exterminating page, and
	/// the kill goal counter.
	/// </summary>
	[HarmonyPatch]
	public static class MonsterPicturePatches {

		// Which area each monster belongs to, by name. Packs file pictures under the area.
		private static Dictionary<string, string> _areas;
		private static bool _loggedError;

		/// <summary>The active pack's picture for a monster, or null if it has none.</summary>
		public static Sprite For(string name, string area = null) {
			var pack = TexturePackManager.CurrentPack;
			if (pack == null || string.IsNullOrEmpty(name)) return null;
			if (string.IsNullOrEmpty(area)) area = AreaOf(name);
			return string.IsNullOrEmpty(area) ? null : pack.TryGetCombatSprite(area, name);
		}

		private static string AreaOf(string name) {
			if (_areas == null || _areas.Count == 0) {
				var areas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				var tasks = TaskDatabase.Tasks;
				if (tasks != null)
					foreach (var byType in tasks) {
						if (byType.Value == null) continue;
						foreach (var entry in byType.Value) {
							var task = entry.Value;
							if (task == null || string.IsNullOrEmpty(task.Name) || task.EnemyHealth <= 0) continue;
							var area = task.IdentifiableType;
							areas[task.Name] = string.IsNullOrEmpty(area) ? "clan_boss" : area;
						}
					}
				_areas = areas;
			}
			return _areas.TryGetValue(name, out var found) ? found : null;
		}

		private static void Apply(UnityEngine.UI.Image image, string name, string area = null) {
			try {
				if (image == null) return;
				var sprite = For(name, area);
				if (sprite != null) image.sprite = sprite;
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Couldn't apply a texture pack's monster picture.", e);
			}
		}

		// The screen shown after clicking a monster, before the fight starts.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITaskCombatLobby), nameof(UITaskCombatLobby.Setup))]
		private static void PostfixLobby(UITaskCombatLobby __instance, JobTask task) {
			if (task != null) Apply(__instance._iconImage, task.Name, task.IdentifiableType);
		}

		// The monsters listed under each expert on the exterminating page.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(ExterminatingMonsterEntry), nameof(ExterminatingMonsterEntry.Setup))]
		private static void PostfixExterminatingEntry(ExterminatingMonsterEntry __instance, ExterminatingAssignment assignment) {
			if (assignment != null) Apply(__instance._iconImage, assignment.MonsterName);
		}

		// The "kills towards your goal" counter in a fight.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(CombatKillGoalCounter), nameof(CombatKillGoalCounter.Setup))]
		private static void PostfixKillGoal(CombatKillGoalCounter __instance, JobTask task) {
			if (task != null) Apply(__instance._enemyIcon, task.Name, task.IdentifiableType);
		}
	}
}
