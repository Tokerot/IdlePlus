using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Wiki {

	/// <summary>
	/// Shows a page of the Idle Clans wiki inside the game, as plain text with
	/// its tables and links. The page is fetched from the wiki's own public
	/// interface; only the page's name is sent.
	/// </summary>
	public static class WikiWindow {

		private const string Site = "https://idleclans.wiki/w/";
		private const string Api = Site + "api.php";
		private const float PanelWidth = 1240f, PanelHeight = 900f;
		private const int MostText = 42000;
		private const string LinkColour = "#6FB3FF", HeadColour = "#F0B44C", Dim = "#9AA3B2";

		private static readonly HttpClient Http = CreateClient();
		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-mod");
			return client;
		}

		private static GameObject _root;
		private static TextMeshProUGUI _title, _body, _note;
		private static ScrollRect _scroll;
		private static RectTransform _content;
		private static GameObject _back;
		private static readonly List<string> History = new List<string>();
		private static string _showing;

		// Set by the fetch, read on the game's own thread.
		private static readonly object Lock = new object();
		private static string _arrivedFor, _arrivedTitle, _arrivedText, _arrivedError;
		private static int _request;

		public static bool IsOpen => _root != null && _root.activeSelf;

		/// <summary>Where a page lives on the wiki, for the web browser.</summary>
		public static string Address(string page) => Site + Uri.EscapeDataString((page ?? "Main Page").Trim().Replace(' ', '_'));

		/// <summary>Opens the wiki at a page, in the way chosen in the settings.</summary>
		public static void Open(string page) {
			try {
				if (string.IsNullOrWhiteSpace(page)) page = "Main Page";
				page = page.Trim();
				if (_root == null) Build();
				_root.SetActive(true);
				History.Clear();
				_why = null;
				Show(page, ModSettings.Features.WikiMode.Value == 1);
			} catch (Exception e) { IdleLog.Error("Wiki: could not open.", e); }
		}

		public static void Hide() {
			if (_root != null) _root.SetActive(false);
			WikiBrowser.Hide();
		}

		// Whether the real page is showing, and why not when it was wanted.
		private static bool _full;
		private static string _why;
		private static TextMeshProUGUI _switch;
		private static RectTransform _view;
		private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> _corners;

		private static void Show(string page, bool full) {
			_full = full && WikiBrowser.Usable;
			if (full && !_full) _why = "The full page can't be shown here (" + (WikiBrowser.Failure ?? "unknown reason") + "). ";
			_content.gameObject.SetActive(!_full);
			_switch.text = _full ? "Simple text" : "Full page";
			if (!_full) { WikiBrowser.Hide(); Load(page); return; }
			_request++;
			_showing = page;
			_title.text = page;
			_back.SetActive(true);
			_note.text = "The wiki's own page. Links that leave the wiki open in your web browser.";
			WikiBrowser.Show(Address(page));
		}

		private static void Switch() {
			var full = !_full;
			ModSettings.Features.WikiMode.Set(full ? 1 : 0);
			ModSettings.Save();
			_why = null;
			History.Clear();
			Show(_showing ?? "Main Page", full);
		}

		// Keeps the real page over the window's page area, and follows where the player goes.
		private static void Full() {
			if (_corners == null) _corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
			_view.GetWorldCorners(_corners);
			Vector3 low = _corners[0], high = _corners[2];
			WikiBrowser.Tick(Mathf.RoundToInt(low.x), Mathf.RoundToInt(Screen.height - high.y), Mathf.RoundToInt(high.x - low.x), Mathf.RoundToInt(high.y - low.y));
			if (WikiBrowser.Failure != null) { Show(_showing, true); return; }
			var url = WikiBrowser.Url;
			if (url != null && url.StartsWith(Site) && url.IndexOf('?') < 0) {
				var page = url.Substring(Site.Length);
				var hash = page.IndexOf('#');
				if (hash >= 0) page = page.Substring(0, hash);
				try { page = Uri.UnescapeDataString(page); } catch { /* as it is */ }
				if (page.Length > 0 && !page.Contains(".php")) _showing = page.Replace('_', ' ');
			}
			var title = WikiBrowser.Title;
			if (!string.IsNullOrEmpty(title)) _title.text = title;
		}

		public static void AddOpenButton(Transform parent) {
			var button = LoadoutWindow.MakeButton("IdlePlusWikiButton", parent, "Wiki...", () => Open("Main Page"));
			button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
			button.anchoredPosition = new Vector2(716, -18);
			button.sizeDelta = new Vector2(120, 42);
		}

		private static void Load(string page) {
			_showing = page;
			_title.text = page;
			_body.text = $"<color={Dim}>Fetching the page...</color>";
			_note.text = "";
			_back.SetActive(History.Count > 0);
			if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
			var request = ++_request;
			var url = Api + "?action=parse&format=json&redirects=1&disabletoc=1&disableeditsection=1&disablelimitreport=1&prop=text%7Cdisplaytitle&page=" +
			          Uri.EscapeDataString(page.Replace(' ', '_'));
			Task.Run(async () => {
				string title = page, text = null, error = null;
				try {
					var json = await Http.GetStringAsync(url).ConfigureAwait(false);
					var html = JsonString(json, "\"*\":");
					if (html == null) {
						// No such page: look for the nearest name.
						var found = await Http.GetStringAsync(Api + "?action=opensearch&format=json&limit=1&search=" + Uri.EscapeDataString(page)).ConfigureAwait(false);
						var start = found.IndexOf(",[\"", StringComparison.Ordinal);
						var near = start >= 0 ? JsonString(found.Substring(start + 1), "[") : null;
						if (string.IsNullOrEmpty(near) || string.Equals(near, page, StringComparison.OrdinalIgnoreCase)) error = "The wiki has no page called \"" + page + "\".";
						else {
							json = await Http.GetStringAsync(Api + "?action=parse&format=json&redirects=1&disabletoc=1&disableeditsection=1&disablelimitreport=1&prop=text%7Cdisplaytitle&page=" +
							                                 Uri.EscapeDataString(near.Replace(' ', '_'))).ConfigureAwait(false);
							html = JsonString(json, "\"*\":");
							if (html == null) error = "The wiki has no page called \"" + page + "\".";
						}
					}
					if (html != null) {
						title = JsonString(json, "\"title\":") ?? page;
						text = WikiText.FromHtml(html, MostText, out var cut);
						if (cut) text += $"\n\n<color={Dim}>The page is longer than this window shows. Use \"Open in browser\" for the rest.</color>";
					}
				} catch (Exception e) {
					error = "The wiki could not be reached: " + e.Message;
				}
				lock (Lock) {
					if (request != _request) return;
					_arrivedFor = page; _arrivedTitle = title; _arrivedText = text; _arrivedError = error;
				}
			});
		}

		#region Middle click

		/// <summary>Takes the middle mouse button away from the game, which treats it as a left click.</summary>
		public static void Apply(HarmonyLib.Harmony harmony) {
			try {
				var target = HarmonyLib.AccessTools.Method(typeof(UnityEngine.EventSystems.StandaloneInputModule), "ProcessMousePress");
				if (target == null) { IdleLog.Warn("Wiki: the game's click handling has changed; a middle click will also click."); return; }
				harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(WikiWindow), nameof(MiddlePress))));
			} catch (Exception e) { IdleLog.Error("Wiki: couldn't take over the middle click; it will also click.", e); }
		}

		public static bool MiddlePress(UnityEngine.EventSystems.PointerInputModule.MouseButtonEventData __0) {
			try {
				if ((ModSettings.Features.WikiMode.Value == 2 && !ModSettings.Features.PriceChart.Value) || __0 == null) return true;
				var data = __0.buttonData;
				return data == null || data.button != UnityEngine.EventSystems.PointerEventData.InputButton.Middle;
			} catch { return true; }
		}

		// The wiki page for whatever the pointer is on, or null.
		private static string UnderPointer() {
			var system = UnityEngine.EventSystems.EventSystem.current;
			if (system == null) return null;
			var data = new UnityEngine.EventSystems.PointerEventData(null) { position = Input.mousePosition };
			var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
			system.RaycastAll(data, hits);
			var looked = 0;
			foreach (var hit in hits) {
				var on = hit.gameObject;
				if (on == null) continue;
				if (_root != null && on.transform.IsChildOf(_root.transform)) return null;
				var page = PageOf(on);
				if (page != null) { IdleLog.Info($"Wiki: middle click on '{on.name}' gives '{page}'."); return page; }
				if (++looked >= 4) break;
			}
			var hovered = global::IdlePlus.Patches.Inventory.ItemInsight.Hovered();
			if (hovered != null) IdleLog.Info($"Wiki: middle click, nothing known under the pointer; the item tooltip shows '{ItemPage(hovered)}'.");
			return hovered != null ? ItemPage(hovered) : null;
		}

		private static string ItemPage(Databases.Item item) => item == null ? null : global::IdlePlus.Webhooks.BossDrops.ItemName(item.ItemId);
		private static string TaskPage(Tasks.JobTask task) => task == null || string.IsNullOrEmpty(task.Name) ? null : global::IdlePlus.Webhooks.BossDrops.Spaced(task.Name);

		// The item the pointer is on, for the to-do list.
		private static Databases.Item ItemUnderPointer() {
			var system = UnityEngine.EventSystems.EventSystem.current;
			if (system == null) return null;
			var data = new UnityEngine.EventSystems.PointerEventData(null) { position = Input.mousePosition };
			var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
			system.RaycastAll(data, hits);
			var looked = 0;
			foreach (var hit in hits) {
				var on = hit.gameObject;
				if (on == null) continue;
				var item = ItemOn(on);
				if (item != null) return item;
				if (++looked >= 4) break;
			}
			return global::IdlePlus.Patches.Inventory.ItemInsight.Hovered();
		}

		private static Databases.Item ItemOn(GameObject on) {
			var slot = on.GetComponentInParent<Player.Inventory.InventoryItem>();
			if (slot != null && slot.Item != null) return slot.Item;
			var hover = on.GetComponentInParent<Tasks.ItemHoverAccessor>();
			if (hover != null && hover._item != null) return hover._item;
			var loot = on.GetComponentInParent<global::Combat.LootInfoItem>();
			if (loot != null && loot.Item != null) return loot.Item;
			var cell = on.GetComponentInParent<global::Combat.TowerLootCell>();
			if (cell != null && cell._item != null) return cell._item;
			var worn = on.GetComponentInParent<Equipment.RemotePlayerEquipmentSlot>();
			if (worn != null && worn.Item != null) return worn.Item;
			var card = on.GetComponentInParent<Tasks.UITask>();
			if (card != null && card.Task != null && card.TryCast<Tasks.UITaskCombat>() == null && card.Task.ItemReward > 0 &&
			    Databases.ItemDatabase.ItemList.TryGetValue(card.Task.ItemReward, out var made)) return made;
			return null;
		}

		private static string PageOf(GameObject on) {
			var slot = on.GetComponentInParent<Player.Inventory.InventoryItem>();
			if (slot != null && slot.Item != null) return ItemPage(slot.Item);
			var hover = on.GetComponentInParent<Tasks.ItemHoverAccessor>();
			if (hover != null && hover._item != null) return ItemPage(hover._item);
			var loot = on.GetComponentInParent<global::Combat.LootInfoItem>();
			if (loot != null && loot.Item != null) return ItemPage(loot.Item);
			var cell = on.GetComponentInParent<global::Combat.TowerLootCell>();
			if (cell != null && cell._item != null) return ItemPage(cell._item);
			var worn = on.GetComponentInParent<Equipment.RemotePlayerEquipmentSlot>();
			if (worn != null && worn.Item != null) return ItemPage(worn.Item);

			var enemy = on.GetComponentInParent<global::Combat.CombatEnemyPanelEntry>();
			if (enemy != null && enemy.Task != null) return TaskPage(enemy.Task);
			var raid = on.GetComponentInParent<Raids.RaidEnemyEntry>();
			if (raid != null && raid.Task != null) return TaskPage(raid.Task);
			var tower = on.GetComponentInParent<global::Combat.TowerEnemyIcon>();
			if (tower != null && !string.IsNullOrEmpty(tower._name)) return tower._name;

			var card = on.GetComponentInParent<Tasks.UITask>();
			if (card != null && card.Task != null) {
				// An enemy's card names the enemy; any other card names what the task makes.
				var task = card.Task;
				var fight = card.TryCast<Tasks.UITaskCombat>() != null || task.IsBoss || task.IsClanBoss ||
				            task.TaskCategory == IdleMMOServer.Scripts.Shared.Tasks.TaskType.Combat;
				if (!fight && task.ItemReward > 0 && Databases.ItemDatabase.ItemList.TryGetValue(task.ItemReward, out var made) && made != null) return ItemPage(made);
				return TaskPage(task);
			}

			var entry = on.GetComponentInParent<WikiTools.WikiLookupEntry>();
			if (entry != null && !string.IsNullOrEmpty(entry._wikiTarget)) {
				var target = entry._wikiTarget.TrimEnd('/');
				var slash = target.LastIndexOf('/');
				if (slash >= 0) target = target.Substring(slash + 1);
				if (target.Length > 0) return target.Replace('_', ' ');
			}
			var tab = on.GetComponentInParent<Navigation.NavigationTab>();
			if (tab != null) return global::IdlePlus.Webhooks.BossDrops.Spaced(tab.TaskType.ToString());
			return null;
		}

		#endregion

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				// A middle click opens a small menu of what the mod can do with the thing under the pointer.
				ClickMenu.Tick();
				if (Input.GetMouseButtonDown(2)) {
					ClickMenu.Hide();
					var wanted = ModSettings.Features.WikiMode.Value != 2 ? UnderPointer() : null;
					var thing = ItemUnderPointer();
					var entries = new List<KeyValuePair<string, Action>>();
					if (wanted != null) entries.Add(new KeyValuePair<string, Action>("Wiki page", () => Open(wanted)));
					if (thing != null && ModSettings.Features.PriceChart.Value && !thing.CanNotBeTraded)
						entries.Add(new KeyValuePair<string, Action>("Price history and alerts", () => global::IdlePlus.Market.PriceChart.Show(thing)));
					if (thing != null && global::IdlePlus.Todo.TodoList.Enabled)
						entries.Add(new KeyValuePair<string, Action>("Add to to-do list", () => global::IdlePlus.Todo.TodoList.AddMore(thing, 1)));
					if (entries.Count > 0) {
						ClickMenu.Show(thing != null ? global::IdlePlus.Webhooks.BossDrops.ItemName(thing.ItemId) : wanted, entries);
						return;
					}
				}
				if (Input.GetKeyDown(KeyCode.F1) && ModSettings.Features.WikiMode.Value != 2 && !Typing()) {
					var item = global::IdlePlus.Patches.Inventory.ItemInsight.Hovered();
					if (item != null) Open(global::IdlePlus.Webhooks.BossDrops.ItemName(item.ItemId));
					else if (!IsOpen) Open("Main Page");
				}
				if (!IsOpen) { WikiBrowser.Hide(); return; }
				if (Input.GetKeyDown(KeyCode.Escape)) { Hide(); return; }
				if (_full) { Full(); return; }

				string page = null, title = null, text = null, error = null;
				lock (Lock) {
					if (_arrivedFor != null) { page = _arrivedFor; title = _arrivedTitle; text = _arrivedText; error = _arrivedError; _arrivedFor = null; }
				}
				if (page != null && page == _showing) {
					_title.text = title ?? page;
					_body.text = error != null ? $"<color={HeadColour}>{error}</color>" : text;
					_note.text = (_why ?? "") + "Text only: pictures and the wiki's calculators are not shown here. Click a blue name to follow it.";
					if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
				}

				if (Input.GetMouseButtonUp(0) && _body != null) {
					var index = TMP_TextUtilities.FindIntersectingLink(_body, Input.mousePosition, null);
					if (index >= 0 && index < _body.textInfo.linkCount) {
						var target = _body.textInfo.linkInfo[index].GetLinkID();
						if (!string.IsNullOrEmpty(target)) { History.Add(_showing); Load(target); }
					}
				}
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Wiki: the window failed.", e);
			}
		}

		private static bool _told;

		private static bool Typing() {
			var system = UnityEngine.EventSystems.EventSystem.current;
			var selected = system != null ? system.currentSelectedGameObject : null;
			return selected != null && selected.GetComponent<TMP_InputField>() != null;
		}

		private static void Back() {
			if (_full) { WikiBrowser.Back(); return; }
			if (History.Count == 0) return;
			var page = History[History.Count - 1];
			History.RemoveAt(History.Count - 1);
			Load(page);
		}

		// The value of a JSON string that follows a key, with its escapes undone.
		private static string JsonString(string json, string key) {
			var at = json.IndexOf(key, StringComparison.Ordinal);
			if (at < 0) return null;
			at = json.IndexOf('"', at + key.Length);
			if (at < 0) return null;
			var text = new StringBuilder();
			for (var i = at + 1; i < json.Length; i++) {
				var c = json[i];
				if (c == '"') return text.ToString();
				if (c != '\\' || i + 1 >= json.Length) { text.Append(c); continue; }
				var next = json[++i];
				if (next == 'n') text.Append('\n');
				else if (next == 't') text.Append('\t');
				else if (next == 'r') { }
				else if (next == 'u' && i + 4 < json.Length &&
				         int.TryParse(json.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out var code)) { text.Append((char)code); i += 4; }
				else text.Append(next);
			}
			return null;
		}

		private static void Build() {
			_root = new GameObject("IdlePlusWiki");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30020;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = LoadoutWindow.NewRect("Dim", _root.transform);
			LoadoutWindow.Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);

			var back = LoadoutWindow.MakeButton("Back", header, "<", Back);
			back.anchorMin = back.anchorMax = back.pivot = new Vector2(0, 0.5f);
			back.anchoredPosition = new Vector2(10, 0);
			back.sizeDelta = new Vector2(44, 40);
			_back = back.gameObject;

			_title = CraftCalculatorPopup.Text("Title", header, "Wiki", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_title.rectTransform, 66, 0, 500, 0);
			_title.fontStyle = FontStyles.Bold;
			_title.overflowMode = TextOverflowModes.Ellipsis;
			_title.enableWordWrapping = false;

			var browser = LoadoutWindow.MakeButton("Browser", header, "Open in browser", () => Application.OpenURL(_full && !string.IsNullOrEmpty(WikiBrowser.Url) ? WikiBrowser.Url : Address(_showing)));
			var change = LoadoutWindow.MakeButton("Switch", header, "Full page", Switch);
			change.anchorMin = change.anchorMax = change.pivot = new Vector2(1, 0.5f);
			change.anchoredPosition = new Vector2(-270, 0);
			change.sizeDelta = new Vector2(160, 40);
			_switch = change.GetComponentInChildren<TextMeshProUGUI>(true);
			browser.anchorMin = browser.anchorMax = browser.pivot = new Vector2(1, 0.5f);
			browser.anchoredPosition = new Vector2(-60, 0);
			browser.sizeDelta = new Vector2(200, 40);
			var close = LoadoutWindow.MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			// The page, in a view that scrolls.
			var view = LoadoutWindow.NewRect("View", panel);
			LoadoutWindow.TopLeft(view, 24, -70, PanelWidth - 48, PanelHeight - 70 - 50);
			view.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.08f, 0.10f, 0.6f);
			view.gameObject.AddComponent<RectMask2D>();
			_scroll = view.gameObject.AddComponent<ScrollRect>();
			_view = view;

			_content = LoadoutWindow.NewRect("Content", view);
			_content.anchorMin = new Vector2(0, 1); _content.anchorMax = new Vector2(1, 1); _content.pivot = new Vector2(0.5f, 1);
			_content.anchoredPosition = Vector2.zero;
			_content.sizeDelta = new Vector2(0, 100);
			var fitter = _content.gameObject.AddComponent<ContentSizeFitter>();
			fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
			var layout = _content.gameObject.AddComponent<VerticalLayoutGroup>();
			layout.childControlHeight = true; layout.childControlWidth = true;
			layout.childForceExpandHeight = false; layout.childForceExpandWidth = true;
			layout.padding = new RectOffset { left = 18, right = 18, top = 12, bottom = 18 };

			_body = CraftCalculatorPopup.Text("Body", _content, "", 18, TextAlignmentOptions.TopLeft);
			_body.richText = true;
			_body.enableWordWrapping = true;
			_body.overflowMode = TextOverflowModes.Overflow;
			_body.raycastTarget = true;

			_scroll.content = _content;
			_scroll.viewport = view;
			_scroll.horizontal = false;
			_scroll.vertical = true;
			_scroll.movementType = ScrollRect.MovementType.Clamped;
			_scroll.scrollSensitivity = 60f;

			_note = CraftCalculatorPopup.Text("Note", panel, "", 14, TextAlignmentOptions.Left);
			_note.rectTransform.anchorMin = new Vector2(0, 0); _note.rectTransform.anchorMax = new Vector2(1, 0);
			_note.rectTransform.pivot = new Vector2(0.5f, 0);
			_note.rectTransform.anchoredPosition = new Vector2(0, 10);
			_note.rectTransform.sizeDelta = new Vector2(-48, 30);
			_note.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}
	}

	/// <summary>Turns a wiki page's HTML into the game's own marked-up text.</summary>
	public static class WikiText {

		private class Cell { public StringBuilder Text = new StringBuilder(); public int Span = 1, Shown; public bool Head; }
		private class Table { public List<List<Cell>> Rows = new List<List<Cell>>(); public List<Cell> Row; public Cell Cell; }

		public static string FromHtml(string html, int most, out bool cut) {
			cut = false;
			var result = new StringBuilder();
			var tables = new List<Table>();
			var link = false;
			var skip = 0;
			var i = 0;

			StringBuilder Out() => tables.Count > 0 && tables[tables.Count - 1].Cell != null ? tables[tables.Count - 1].Cell.Text : result;
			void Shown(int count) { if (tables.Count > 0 && tables[tables.Count - 1].Cell != null) tables[tables.Count - 1].Cell.Shown += count; }
			void Line() {
				if (tables.Count > 0) { var cell = tables[tables.Count - 1].Cell; if (cell != null && cell.Text.Length > 0 && cell.Text[cell.Text.Length - 1] != ' ') cell.Text.Append(' '); return; }
				if (result.Length > 0 && result[result.Length - 1] != '\n') result.Append('\n');
			}
			void Gap() {
				if (tables.Count > 0) { Line(); return; }
				Line();
				if (result.Length > 1 && result[result.Length - 2] != '\n') result.Append('\n');
			}

			while (i < html.Length) {
				if (result.Length > most && tables.Count == 0) { cut = true; break; }
				var c = html[i];
				if (c != '<') {
					var end = html.IndexOf('<', i);
					if (end < 0) end = html.Length;
					if (skip == 0) {
						var text = Decode(html.Substring(i, end - i));
						var target = Out();
						if (text.Trim().Length == 0) { if (target.Length > 0 && !char.IsWhiteSpace(target[target.Length - 1]) && text.Length > 0) target.Append(' '); }
						else { target.Append(text.Replace('\n', ' ')); Shown(text.Length); }
					}
					i = end;
					continue;
				}
				var close = html.IndexOf('>', i);
				if (close < 0) break;
				var tag = html.Substring(i + 1, close - i - 1);
				i = close + 1;
				if (tag.StartsWith("!--")) { var done = html.IndexOf("-->", i - 1, StringComparison.Ordinal); if (done >= 0) i = done + 3; continue; }
				var closing = tag.StartsWith("/");
				var space = tag.IndexOfAny(new[] { ' ', '\n', '\t', '/' }, closing ? 1 : 0);
				var name = (space < 0 ? tag.Substring(closing ? 1 : 0) : tag.Substring(closing ? 1 : 0, space - (closing ? 1 : 0))).ToLowerInvariant();

				if (name == "style" || name == "script") { skip += closing ? -1 : 1; if (skip < 0) skip = 0; continue; }
				if (skip > 0) continue;
				var current = tables.Count > 0 ? tables[tables.Count - 1] : null;

				switch (name) {
					case "h1": case "h2":
						if (!closing) { Gap(); Out().Append("<size=135%><b><color=#F0B44C>"); } else { Out().Append("</color></b></size>"); Line(); }
						break;
					case "h3": case "h4": case "h5":
						if (!closing) { Gap(); Out().Append("<size=115%><b>"); } else { Out().Append("</b></size>"); Line(); }
						break;
					case "p":
						if (closing) Gap(); else Line();
						break;
					case "br": Line(); break;
					case "hr": Line(); break;
					case "div":
						if (!closing && tag.Contains("infobox-header")) { Line(); Out().Append("<b>"); _open.Push("</b>"); }
						else if (!closing) { Line(); _open.Push(""); }
						else { if (_open.Count > 0) Out().Append(_open.Pop()); Line(); }
						break;
					case "ul": case "ol": case "dl": Line(); break;
					case "li": case "dd": case "dt":
						if (!closing) { Line(); Out().Append(tables.Count > 0 ? "- " : "   • "); } else Line();
						break;
					case "b": case "strong": Out().Append(closing ? "</b>" : "<b>"); break;
					case "i": case "em": Out().Append(closing ? "</i>" : "<i>"); break;
					case "sup": Out().Append(closing ? "</sup>" : "<sup>"); break;
					case "sub": Out().Append(closing ? "</sub>" : "<sub>"); break;
					case "a":
						if (!closing) {
							var page = Page(Attribute(tag, "href"));
							if (page != null) { Out().Append("<link=\"").Append(page).Append("\"><color=#6FB3FF>"); link = true; }
						} else if (link) { Out().Append("</color></link>"); link = false; }
						break;
					case "table":
						if (!closing) { Line(); tables.Add(new Table()); }
						else if (current != null) {
							tables.RemoveAt(tables.Count - 1);
							var drawn = Draw(current, tables.Count > 0);
							if (tables.Count > 0 && tables[tables.Count - 1].Cell != null) tables[tables.Count - 1].Cell.Text.Append(drawn);
							else { Line(); result.Append(drawn); Gap(); }
						}
						break;
					case "tr":
						if (current == null) break;
						if (!closing) { current.Row = new List<Cell>(); current.Rows.Add(current.Row); current.Cell = null; }
						else { current.Row = null; current.Cell = null; }
						break;
					case "td": case "th":
						if (current == null) break;
						if (!closing) {
							if (current.Row == null) { current.Row = new List<Cell>(); current.Rows.Add(current.Row); }
							current.Cell = new Cell { Head = name == "th" };
							if (int.TryParse(Attribute(tag, "colspan"), out var span) && span > 1) current.Cell.Span = Math.Min(span, 12);
							current.Row.Add(current.Cell);
						} else current.Cell = null;
						break;
				}
			}
			_open.Clear();
			return result.ToString().Trim('\n', ' ');
		}

		private static readonly Stack<string> _open = new Stack<string>();

		private static string Draw(Table table, bool nested) {
			var text = new StringBuilder();
			if (nested) {
				foreach (var row in table.Rows) foreach (var cell in row) { var part = cell.Text.ToString().Trim(); if (part.Length > 0) text.Append(part).Append("  "); }
				return text.ToString();
			}
			var columns = 1;
			foreach (var row in table.Rows) { var count = 0; foreach (var cell in row) count += cell.Span; if (count > columns) columns = count; }
			columns = Math.Min(columns, 12);
			foreach (var row in table.Rows) {
				if (row.Count == 0) continue;
				var at = 0;
				var any = false;
				var line = new StringBuilder();
				for (var index = 0; index < row.Count; index++) {
					var cell = row[index];
					var part = cell.Text.ToString().Trim();
					// The last cell of a row takes what is left of the line.
					var span = index == row.Count - 1 ? Math.Max(cell.Span, columns - at) : cell.Span;
					var room = Math.Max(6, 112 * span / columns - 2);
					if (cell.Shown > room) { part = Plain(part); if (part.Length > room) part = part.Substring(0, room - 1) + "…"; }
					if (part.Length > 0) any = true;
					if (at > 0) line.Append("<pos=").Append((100f * at / columns).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append("%>");
					line.Append(cell.Head ? "<b>" + part + "</b>" : part);
					at += cell.Span;
					if (at >= columns) break;
				}
				if (any) text.Append(line).Append('\n');
			}
			return text.ToString();
		}

		private static string Plain(string marked) {
			var text = new StringBuilder();
			var inside = false;
			foreach (var c in marked) {
				if (c == '<') inside = true;
				else if (c == '>') inside = false;
				else if (!inside) text.Append(c);
			}
			return text.ToString();
		}

		private static string Attribute(string tag, string name) {
			var at = tag.IndexOf(name + "=\"", StringComparison.OrdinalIgnoreCase);
			if (at < 0) return null;
			at += name.Length + 2;
			var end = tag.IndexOf('"', at);
			return end < 0 ? null : tag.Substring(at, end - at);
		}

		// The wiki page a link leads to, or null for anything else (files, other sites, edit links).
		private static string Page(string href) {
			if (string.IsNullOrEmpty(href) || !href.StartsWith("/w/") || href.Contains("?") || href.Contains("index.php")) return null;
			var page = href.Substring(3);
			var hash = page.IndexOf('#');
			if (hash >= 0) page = page.Substring(0, hash);
			if (page.Length == 0 || page.Contains(":")) return null;
			try { page = Uri.UnescapeDataString(page); } catch { /* as it is */ }
			return page.Replace('_', ' ').Replace("\"", "");
		}

		private static string Decode(string text) {
			if (text.IndexOf('&') >= 0) {
				text = text.Replace("&nbsp;", " ").Replace("&#160;", " ").Replace("&lt;", "‹").Replace("&gt;", "›")
					.Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&#039;", "'").Replace("&amp;", "&");
				var at = text.IndexOf("&#", StringComparison.Ordinal);
				while (at >= 0) {
					var end = text.IndexOf(';', at);
					if (end < 0 || end - at > 8) break;
					var number = text.Substring(at + 2, end - at - 2);
					var ok = number.StartsWith("x") ? int.TryParse(number.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out var code) : int.TryParse(number, out code);
					text = text.Substring(0, at) + (ok && code > 31 && code < 65536 ? ((char)code).ToString() : "") + text.Substring(end + 1);
					at = text.IndexOf("&#", at, StringComparison.Ordinal);
				}
			}
			return text.Replace('<', '‹');
		}
	}
}
