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

		// The player's choice: a set number of columns, or as many as fit the width. Without a
		// saved choice it is 8, as the game has always had.
		private static bool _auto;

		private static void Load() {
			if (_columns >= 0) return;
			_columns = 8;
			try {
				var text = SharedFiles.ReadAllText(SaveFile);
				text = text != null ? text.Trim() : "";
				if (text == "auto") _auto = true;
				else if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var saved) &&
				         saved >= MinColumns && saved <= MaxColumns) _columns = saved;
			} catch (Exception e) {
				IdleLog.Warn("Couldn't load the inventory column count: " + e.Message);
			}
		}

		// How many columns of the game's normal slot size fit the inventory's width: 8 or more.
		private static int AutoCount() {
			if (_grid == null) return 8;
			var rect = _grid._rt != null ? _grid._rt : _grid.GetComponent<RectTransform>();
			var layout = _grid._grid != null ? _grid._grid : _grid.GetComponent<GridLayoutGroup>();
			if (rect == null || layout == null) return 8;
			var cell = _grid.baselineCellSize.x > 1f ? _grid.baselineCellSize.x : 50f;
			var gap = layout.spacing.x;
			var room = rect.rect.width - layout.padding.left - layout.padding.right + gap;
			return Mathf.Clamp(Mathf.FloorToInt(room / (cell + gap)), 8, 24);
		}

		private static int Columns {
			get {
				Load();
				return _auto ? AutoCount() : _columns;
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
					var own = __instance._grid != null ? __instance._grid : __instance.GetComponent<GridLayoutGroup>();
					if (own != null) { _defaultConstraint = own.constraint; _defaultCount = own.constraintCount; _defaultKnown = true; }
				}
				Configure();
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

		private static GridLayoutGroup.Constraint _defaultConstraint;
		private static int _defaultCount;
		private static bool _defaultKnown;
		private static float _lastWidth = -1f;
		private static string _lastState;

		// Ours is off: everything goes back to how the game had it, and the game lays the grid out.
		private static void Restore() {
			if (_grid == null) return;
			_grid.columns = _defaultColumns;
			_grid.limitMaxToBaseline = _defaultLimit;
			var layout = _grid._grid != null ? _grid._grid : _grid.GetComponent<GridLayoutGroup>();
			if (layout != null && _defaultKnown) {
				layout.constraint = _defaultConstraint;
				layout.constraintCount = _defaultCount;
			}
			_grid.Apply();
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
			Store(columns, false);
			if (_grid != null) Configure();
			ShowLabel();
		}

		private static void Store(int columns, bool auto) {
			Load();
			_columns = columns;
			_auto = auto;
			try { SharedFiles.WriteAllText(SaveFile, auto ? "auto" : columns.ToString(CultureInfo.InvariantCulture)); }
			catch (Exception e) { IdleLog.Warn("Couldn't save the inventory column count: " + e.Message); }
		}

		private static void ShowLabel() {
			Load();
			if (_label != null) _label.text = _columns == 8 ? "8 (default)" : _columns.ToString();
			if (_toggleLabel != null) _toggleLabel.text = _auto ? "Columns: auto width (" + Columns + ")" : "Columns: set width";
			if (_row != null && _row.gameObject.activeSelf == _auto) { _row.gameObject.SetActive(!_auto); }
		}

		#endregion

		#region The game's own setting

		// The game's own "Keep 8 slots per row" switch. It is a preference kept on this computer, like ours.
		private static bool GameKeeps {
			get {
				try { return global::Assets.Scripts.UI.Inventory.InventoryRowLock.KeepEight; }
				catch { return false; }
			}
			set {
				try {
					if (global::Assets.Scripts.UI.Inventory.InventoryRowLock.KeepEight != value) {
						global::Assets.Scripts.UI.Inventory.InventoryRowLock.KeepEight = value;
						IdleLog.Info("Inventory columns: the game's \"Keep 8 slots per row\" was switched " + (value ? "on." : "off."));
					}
					// The switch on the screen shows it too.
					if (_popup != null && _popup._keepEightToggle != null && _popup._keepEightToggle.On != value)
						_popup._keepEightToggle.On = value;
				} catch (Exception e) { LogOnce(e); }
			}
		}

		private static global::Assets.Scripts.UI.Inventory.InventoryRowLockBinder _binder;
		private static float _nextBinder;
		private static float _nextLook;

		/// <summary>
		/// Called every frame. Switching the game's setting on switches ours off, and the other
		/// way round (in SetColumns). If both are on when the game starts, ours was chosen last.
		/// </summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextLook) return;
			_nextLook = Time.unscaledTime + 0.5f;
			try {
				if (_popup != null && _row != null && _popup.gameObject.activeInHierarchy) Place();
				if (_grid == null) return;
				Follow();
				// Ours replaces the game's own row setting: its lock is kept off, and its switch and
				// the "more would fit" button at the top of the inventory are hidden.
				if (GameKeeps) GameKeeps = false;
				if (_popup != null && _popup._keepEightRow != null && _popup._keepEightRow.activeSelf) _popup._keepEightRow.SetActive(false);
				if (_binder == null && Time.unscaledTime >= _nextBinder) {
					_nextBinder = Time.unscaledTime + 5f;
					foreach (var found in Resources.FindObjectsOfTypeAll<global::Assets.Scripts.UI.Inventory.InventoryRowLockBinder>())
						if (found != null && found.gameObject.scene.IsValid()) { _binder = found; break; }
				}
				if (_binder != null && _binder._hintButton != null && _binder._hintButton.gameObject.activeSelf)
					_binder._hintButton.gameObject.SetActive(false);
				if (_grid._grid != null && _grid._grid.constraintCount != Columns) { Configure(); ScaleBadges(); ShowLabel(); }
			} catch (Exception e) { LogOnce(e); }
		}

		#endregion

		// The game doesn't always lay the grid out again when the window changes size. Do it for it,
		// in whichever mode is on, and note in the log what the game decided.
		private static void Follow() {
			var rect = _grid._rt != null ? _grid._rt : _grid.GetComponent<RectTransform>();
			if (rect == null || !_grid.gameObject.activeInHierarchy) return;
			var width = rect.rect.width;
			if (Mathf.Abs(width - _lastWidth) > 0.5f) {
				_lastWidth = width;
				Configure();
				ShowLabel();
			}
			var layout = _grid._grid != null ? _grid._grid : _grid.GetComponent<GridLayoutGroup>();
			if (layout == null) return;
			var state = $"ours {(_auto ? "auto " : "set ")}{Columns}, normal slot {_grid.baselineCellSize.x:0}, game's keep 8 {(GameKeeps ? "on" : "off")}, width {width:0}, " +
			            $"grid columns {_grid.columns}, laid out {layout.constraint} {layout.constraintCount}, cell {layout.cellSize.x:0}, " +
			            $"game would fit {SafeFit(width)}";
			if (state == _lastState) return;
			_lastState = state;
			IdleLog.Info("Inventory columns: " + state + ".");
		}

		private static string SafeFit(float width) {
			try { return _grid.ColumnsAtWidth(width) + " (" + _grid.ColumnCount(width, false) + " when not kept)"; }
			catch { return "?"; }
		}

		#region Buttons on the inventory management screen

		[HarmonyPostfix]
		[HarmonyPatch(typeof(InventoryManagementPopup), nameof(InventoryManagementPopup.OnEnable))]
		private static void PostfixPopupOnEnable(InventoryManagementPopup __instance) {
			try { Attach(__instance); }
			catch (Exception e) { IdleLog.Error("Couldn't add the inventory columns buttons.", e); }
		}

		private const string ToggleName = "IdlePlusInventoryColumnsToggle";
		private static InventoryManagementPopup _popup;
		private static RectTransform _row, _toggleRow, _source;
		private static TextMeshProUGUI _toggleLabel;
		private static float _step;
		private static Vector2 _placed;
		private static int _lastChosen;

		private static void Attach(InventoryManagementPopup popup) {
			var root = popup.transform;
			_popup = popup;
			if (root.Find(RowName) != null && _row != null && _toggleRow != null) {
				ShowLabel();
				Place();
				return;
			}

			var source = root.Find("CombatAutoSellButton")?.GetComponent<RectTransform>();
			var sort = root.Find("SortButton")?.GetComponent<RectTransform>();
			var reset = root.Find("ResetSortCategories")?.GetComponent<RectTransform>();
			if (source == null) { IdleLog.Warn("Inventory columns: couldn't find the management screen's buttons."); return; }
			_source = source;

			// Rows spaced like the game's own buttons.
			var step = sort != null && reset != null ? Mathf.Abs(sort.anchoredPosition.y - reset.anchoredPosition.y) : 0;
			if (step < source.rect.height || step > source.rect.height * 3) step = source.rect.height * 1.35f;
			_step = step;

			var width = source.rect.width;
			var side = Mathf.Min(source.rect.height * 1.2f, width * 0.22f);
			const float gap = 8f;

			// Our on/off, then the - and + under it.
			_toggleRow = NewRow(ToggleName, root, source);
			var toggle = Piece(source, _toggleRow, "Toggle", "", 0, width);
			_toggleLabel = toggle.GetComponentInChildren<TextMeshProUGUI>(true);
			SetAction(toggle, () => {
				Load();
				Store(_columns, !_auto);
				Configure();
				ScaleBadges();
				ShowLabel();
			});

			_row = NewRow(RowName, root, source);
			var minus = Piece(source, _row, "Minus", "-", 0, side);
			var middle = Piece(source, _row, "Label", "", side + gap, width - 2 * (side + gap));
			var plus = Piece(source, _row, "Plus", "+", width - side, side);

			// The middle piece only shows the number.
			foreach (var behaviour in new Behaviour[] { middle.GetComponent<Button>() })
				if (behaviour != null) UnityEngine.Object.DestroyImmediate(behaviour);
			_label = middle.GetComponentInChildren<TextMeshProUGUI>(true);

			SetAction(minus, () => { Load(); SetColumns(_columns - 1); });
			SetAction(plus, () => { Load(); SetColumns(_columns + 1); });
			ShowLabel();
			_placed = new Vector2(float.NaN, float.NaN);
			Place();
		}

		private static RectTransform NewRow(string name, Transform root, RectTransform source) {
			var row = new GameObject(name).AddComponent<RectTransform>();
			row.SetParent(root, false);
			row.anchorMin = source.anchorMin;
			row.anchorMax = source.anchorMax;
			row.pivot = source.pivot;
			row.sizeDelta = source.sizeDelta;
			return row;
		}

		// Our two rows go under the game's own row setting when it is shown, else under its last button.
		private static void Place() {
			if (_popup == null || _row == null || _toggleRow == null || _source == null) return;
			var root = _popup.transform;
			var drop = _step; // from the source button's middle down to our toggle's middle
			try {
				var gameRow = _popup._keepEightRow;
				if (gameRow != null && gameRow.activeInHierarchy) {
					var rect = gameRow.GetComponent<RectTransform>();
					if (rect != null) {
						var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
						rect.GetWorldCorners(corners);
						var bottom = float.MaxValue;
						for (var i = 0; i < 4; i++) bottom = Mathf.Min(bottom, root.InverseTransformPoint(corners[i]).y);
						var middle = root.InverseTransformPoint(_source.TransformPoint(_source.rect.center)).y;
						var under = middle - bottom + (_step - _source.rect.height) + _source.rect.height / 2f;
						if (under > drop) drop = under;
					}
				}
			} catch (Exception e) { LogOnce(e); }

			var at = _source.anchoredPosition - new Vector2(0, drop);
			if (at == _placed) return;
			_placed = at;
			_toggleRow.anchoredPosition = at;
			_row.anchoredPosition = at - new Vector2(0, _step);
			IdleLog.Info($"Inventory columns: our switch placed at {at}, the - and + at {_row.anchoredPosition} (the game's last button is at {_source.anchoredPosition}).");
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
