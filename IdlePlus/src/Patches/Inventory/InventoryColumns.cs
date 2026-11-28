using System;
using System.Globalization;
using System.IO;
using HarmonyLib;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using Player.Inventory;
using Popups;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Patches.Inventory {

	/// <summary>
	/// Lets the player choose how many columns the inventory has (the game
	/// uses 8). The choice is made with - and + buttons on the inventory
	/// management screen. The game's own grid sizing does the work: it is told
	/// the new column count and resizes the slots to fill the width, and the
	/// amount labels on each slot are scaled to match.
	/// </summary>
	[HarmonyPatch]
	public static class InventoryColumns {

		public const int MinColumns = 4;
		public const int MaxColumns = 16;

		private const string RowName = "IdlePlusInventoryColumns";
		private static readonly string[] BadgeNames = { "ItemAmountBackground", "TempAmountBackground", "CostBackground" };

		private static int _columns = -1; // -1: not loaded yet, 0: the game's own
		private static ResponsiveGridCellSize _grid;
		private static int _defaultColumns;
		private static bool _defaultLimit;
		private static TextMeshProUGUI _label;
		private static bool _loggedError;

		private static string SaveFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "inventory-columns.txt");

		private static int Columns {
			get {
				if (_columns >= 0) return _columns;
				_columns = 0;
				try {
					var text = SharedFiles.ReadAllText(SaveFile);
					if (text != null && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var saved) &&
					    saved >= MinColumns && saved <= MaxColumns) _columns = saved;
				} catch (Exception e) {
					IdleLog.Warn("Couldn't load the inventory column count: " + e.Message);
				}
				return _columns;
			}
		}

		private static int Shown => Columns > 0 ? Columns : (_defaultColumns > 0 ? _defaultColumns : 8);

		#region The grid

		[HarmonyPostfix]
		[HarmonyPatch(typeof(ResponsiveGridCellSize), nameof(ResponsiveGridCellSize.OnEnable))]
		private static void PostfixGridOnEnable(ResponsiveGridCellSize __instance) {
			try {
				if (!IsInventoryGrid(__instance)) return;
				if (_grid == null || _grid.Pointer != __instance.Pointer) {
					_grid = __instance;
					_defaultColumns = __instance.columns;
					_defaultLimit = __instance.limitMaxToBaseline;
				}
				if (Columns > 0) Configure();
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		// The game resized the slots (window resized, items added...): match the labels.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(ResponsiveGridCellSize), nameof(ResponsiveGridCellSize.Apply))]
		private static void PostfixGridApply(ResponsiveGridCellSize __instance) {
			try {
				if (_grid == null || _grid.Pointer != __instance.Pointer) return;
				ScaleBadges();
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		private static bool IsInventoryGrid(ResponsiveGridCellSize grid) {
			if (grid == null || grid.gameObject.name != "Content") return false;
			return grid.GetComponentInParent<global::UI.InventoryPage>() != null;
		}

		private static void Configure() {
			if (_grid == null) return;
			var columns = Columns > 0 ? Columns : _defaultColumns;
			_grid.columns = columns;
			// With fewer columns than the game's the slots have to grow past their designed size.
			_grid.limitMaxToBaseline = Columns > 0 && columns < _defaultColumns ? false : _defaultLimit;
			var layout = _grid._grid != null ? _grid._grid : _grid.GetComponent<GridLayoutGroup>();
			if (layout != null) {
				layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
				layout.constraintCount = columns;
			}
			_grid.Apply();
		}

		private static void ScaleBadges() {
			var layout = _grid._grid != null ? _grid._grid : _grid.GetComponent<GridLayoutGroup>();
			if (layout == null) return;
			var baseline = _grid.baselineCellSize.x;
			var factor = Columns > 0 && baseline > 1f ? Mathf.Clamp(layout.cellSize.x / baseline, 0.4f, 1.8f) : 1f;
			var scale = new Vector3(factor, factor, 1f);

			var content = _grid.transform;
			for (var i = 0; i < content.childCount; i++) {
				var slot = content.GetChild(i);
				foreach (var name in BadgeNames) {
					var badge = slot.Find(name);
					if (badge != null && badge.localScale != scale) badge.localScale = scale;
				}
			}
		}

		private static void SetColumns(int columns) {
			columns = Mathf.Clamp(columns, MinColumns, MaxColumns);
			_columns = columns;
			try { SharedFiles.WriteAllText(SaveFile, columns.ToString(CultureInfo.InvariantCulture)); }
			catch (Exception e) { IdleLog.Warn("Couldn't save the inventory column count: " + e.Message); }
			if (_grid != null) Configure();
			if (_label != null) _label.text = "Inventory columns: " + Shown;
		}

		#endregion

		#region Buttons on the inventory management screen

		[HarmonyPostfix]
		[HarmonyPatch(typeof(InventoryManagementPopup), nameof(InventoryManagementPopup.OnEnable))]
		private static void PostfixPopupOnEnable(InventoryManagementPopup __instance) {
			try { Attach(__instance); }
			catch (Exception e) { IdleLog.Error("Couldn't add the inventory columns buttons.", e); }
		}

		private static void Attach(InventoryManagementPopup popup) {
			var root = popup.transform;
			if (root.Find(RowName) != null) {
				if (_label != null) _label.text = "Inventory columns: " + Shown;
				return;
			}

			var source = root.Find("CombatAutoSellButton")?.GetComponent<RectTransform>();
			var sort = root.Find("SortButton")?.GetComponent<RectTransform>();
			var reset = root.Find("ResetSortCategories")?.GetComponent<RectTransform>();
			if (source == null) { IdleLog.Warn("Inventory columns: couldn't find the management screen's buttons."); return; }

			// One row below the last button, spaced like the game's own buttons.
			var step = sort != null && reset != null ? Mathf.Abs(sort.anchoredPosition.y - reset.anchoredPosition.y) : 0;
			if (step < source.rect.height || step > source.rect.height * 3) step = source.rect.height * 1.35f;

			var row = new GameObject(RowName).AddComponent<RectTransform>();
			row.SetParent(root, false);
			row.anchorMin = source.anchorMin;
			row.anchorMax = source.anchorMax;
			row.pivot = source.pivot;
			row.sizeDelta = source.sizeDelta;
			row.anchoredPosition = source.anchoredPosition - new Vector2(0, step);

			var width = source.rect.width;
			var side = Mathf.Min(source.rect.height * 1.2f, width * 0.22f);
			const float gap = 8f;

			var minus = Piece(source, row, "Minus", "-", 0, side);
			var middle = Piece(source, row, "Label", "Inventory columns: " + Shown, side + gap, width - 2 * (side + gap));
			var plus = Piece(source, row, "Plus", "+", width - side, side);

			// The middle piece only shows the number.
			foreach (var behaviour in new Behaviour[] { middle.GetComponent<Button>() })
				if (behaviour != null) UnityEngine.Object.DestroyImmediate(behaviour);
			_label = middle.GetComponentInChildren<TextMeshProUGUI>(true);

			SetAction(minus, () => SetColumns(Shown - 1));
			SetAction(plus, () => SetColumns(Shown + 1));
			IdleLog.Info($"Inventory columns buttons added (row at {row.anchoredPosition}, width {width}).");
		}

		private static GameObject Piece(RectTransform source, RectTransform row, string name, string text, float x, float width) {
			var obj = UnityEngine.Object.Instantiate(source.gameObject, row, false);
			obj.name = name;
			var rect = obj.GetComponent<RectTransform>();
			rect.anchorMin = rect.anchorMax = new Vector2(0, 0.5f);
			rect.pivot = new Vector2(0, 0.5f);
			rect.anchoredPosition = new Vector2(x, 0);
			rect.sizeDelta = new Vector2(width, source.rect.height);

			foreach (var localization in obj.GetComponentsInChildren<global::LocalizationText>(true))
				UnityEngine.Object.DestroyImmediate(localization);
			var label = obj.GetComponentInChildren<TextMeshProUGUI>(true);
			if (label != null) {
				if (CraftCalculatorPopup.Font == null) CraftCalculatorPopup.Font = label.font;
				label.text = text;
				label.enableWordWrapping = false;
				label.fontSizeMax = label.fontSize;
				label.fontSizeMin = 8;
				label.enableAutoSizing = true;
			}
			return obj;
		}

		private static void SetAction(GameObject obj, Action action) {
			var button = obj.GetComponent<Button>();
			// Drop the copied button's own action (it opened combat auto-sell).
			button.onClick = new Button.ButtonClickedEvent();
			button.onClick.AddListener((UnityAction)(() => {
				try { action(); }
				catch (Exception e) { IdleLog.Error("Inventory columns button failed.", e); }
			}));
		}

		#endregion

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Inventory columns failed.", e);
		}
	}
}
