using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Databases;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using IdlePlus.Webhooks;
using Player;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Todo {

	/// <summary>
	/// A small list the player keeps on screen: notes they tick off themselves,
	/// and items they want, which tick themselves once the inventory holds
	/// enough. Items can carry a price, which makes the list a shopping list;
	/// its "Buy" button only opens the market's own buy form, filled in. The
	/// list is kept per character in a file on this computer.
	/// </summary>
	public static class TodoList {

		private const float Width = 440f, HeaderHeight = 34f, RowHeight = 28f, FootHeight = 34f, InputHeight = 36f;
		private const int MaxRows = 10;
		private const string Good = "#7CD67C", Dim = "#9AA3B2", Gold = "#FFD060";

		private class Entry {
			public bool Item, Done;
			public int ItemId;
			public long Goal, Price;
			public string Text = "";
			public bool Level;   // Text is a skill's name and Goal the level wanted
			public long Have;   // worked out while showing
		}

		private class Row {
			public RectTransform Rect;
			public TextMeshProUGUI Tick, Text;
			public GameObject Buy;
		}

		private static readonly List<Entry> Entries = new List<Entry>();
		private static readonly List<Row> Rows = new List<Row>();
		private static GameObject _root;
		private static Canvas _canvas;
		private static RectTransform _panel, _header, _body, _inputRow;
		private static TextMeshProUGUI _title, _foot, _collapseLabel, _hint;
		private static TMP_InputField _input;
		private static string _for, _message;
		private static Vector2 _position = new Vector2(20, -220);
		private static bool _collapsed, _dirty, _dragging, _told;
		private static int _scroll, _editing = -2;   // -2: not typing, -1: a new note, otherwise the entry being changed
		private static float _next, _saveAt, _messageUntil;
		private static Vector2 _dragFrom, _dragStart;

		#region For the rest of the mod

		/// <summary>Asks for <paramref name="more"/> of an item on top of what the player has now.</summary>
		public static void AddMore(Item item, long more, long price = 0) {
			if (item == null) return;
			AddTotal(item, Owned(item) + Math.Max(1, more), price);
		}

		/// <summary>Asks for the player to hold <paramref name="total"/> of an item.</summary>
		public static void AddTotal(Item item, long total, long price = 0) {
			try {
				if (item == null || !ModSettings.Features.TodoList.Value) return;
				Entry entry = null;
				foreach (var other in Entries)
					if (other.Item && other.ItemId == item.ItemId && other.Have < other.Goal) { entry = other; break; }
				if (entry == null) { entry = new Entry { Item = true, ItemId = item.ItemId }; Entries.Add(entry); }
				entry.Goal = Math.Max(entry.Goal, Math.Max(1, total));
				if (price > 0) entry.Price = price;
				entry.Have = Owned(item);
				Say("Added " + BossDrops.ItemName(item.ItemId) + ". Click its line to change the amount.");
				_collapsed = false;
				Changed();
			} catch (Exception e) { Once(e); }
		}

		public static bool Enabled => ModSettings.Features.TodoList.Value;

		/// <summary>A few words for the top bar's button.</summary>
		public static string Summary { get; private set; } = "To-do";

		/// <summary>The top bar's button: shows or hides the list under the bar.</summary>
		public static void ToggleOpen() {
			_collapsed = !_collapsed;
			StopTyping();
			Changed();
		}

		// With the top bar showing, the list hangs under it at the right and can't be dragged.
		private static bool Docked => global::IdlePlus.TopBar.TopBar.Active;
		private static bool _wasDocked;

		private static void Place() {
			var docked = Docked;
			if (docked) {
				var scale = _canvas != null && _canvas.scaleFactor > 0.01f ? _canvas.scaleFactor : 1f;
				_panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(1, 1);
				_panel.anchoredPosition = new Vector2(-6, -global::IdlePlus.TopBar.TopBar.Pixels / scale - 2);
			} else if (_wasDocked || _panel.pivot.x > 0.5f) {
				_panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0, 1);
				_panel.anchoredPosition = _position;
			}
			_wasDocked = docked;
			var show = !docked || !_collapsed;
			if (_panel.gameObject.activeSelf != show) _panel.gameObject.SetActive(show);
		}

		#endregion

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				var data = PlayerData.Instance;
				var name = data != null ? data.Username : null;
				var show = Enabled && !string.IsNullOrEmpty(name);
				if (!show) { if (_root != null && _root.activeSelf) _root.SetActive(false); return; }
				if (_root == null) Build();
				if (name != _for) Load(name);
				if (!_root.activeSelf) { _root.SetActive(true); _dirty = true; }

				Place();
				if (!Docked) Drag();
				if (_editing != -2 && Input.GetKeyDown(KeyCode.Escape)) StopTyping();
				if (!_collapsed && Entries.Count > MaxRows && Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f &&
				    RectTransformUtility.RectangleContainsScreenPoint(_panel, Input.mousePosition, null)) {
					_scroll = Mathf.Clamp(_scroll - (Input.mouseScrollDelta.y > 0 ? 1 : -1), 0, Entries.Count - MaxRows);
					_dirty = true;
				}

				if (_dirty || Time.unscaledTime >= _next) {
					_next = Time.unscaledTime + 0.5f;
					_dirty = false;
					Draw();
				}
				if (_saveAt > 0 && Time.unscaledTime >= _saveAt) Save();
			} catch (Exception e) { Once(e); }
		}

		private static void Once(Exception e) {
			if (_told) return;
			_told = true;
			IdleLog.Error("To-do list failed.", e);
		}

		private static void Changed() { _dirty = true; _saveAt = Time.unscaledTime + 1f; }
		private static void Say(string message) { _message = message; _messageUntil = Time.unscaledTime + 6f; }

		private static long Owned(Item item) {
			var data = PlayerData.Instance;
			var inventory = data != null ? data.Inventory : null;
			return inventory != null && item != null ? inventory.GetItemAmount(item, false, false, false) : 0;
		}

		// A skill by the name the game gives it, however it was typed; null when there is none.
		private static string SkillNamed(string typed) {
			foreach (var name in Enum.GetNames(typeof(Scripts.Shared.Data.Content.Skills.Skill)))
				if (name != "None" && string.Equals(name, typed, StringComparison.OrdinalIgnoreCase)) return name;
			return null;
		}

		private static string Pretty(string skill) => BossDrops.Spaced(skill);

		private static long LevelOf(string skill) {
			try {
				var data = PlayerData.Instance;
				if (data == null || data.Skills == null) return 0;
				return Enum.TryParse<Scripts.Shared.Data.Content.Skills.Skill>(skill, true, out var found) ? data.Skills.GetLevel(found) : 0;
			} catch { return 0; }
		}

		private static Item ItemOf(int id) => ItemDatabase.ItemList.TryGetValue(id, out var item) ? item : null;

		private static string Short(double value) {
			var size = Math.Abs(value);
			if (size >= 1e9) return (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B";
			if (size >= 1e6) return (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
			if (size >= 1e4) return (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K";
			return value.ToString("N0", CultureInfo.InvariantCulture);
		}

		#region Showing

		private static void Draw() {
			var left = 0;
			double cost = 0;
			foreach (var entry in Entries) {
				if (entry.Item) {
					entry.Have = Owned(ItemOf(entry.ItemId));
					entry.Done = entry.Have >= entry.Goal;
					if (!entry.Done && entry.Price > 0) cost += (double)(entry.Goal - entry.Have) * entry.Price;
				}
				if (entry.Level) {
					entry.Have = LevelOf(entry.Text);
					entry.Done = entry.Have >= entry.Goal;
				}
				if (!entry.Done) left++;
			}
			Summary = Entries.Count == 0 ? "To-do" : $"To-do  <color={Dim}>{Entries.Count - left} of {Entries.Count}</color>";
			_title.text = Entries.Count == 0 ? "To-do" : $"To-do  <color={Dim}>{Entries.Count - left} of {Entries.Count} done</color>";
			_collapseLabel.text = _collapsed ? "+" : "-";

			var shown = _collapsed ? 0 : Math.Min(MaxRows, Entries.Count);
			_scroll = Mathf.Clamp(_scroll, 0, Math.Max(0, Entries.Count - MaxRows));
			for (var i = 0; i < Rows.Count; i++) {
				var row = Rows[i];
				var on = i < shown;
				if (row.Rect.gameObject.activeSelf != on) row.Rect.gameObject.SetActive(on);
				if (!on) continue;
				var entry = Entries[_scroll + i];
				row.Tick.text = entry.Done ? $"<color={Good}>✓</color>" : "";
				string text;
				if (entry.Level) text = Pretty(entry.Text) + $" level  <color={Dim}>" + entry.Have + " / " + entry.Goal + "</color>";
				else if (!entry.Item) text = entry.Text;
				else {
					text = BossDrops.ItemName(entry.ItemId) + $"  <color={Dim}>" + Short(entry.Have) + " / " + Short(entry.Goal) + "</color>";
					if (!entry.Done && entry.Price > 0)
						text += $"  <color={Gold}>" + Short((double)(entry.Goal - entry.Have) * entry.Price) + "</color>";
				}
				row.Text.text = entry.Done ? $"<color={Good}><s>" + text + "</s></color>" : text;
				var buy = entry.Item && !entry.Done && entry.Price > 0;
				if (row.Buy.activeSelf != buy) row.Buy.SetActive(buy);
				row.Text.rectTransform.offsetMax = new Vector2(buy ? -92 : -34, 0);
			}

			var typing = _editing != -2 && !_collapsed;
			if (_inputRow.gameObject.activeSelf != typing) _inputRow.gameObject.SetActive(typing);
			var bodyHeight = _collapsed ? 0 : shown * RowHeight + (typing ? InputHeight : 0) + FootHeight;
			_body.gameObject.SetActive(!_collapsed);
			_body.sizeDelta = new Vector2(0, bodyHeight);
			_inputRow.anchoredPosition = new Vector2(0, -shown * RowHeight);
			_panel.sizeDelta = new Vector2(Width, HeaderHeight + bodyHeight);

			if (Time.unscaledTime < _messageUntil && _message != null) _foot.text = _message;
			else if (typing) _foot.text = _editing == -1 ? "Type a note, then Enter." : "Amount, or amount @ price. Enter to keep.";
			else if (Entries.Count == 0) _foot.text = "Shift + middle click an item to add it.";
			else if (cost > 0) _foot.text = $"Left to buy: <color={Gold}>" + Short(cost) + "</color>";
			else if (Entries.Count > MaxRows) _foot.text = $"{_scroll + 1}-{_scroll + shown} of {Entries.Count}. Scroll for more.";
			else _foot.text = "";
		}

		private static void Drag() {
			if (!_dragging) {
				if (!Input.GetMouseButtonDown(0)) return;
				if (!RectTransformUtility.RectangleContainsScreenPoint(_title.rectTransform, Input.mousePosition, null)) return;
				_dragging = true;
				_dragFrom = Input.mousePosition;
				_dragStart = _position;
				return;
			}
			var scale = _canvas != null && _canvas.scaleFactor > 0.01f ? _canvas.scaleFactor : 1f;
			var moved = ((Vector2)Input.mousePosition - _dragFrom) / scale;
			var wide = Screen.width / scale;
			var high = Screen.height / scale;
			_position = new Vector2(Mathf.Clamp(_dragStart.x + moved.x, 0, Mathf.Max(0, wide - Width)),
				Mathf.Clamp(_dragStart.y + moved.y, -Mathf.Max(0, high - HeaderHeight), 0));
			_panel.anchoredPosition = _position;
			if (Input.GetMouseButton(0)) return;
			_dragging = false;
			_saveAt = Time.unscaledTime + 1f;
		}

		#endregion

		#region Buttons

		private static Entry At(int slot) {
			var index = _scroll + slot;
			return index >= 0 && index < Entries.Count ? Entries[index] : null;
		}

		private static void Press(int slot) {
			var entry = At(slot);
			if (entry == null) return;
			if (entry.Level) return;
			if (!entry.Item) { entry.Done = !entry.Done; Changed(); return; }
			_editing = _scroll + slot;
			_input.text = entry.Goal.ToString(CultureInfo.InvariantCulture) + (entry.Price > 0 ? " @ " + entry.Price.ToString(CultureInfo.InvariantCulture) : "");
			StartTyping();
		}

		private static void Buy(int slot) {
			var entry = At(slot);
			var item = entry != null ? ItemOf(entry.ItemId) : null;
			if (item == null || entry.Price <= 0 || entry.Have >= entry.Goal) return;
			// Opens the market's own buy form with the numbers in it; the player confirms it there.
			MarketActions.OpenBuyOffer(item, entry.Goal - entry.Have, entry.Price);
		}

		private static void Remove(int slot) {
			var index = _scroll + slot;
			if (index < 0 || index >= Entries.Count) return;
			Entries.RemoveAt(index);
			StopTyping();
			Changed();
		}

		private static void ClearDone() {
			Entries.RemoveAll(entry => entry.Done);
			StopTyping();
			Changed();
		}

		private static void NewNote() {
			_collapsed = false;
			_editing = -1;
			_input.text = "";
			StartTyping();
		}

		private static void StartTyping() {
			_dirty = true;
			Draw();
			_hint.text = _editing == -1 ? "A note, or a level such as: mining 90" : "1000 @ 18";
			_input.ActivateInputField();
		}

		private static void StopTyping() {
			if (_editing == -2) return;
			_editing = -2;
			_dirty = true;
		}

		private static void Submit(string typed) {
			try {
				typed = (typed ?? "").Trim();
				if (_editing == -1) {
					// "mining 90" is a level to reach, which ticks itself; anything else is a note.
					var words = typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
					if (words.Length == 2 && int.TryParse(words[1], out var level) && level > 1 && level <= 200 && SkillNamed(words[0]) != null)
						Entries.Add(new Entry { Level = true, Text = SkillNamed(words[0]), Goal = level });
					else if (typed.Length > 0) Entries.Add(new Entry { Text = typed.Replace('\t', ' ').Replace('\n', ' ').Replace("<", "‹") });
				} else if (_editing >= 0 && _editing < Entries.Count && typed.Length > 0) {
					var entry = Entries[_editing];
					var parts = typed.Split(new[] { '@', ' ' }, StringSplitOptions.RemoveEmptyEntries);
					if (parts.Length > 0 && Number(parts[0], out var goal) && goal > 0) entry.Goal = goal;
					else Say("That isn't a number. Try 1000, 25k or 1000 @ 18.");
					if (parts.Length > 1) { if (Number(parts[1], out var price) && price >= 0) entry.Price = price; }
					else if (typed.IndexOf('@') < 0 && parts.Length == 1) { /* the price stays */ }
				}
				_editing = -2;
				Changed();
			} catch (Exception e) { Once(e); }
		}

		// A whole number, which may end in k, m or b.
		private static bool Number(string text, out long value) {
			value = 0;
			text = text.Trim().Replace(",", "").ToLowerInvariant();
			if (text.Length == 0) return false;
			double times = 1;
			var last = text[text.Length - 1];
			if (last == 'k') times = 1e3; else if (last == 'm') times = 1e6; else if (last == 'b') times = 1e9;
			if (times > 1) text = text.Substring(0, text.Length - 1);
			if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
			number *= times;
			if (number < 0 || number > 9e15) return false;
			value = (long)Math.Round(number);
			return true;
		}

		#endregion

		#region File

		private static string FileFor(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "todo-" + safe + ".txt");
		}

		private static void Load(string name) {
			if (_for != null && _saveAt > 0) Save();
			_for = name;
			Entries.Clear();
			_editing = -2;
			_scroll = 0;
			var text = SharedFiles.ReadAllText(FileFor(name));
			if (text != null) {
				foreach (var raw in text.Split('\n')) {
					var line = raw.TrimEnd('\r');
					var parts = line.Split('\t');
					if (parts[0] == "panel" && parts.Length >= 4) {
						float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x);
						float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y);
						_position = new Vector2(x, y);
						_collapsed = parts[3] == "1";
					} else if (parts.Length >= 6 && (parts[0] == "item" || parts[0] == "note" || parts[0] == "level")) {
						var entry = new Entry { Level = parts[0] == "level", Item = parts[0] == "item", Done = parts[1] == "1", Text = parts[5] };
						int.TryParse(parts[2], out entry.ItemId);
						long.TryParse(parts[3], out entry.Goal);
						long.TryParse(parts[4], out entry.Price);
						if (!entry.Item || entry.ItemId > 0) Entries.Add(entry);
					}
				}
			}
			_panel.anchoredPosition = _position;
			_dirty = true;
		}

		private static void Save() {
			_saveAt = 0;
			if (_for == null) return;
			try {
				var text = new StringBuilder();
				text.Append("panel\t").Append(_position.x.ToString("0", CultureInfo.InvariantCulture)).Append('\t')
					.Append(_position.y.ToString("0", CultureInfo.InvariantCulture)).Append('\t').Append(_collapsed ? "1" : "0").Append('\n');
				foreach (var entry in Entries)
					text.Append(entry.Level ? "level" : entry.Item ? "item" : "note").Append('\t').Append(entry.Done ? "1" : "0").Append('\t').Append(entry.ItemId).Append('\t')
						.Append(entry.Goal).Append('\t').Append(entry.Price).Append('\t').Append(entry.Text).Append('\n');
				File.WriteAllText(FileFor(_for), text.ToString());
			} catch (Exception e) { IdleLog.Warn("To-do list: couldn't save: " + e.Message); }
		}

		#endregion

		private static RectTransform Small(string name, Transform parent, string label, Action press, float size = 18) {
			var button = LoadoutWindow.MakeButton(name, parent, label, press);
			var text = button.GetComponentInChildren<TextMeshProUGUI>(true);
			text.fontSize = size;
			text.enableWordWrapping = false;
			return button;
		}

		private static void Build() {
			_root = new GameObject("IdlePlusTodo");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			Object.DontDestroyOnLoad(_root);
			_canvas = _root.AddComponent<Canvas>();
			_canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			_canvas.sortingOrder = 120;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			_panel = LoadoutWindow.NewRect("Panel", _root.transform);
			_panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0, 1);
			_panel.anchoredPosition = _position;
			_panel.sizeDelta = new Vector2(Width, HeaderHeight);
			_panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.94f);

			_header = LoadoutWindow.NewRect("Header", _panel);
			_header.anchorMin = new Vector2(0, 1); _header.anchorMax = new Vector2(1, 1); _header.pivot = new Vector2(0.5f, 1);
			_header.sizeDelta = new Vector2(0, HeaderHeight);
			_header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			_title = CraftCalculatorPopup.Text("Title", _header, "To-do", 18, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_title.rectTransform, 12, 0, 76, 0);
			_title.richText = true;
			_title.enableWordWrapping = false;
			_title.fontStyle = FontStyles.Bold;
			var note = Small("Note", _header, "+ Note", NewNote, 15);
			note.anchorMin = note.anchorMax = note.pivot = new Vector2(1, 0.5f);
			note.anchoredPosition = new Vector2(-38, 0);
			note.sizeDelta = new Vector2(72, 26);
			LoadoutWindow.Stretch(_title.rectTransform, 12, 0, 118, 0);
			var collapse = Small("Collapse", _header, "-", () => { _collapsed = !_collapsed; StopTyping(); Changed(); }, 20);
			collapse.anchorMin = collapse.anchorMax = collapse.pivot = new Vector2(1, 0.5f);
			collapse.anchoredPosition = new Vector2(-6, 0);
			collapse.sizeDelta = new Vector2(26, 26);
			_collapseLabel = collapse.GetComponentInChildren<TextMeshProUGUI>(true);

			_body = LoadoutWindow.NewRect("Body", _panel);
			_body.anchorMin = new Vector2(0, 1); _body.anchorMax = new Vector2(1, 1); _body.pivot = new Vector2(0.5f, 1);
			_body.anchoredPosition = new Vector2(0, -HeaderHeight);

			Rows.Clear();
			for (var i = 0; i < MaxRows; i++) {
				var slot = i;
				var row = new Row { Rect = LoadoutWindow.NewRect("Row" + i, _body) };
				row.Rect.anchorMin = new Vector2(0, 1); row.Rect.anchorMax = new Vector2(1, 1); row.Rect.pivot = new Vector2(0.5f, 1);
				row.Rect.anchoredPosition = new Vector2(0, -i * RowHeight);
				row.Rect.sizeDelta = new Vector2(0, RowHeight);

				var line = Small("Line", row.Rect, "", () => Press(slot), 16);
				LoadoutWindow.Stretch(line, 4, 1, 4, 1);
				line.GetComponent<Image>().color = i % 2 == 0 ? new Color(1f, 1f, 1f, 0.04f) : new Color(1f, 1f, 1f, 0.01f);
				row.Text = line.GetComponentInChildren<TextMeshProUGUI>(true);
				row.Text.alignment = TextAlignmentOptions.Left;
				row.Text.richText = true;
				row.Text.overflowMode = TextOverflowModes.Ellipsis;
				row.Text.rectTransform.offsetMin = new Vector2(30, 0);
				row.Tick = CraftCalculatorPopup.Text("Tick", line, "", 18, TextAlignmentOptions.Center);
				row.Tick.rectTransform.anchorMin = new Vector2(0, 0); row.Tick.rectTransform.anchorMax = new Vector2(0, 1);
				row.Tick.rectTransform.pivot = new Vector2(0, 0.5f);
				row.Tick.rectTransform.anchoredPosition = new Vector2(4, 0);
				row.Tick.rectTransform.sizeDelta = new Vector2(22, 0);
				row.Tick.raycastTarget = false;

				var buy = Small("Buy", row.Rect, "Buy", () => Buy(slot), 14);
				buy.anchorMin = buy.anchorMax = buy.pivot = new Vector2(1, 0.5f);
				buy.anchoredPosition = new Vector2(-36, 0);
				buy.sizeDelta = new Vector2(52, 22);
				buy.GetComponent<Image>().color = new Color(0.20f, 0.36f, 0.24f, 1f);
				row.Buy = buy.gameObject;
				var remove = Small("Remove", row.Rect, "x", () => Remove(slot), 15);
				remove.anchorMin = remove.anchorMax = remove.pivot = new Vector2(1, 0.5f);
				remove.anchoredPosition = new Vector2(-8, 0);
				remove.sizeDelta = new Vector2(22, 22);
				Rows.Add(row);
			}

			// Where a note or an amount is typed.
			_inputRow = LoadoutWindow.NewRect("Input", _body);
			_inputRow.anchorMin = new Vector2(0, 1); _inputRow.anchorMax = new Vector2(1, 1); _inputRow.pivot = new Vector2(0.5f, 1);
			_inputRow.sizeDelta = new Vector2(0, InputHeight);
			var field = LoadoutWindow.NewRect("Field", _inputRow);
			LoadoutWindow.Stretch(field, 6, 3, 6, 3);
			var fieldImage = field.gameObject.AddComponent<Image>();
			fieldImage.color = new Color(0.05f, 0.06f, 0.08f, 1f);
			var viewport = LoadoutWindow.NewRect("TextArea", field);
			LoadoutWindow.Stretch(viewport, 8, 2, 8, 2);
			viewport.gameObject.AddComponent<RectMask2D>();
			_hint = CraftCalculatorPopup.Text("Hint", viewport, "", 16, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_hint.rectTransform);
			_hint.color = new Color(0.5f, 0.53f, 0.6f, 1f);
			_hint.raycastTarget = false;
			var fieldText = CraftCalculatorPopup.Text("Text", viewport, "", 16, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(fieldText.rectTransform);
			fieldText.raycastTarget = false;
			_input = field.gameObject.AddComponent<TMP_InputField>();
			_input.textViewport = viewport;
			_input.textComponent = fieldText;
			_input.placeholder = _hint;
			_input.targetGraphic = fieldImage;
			_input.characterLimit = 80;
			_input.lineType = TMP_InputField.LineType.SingleLine;
			_input.onSubmit.AddListener((UnityAction<string>)Submit);
			_inputRow.gameObject.SetActive(false);

			var foot = LoadoutWindow.NewRect("Foot", _body);
			foot.anchorMin = new Vector2(0, 0); foot.anchorMax = new Vector2(1, 0); foot.pivot = new Vector2(0.5f, 0);
			foot.sizeDelta = new Vector2(0, FootHeight);
			_foot = CraftCalculatorPopup.Text("Text", foot, "", 14, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_foot.rectTransform, 12, 0, 112, 0);
			_foot.richText = true;
			_foot.enableWordWrapping = false;
			_foot.overflowMode = TextOverflowModes.Ellipsis;
			_foot.color = new Color(0.63f, 0.66f, 0.72f, 1f);
			var clear = Small("Clear", foot, "Clear done", ClearDone, 14);
			clear.anchorMin = clear.anchorMax = clear.pivot = new Vector2(1, 0.5f);
			clear.anchoredPosition = new Vector2(-8, 0);
			clear.sizeDelta = new Vector2(96, 24);
		}
	}
}
