using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ButtonAnimations;
using IdlePlus.API.Utility.Game;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Navigation;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BirdWatching {

	/// <summary>
	/// The "Bird Watching" entry in the sidebar's skill list and the page it
	/// opens. Both are copies of the game's own tab and skill header, so they
	/// look the part, but the game doesn't know about them: opening the page
	/// only covers whatever page is open, and any real tab puts that back.
	/// </summary>
	public static class BirdWatchingPage {

		private const string TabName = "IdlePlusBirdWatchingTab";
		private const string CompactTabName = "IdlePlusBirdWatchingTab_Compact";
		private const string PageName = "IdlePlusBirdWatchingPage";
		private const string Title = "Bird Watching";

		private static float _nextLook, _nextRefresh;
		private static bool _loggedError, _failed;

		// The two sidebar entries (full and icons only).
		private static GameObject _tab, _compactTab;
		private static Color _defaultColor = new Color(1, 1, 1, 0), _selectedColor = new Color(1, 1, 1, 0.12f);
		private static bool _haveColors;

		// The page.
		private static GameObject _page;
		private static TextMeshProUGUI _levelText, _experienceText, _bodyText;
		private static Image _progressFill;
		private static RectTransform _progressRect;
		private static bool _shown;
		private static int _shownContent;
		private static IntPtr _shownActivePage;
		private static readonly List<Canvas> Covered = new List<Canvas>();

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (_failed) return;
			try {
				if (_shown) WatchForLeaving();
				if (_shown) BirdScene.Tick();

				if (Time.unscaledTime >= _nextLook) {
					_nextLook = Time.unscaledTime + 0.5f;
					var nav = NavigationManager.Instance;
					if (nav == null) { Forget(); return; }
					if (!ModSettings.Features.BirdWatching.Value) { Remove(); return; }
					EnsureTabs(nav);
				}

				if (_shown && Time.unscaledTime >= _nextRefresh) {
					_nextRefresh = Time.unscaledTime + 0.25f;
					Refresh();
				}
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				_failed = true;
				IdleLog.Error("Bird watching page failed.", e);
				try { Hide(); } catch { /* nothing more to do */ }
			}
		}

		// The scene was unloaded: everything we made is gone with it.
		private static void Forget() {
			_tab = _compactTab = _page = null;
			BirdScene.Forget();
			_shown = false;
			Covered.Clear();
		}

		private static void Remove() {
			if (_shown) Hide();
			if (_tab != null) Object.Destroy(_tab);
			if (_compactTab != null) Object.Destroy(_compactTab);
			if (_page != null) Object.Destroy(_page);
			_tab = _compactTab = _page = null;
		}

		#region The sidebar entries

		private static void EnsureTabs(NavigationManager nav) {
			if (_tab == null)
				_tab = CloneTab(nav.transform.Find("TaskSection/RegularScrollView/Viewport/Content"), "FishingTab", TabName);
			if (_compactTab == null)
				_compactTab = CloneTab(nav.transform.Find("TaskSection/CompactScrollView/Viewport/Content"), "FishingTab_Compact", CompactTabName);
		}

		private static GameObject CloneTab(Transform content, string templateName, string name) {
			if (content == null) return null;
			var existing = content.Find(name);
			if (existing != null) return existing.gameObject;
			var template = content.Find(templateName);
			if (template == null) return null;

			// What a tab looks like when it is, and isn't, the open one.
			if (!_haveColors) {
				var look = template.GetComponent<NavigatonButtonAnimation>();
				if (look != null) {
					_defaultColor = look._defaultColor;
					_selectedColor = look._selectedColor;
					_haveColors = true;
				}
			}

			var clone = Object.Instantiate(template.gameObject, content);
			clone.name = name;
			clone.transform.SetAsLastSibling();

			// Everything that ties the copy to the game's fishing tab goes, before it can run.
			Strip<NavigatonButtonAnimation>(clone);
			Strip<NavigationTab>(clone);
			Strip<NavigatonButtonAnimation>(clone);
			Strip<WikiTools.WikiLookupEntry>(clone);
			Strip<FTUE.TutorialHighlightableObject>(clone);
			foreach (var localization in clone.GetComponentsInChildren<global::LocalizationText>(true))
				Object.DestroyImmediate(localization);

			var icon = clone.transform.Find("ScalingObjects/Icon");
			if (icon != null) {
				var image = icon.GetComponent<Image>();
				if (image != null) { image.sprite = BirdIcon.Sprite; image.preserveAspect = true; }
			}
			var label = clone.transform.Find("ScalingObjects/Name");
			if (label != null) {
				var text = label.GetComponent<TextMeshProUGUI>();
				if (text != null) text.text = Title;
			}
			var premium = clone.transform.Find("PremiumPanel");
			if (premium != null) premium.gameObject.SetActive(false);

			var background = clone.GetComponent<Image>();
			if (background != null) background.color = _defaultColor;

			var button = clone.GetComponent<Button>();
			if (button != null) {
				button.onClick = new Button.ButtonClickedEvent();
				button.onClick.AddListener((UnityAction)(() => {
					try { Show(); }
					catch (Exception e) { IdleLog.Error("Couldn't open the bird watching page.", e); }
				}));
			}
			return clone;
		}

		private static void Strip<T>(GameObject obj) where T : Component {
			try {
				var component = obj.GetComponent<T>();
				if (component != null) Object.DestroyImmediate(component);
			} catch { /* another component still needs it; tried again after that one is gone */ }
		}

		private static void MarkTabs(bool selected) {
			foreach (var tab in new[] { _tab, _compactTab }) {
				if (tab == null) continue;
				var image = tab.GetComponent<Image>();
				if (image != null) image.color = selected ? _selectedColor : _defaultColor;
			}
		}

		#endregion

		#region Showing and hiding

		/// <summary>Opens the page, over whatever page is open.</summary>
		public static void Show() {
			var nav = NavigationManager.Instance;
			if (nav == null || _shown) return;
			if (_page == null) Build(nav);
			if (_page == null) return;

			// Stop drawing the page that is open. It stays open as far as the game is concerned.
			Covered.Clear();
			var pages = nav._pageCanvas;
			for (var i = 0; i < pages.childCount; i++) {
				var child = pages.GetChild(i);
				if (child.gameObject == _page || !child.gameObject.activeSelf) continue;
				var canvas = child.GetComponent<Canvas>();
				if (canvas == null || !canvas.enabled) continue;
				canvas.enabled = false;
				Covered.Add(canvas);
			}

			_shownContent = (int)nav.ActiveContent;
			var active = nav.ActivePage;
			_shownActivePage = active != null ? active.Pointer : IntPtr.Zero;
			_page.transform.SetAsLastSibling();
			_page.SetActive(true);
			_shown = true;
			_nextRefresh = 0;

			// The game's own tab no longer looks like the open one, ours does.
			try { var tab = nav.ActiveTab; if (tab != null && tab._buttonAnimations != null) tab._buttonAnimations.Deselect(); }
			catch { /* only a highlight */ }
			MarkTabs(true);
		}

		private static void Hide() {
			_shown = false;
			foreach (var canvas in Covered)
				if (canvas != null) canvas.enabled = true;
			Covered.Clear();
			if (_page != null) _page.SetActive(false);
			BirdScene.Clear();
			MarkTabs(false);
			try {
				var nav = NavigationManager.Instance;
				var tab = nav != null ? nav.ActiveTab : null;
				if (tab != null && tab._buttonAnimations != null) tab._buttonAnimations.Select();
			} catch { /* only a highlight */ }
		}

		// Any real navigation closes our page: the game changed page by itself (a shortcut,
		// a button somewhere), or the player clicked another entry in the sidebar.
		private static void WatchForLeaving() {
			var nav = NavigationManager.Instance;
			if (nav == null || _page == null) { Forget(); return; }

			var active = nav.ActivePage;
			var pointer = active != null ? active.Pointer : IntPtr.Zero;
			if ((int)nav.ActiveContent != _shownContent || pointer != _shownActivePage) { Hide(); return; }

			if (!Input.GetMouseButtonUp(0)) return;
			var mouse = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
			var camera = CameraFor(nav.transform);
			var sidebar = nav.GetComponent<RectTransform>();
			if (sidebar == null || !RectTransformUtility.RectangleContainsScreenPoint(sidebar, mouse, camera)) return;
			foreach (var tab in new[] { _tab, _compactTab }) {
				if (tab == null || !tab.activeInHierarchy) continue;
				if (RectTransformUtility.RectangleContainsScreenPoint(tab.GetComponent<RectTransform>(), mouse, camera)) return;
			}
			Hide();
		}

		private static Camera CameraFor(Transform transform) {
			var canvas = transform.GetComponentInParent<Canvas>();
			if (canvas == null) return null;
			canvas = canvas.rootCanvas;
			return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
		}

		#endregion

		#region The page

		private static void Build(NavigationManager nav) {
			var pages = nav._pageCanvas;
			var taskPages = pages != null ? pages.Find("TaskPages") : null;
			var template = taskPages != null ? taskPages.Find("WoodcuttingPage") : null;
			var templateHeader = template != null ? template.Find("SkillHeader") : null;
			if (templateHeader == null) {
				IdleLog.Warn("Bird watching: couldn't find a skill page to model the page on.");
				_failed = true;
				return;
			}

			// Same place and size as the game's skill pages.
			var root = Rect(PageName, pages);
			CopyRect(taskPages.GetComponent<RectTransform>(), root);
			root.gameObject.SetActive(false);

			// Swallows clicks, so nothing on the covered page can be pressed through ours.
			var blocker = Rect("Blocker", root);
			Stretch(blocker);
			blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0);

			var inner = Rect("Page", root);
			CopyRect(template.GetComponent<RectTransform>(), inner);

			var header = Object.Instantiate(templateHeader.gameObject, inner);
			header.name = "SkillHeader";
			header.SetActive(true);
			foreach (var localization in header.GetComponentsInChildren<global::LocalizationText>(true))
				Object.DestroyImmediate(localization);

			var name = HeaderText(header.transform, "NameText");
			if (name != null) name.text = Title;
			_levelText = HeaderText(header.transform, "LevelText");
			_experienceText = HeaderText(header.transform, "ExperienceText");
			var fill = header.transform.Find("TaskPageProgressSlider/ProgressFill");
			if (fill != null) {
				_progressFill = fill.GetComponent<Image>();
				_progressRect = fill.GetComponent<RectTransform>();
			}

			// Where a skill page lists its tasks, ours lists the birds.
			var body = Rect("Body", inner);
			var list = template.Find("TaskScrollRect");
			if (list != null) CopyRect(list.GetComponent<RectTransform>(), body);
			else { Stretch(body); body.offsetMax = new Vector2(0, -160); }
			body.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.08f, 0.10f, 0.78f);

			_bodyText = CraftCalculatorPopup.Text("Text", body, "", 18, TextAlignmentOptions.TopLeft);
			_bodyText.richText = true;
			_bodyText.enableWordWrapping = false;
			_bodyText.enableAutoSizing = true;
			_bodyText.fontSizeMin = 10;
			_bodyText.fontSizeMax = 20;
			Stretch(_bodyText.rectTransform);
			_bodyText.rectTransform.offsetMin = new Vector2(24, 16);
			_bodyText.rectTransform.offsetMax = new Vector2(-24, -16);

			BirdScene.Build(inner);
			_page = root.gameObject;
		}

		// One of the header's texts, with anything the game or the mod hung on the original
		// (hover texts showing the real skill's numbers) taken off.
		private static TextMeshProUGUI HeaderText(Transform header, string name) {
			var child = header.Find(name);
			if (child == null) return null;
			var text = child.GetComponent<TextMeshProUGUI>();
			foreach (var behaviour in child.GetComponents<MonoBehaviour>()) {
				if (behaviour == null || (text != null && behaviour.Pointer == text.Pointer)) continue;
				Object.DestroyImmediate(behaviour);
			}
			if (text != null) text.raycastTarget = false;
			return text;
		}

		private static void Refresh() {
			var level = BirdWatching.Level;
			var experience = BirdWatching.Experience;
			var from = SkillUtils.GetExperienceForLevel(level);
			var to = SkillUtils.GetExperienceForLevel(level + 1);
			var maxed = to <= from;
			var done = maxed ? 1f : Mathf.Clamp01((experience - from) / (float)(to - from));

			if (_levelText != null) _levelText.text = "Level " + level;
			if (_experienceText != null)
				_experienceText.text = maxed
					? Number(experience) + " xp"
					: Number(experience) + " / " + Number(to) + " xp";
			if (_progressFill != null) {
				if (_progressFill.type == Image.Type.Filled) _progressFill.fillAmount = done;
				else if (_progressRect != null) _progressRect.anchorMax = new Vector2(done, _progressRect.anchorMax.y);
			}
			if (_bodyText == null) return;

			var text = new StringBuilder();
			if (!BirdWatching.Loaded) text.Append("Getting the binoculars...\n");
			else if (BirdWatching.Idle) {
				var bar = Mathf.RoundToInt(BirdWatching.Progress * 20);
				text.Append("<color=#7BED9F>Watching for birds</color>  <color=#7BED9F>")
					.Append('|', bar).Append("</color><color=#4B5563>").Append('|', 20 - bar).Append("</color>\n");
			} else {
				text.Append("<color=#FDCB6E>You are busy.</color> Birds only show up while you are doing nothing at all.\n");
			}
			text.Append("Last sighting: ").Append(BirdWatching.LastSighting ?? "none yet").Append("\n\n");

			text.Append("<color=#9CA3AF>Bird<pos=46%>Level<pos=60%>Experience<pos=80%>Spotted</color>\n");
			for (var i = 0; i < BirdWatching.Birds.Length; i++) {
				var bird = BirdWatching.Birds[i];
				var locked = bird.Level > level;
				if (locked) text.Append("<color=#6B7280>");
				text.Append(locked ? "???" : bird.Name)
					.Append("<pos=46%>").Append(bird.Level)
					.Append("<pos=60%>").Append(locked ? "?" : Number(bird.Experience))
					.Append("<pos=80%>").Append(locked ? "-" : Number(BirdWatching.SpottedCount(i)));
				if (locked) text.Append("</color>");
				text.Append('\n');
			}
			text.Append("\n<size=80%><color=#9CA3AF>Bird Watching is added by Idle Plus. It exists only on this computer and does nothing in the real game.</color></size>");
			_bodyText.text = text.ToString();
		}

		private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

		#endregion

		#region Small helpers

		private static RectTransform Rect(string name, Transform parent) {
			var obj = new GameObject(name);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Stretch(RectTransform rect) {
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = rect.offsetMax = Vector2.zero;
		}

		private static void CopyRect(RectTransform from, RectTransform to) {
			if (from == null) { Stretch(to); return; }
			to.anchorMin = from.anchorMin;
			to.anchorMax = from.anchorMax;
			to.pivot = from.pivot;
			to.anchoredPosition = from.anchoredPosition;
			to.sizeDelta = from.sizeDelta;
			to.localScale = from.localScale;
		}

		#endregion
	}
}
