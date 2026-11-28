using System;
using System.Collections.Generic;
using HarmonyLib;
using IdlePlus.Attributes;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Patches.Tasks {

	/// <summary>
	/// Makes the coloured box behind each task card more see-through, so a
	/// wallpaper shows through, while the text, item picture and progress bar
	/// stay fully visible. Only the card's own background image is touched.
	/// </summary>
	[HarmonyPatch]
	public static class TaskCardOpacityPatch {

		/// <summary>How much of the card background remains, per setting option.</summary>
		private static readonly float[] Factors = { 1f, 0.75f, 0.5f, 0.25f, 0.1f, 0f };

		// The alpha each card background had before we touched it.
		private static readonly Dictionary<int, float> OriginalAlpha = new Dictionary<int, float>();
		private static bool _subscribed;
		private static bool _loggedError;

		[InitializeOnce(OnSceneLoad = "*")]
		private static void InitializeOnce() {
			if (_subscribed) return;
			_subscribed = true;
			ModSettings.UI.TaskCardBackground.OnValueChanged += _ => ApplyToAll();
		}

		/// <summary>Runs on every login: the cards are rebuilt then.</summary>
		[Initialize]
		private static void Initialize() {
			OriginalAlpha.Clear();
			if (ModSettings.UI.TaskCardBackground.Value == 0) return;
			// Give the game a moment to build its pages first.
			IdleTasks.Delay(2f, ApplyToAll);
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITask), nameof(UITask.Setup))]
		private static void PostfixSetup(UITask __instance) => Apply(__instance);

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITask), nameof(UITask.OnEnable))]
		private static void PostfixOnEnable(UITask __instance) => Apply(__instance);

		private static void ApplyToAll() {
			try {
				foreach (var card in Resources.FindObjectsOfTypeAll<UITask>()) {
					if (card == null || !card.gameObject.scene.IsValid()) continue;
					Apply(card);
				}
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		private static void Apply(UITask card) {
			try {
				if (card == null) return;
				var image = card.GetComponent<Image>();
				if (image == null) return;

				var id = image.GetInstanceID();
				var option = ModSettings.UI.TaskCardBackground.Value;
				var known = OriginalAlpha.TryGetValue(id, out var original);

				// Never touched and nothing to change: leave the card exactly as the game made it.
				if (!known && option == 0) return;
				if (!known) {
					original = image.color.a;
					OriginalAlpha[id] = original;
				}

				var factor = option >= 0 && option < Factors.Length ? Factors[option] : 1f;
				var color = image.color;
				var alpha = original * factor;
				if (Math.Abs(color.a - alpha) < 0.001f) return;
				color.a = alpha;
				image.color = color;
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Task card transparency failed.", e);
		}
	}
}
