using System;
using HarmonyLib;
using IdlePlus.Utilities;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Calculator {

	/// <summary>
	/// Adds a small button to the top left corner of every task card that
	/// turns ingredients into an item. The button only opens the calculator,
	/// it has its own click target so pressing it doesn't start the task.
	/// </summary>
	[HarmonyPatch]
	public static class TaskCalculatorButtonPatch {

		private const string ButtonName = "IdlePlusCraftCalculatorButton";
		private static readonly Color ButtonColor = new Color(0.12f, 0.14f, 0.19f, 0.92f);

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITaskWithCosts), nameof(UITaskWithCosts.Setup))]
		private static void PostfixSetup(UITaskWithCosts __instance) => Attach(__instance);

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITaskBrewing), nameof(UITaskBrewing.Setup))]
		private static void PostfixSetupBrewing(UITaskBrewing __instance) => Attach(__instance);

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UITaskMultiReq), nameof(UITaskMultiReq.Setup))]
		private static void PostfixSetupMultiReq(UITaskMultiReq __instance) => Attach(__instance);

		private static void Attach(UITaskWithCosts card) {
			// Never let our button break the game's own card setup.
			try {
				if (card == null) return;
				var task = card.Task;
				var craftable = global::IdlePlus.Settings.ModSettings.Features.CraftCalculator.Value &&
				                task != null && task.ItemReward > 0 && task.Costs != null && task.Costs.Length > 0;

				var existing = card.transform.Find(ButtonName);
				if (existing != null) {
					existing.gameObject.SetActive(craftable);
					return;
				}
				if (!craftable) return;

				if (CraftCalculatorPopup.Font == null && card._nameText != null)
					CraftCalculatorPopup.Font = card._nameText.font;

				var obj = new GameObject(ButtonName);
				var rect = obj.AddComponent<RectTransform>();
				rect.SetParent(card.transform, false);
				rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
				rect.anchoredPosition = new Vector2(6, -6);
				rect.sizeDelta = new Vector2(34, 34);
				rect.SetAsLastSibling();

				// Keep the card's layout groups from moving or resizing us.
				obj.AddComponent<LayoutElement>().ignoreLayout = true;

				var image = obj.AddComponent<Image>();
				image.color = ButtonColor;
				var button = obj.AddComponent<Button>();
				button.targetGraphic = image;
				button.onClick.AddListener((UnityAction)(() => {
					try { CraftCalculatorPopup.Show(card); }
					catch (Exception e) { IdleLog.Error("Failed to open the craft calculator.", e); }
				}));

				var label = CraftCalculatorPopup.Text("Label", rect, "$", 22, TextAlignmentOptions.Center);
				label.rectTransform.anchorMin = Vector2.zero;
				label.rectTransform.anchorMax = Vector2.one;
				label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
				label.color = new Color(1f, 0.82f, 0.38f, 1f);
				label.fontStyle = FontStyles.Bold;
			} catch (Exception e) {
				IdleLog.Error("Failed to add the craft calculator button to a task card.", e);
			}
		}
	}
}
