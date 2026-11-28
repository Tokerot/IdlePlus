using System;
using System.IO;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using Navigation;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// A small button next to the "Account" title that collapses the left
	/// sidebar to a strip of icons, giving the page the freed width, and
	/// expands it again. Only moves things on screen.
	/// </summary>
	public static class SidebarCollapse {

		private const string ToggleName = "IdlePlusSidebarToggle";
		private const string HiddenTitle = "IdlePlusHiddenTitle";

		// A rect edge we moved: what the game had, and what we set.
		private class Edge {
			public Vector2 Original, Applied;
			public bool IsApplied;
		}

		private static bool _collapsed;
		private static bool _loaded;
		private static float _nextTick;
		private static bool _loggedError;

		private static RectTransform _nav, _page;
		private static readonly Edge NavEdge = new Edge(), PageEdge = new Edge();
		private static float _delta;
		private static TextMeshProUGUI _toggleLabel;

		private static string SaveFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "sidebar.txt");

		/// <summary>Called every frame, does its work a few times a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextTick) return;
			_nextTick = Time.unscaledTime + 0.25f;
			try { Update(); }
			catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Sidebar collapse failed.", e);
			}
		}

		private static void Update() {
			if (!_loaded) {
				_loaded = true;
				_collapsed = (SharedFiles.ReadAllText(SaveFile) ?? "").Trim() == "collapsed";
			}

			if (_nav == null) {
				NavEdge.IsApplied = PageEdge.IsApplied = false;
				_toggleLabel = null;
				var manager = NavigationManager.Instance;
				if (manager == null) return;
				_nav = manager.GetComponent<RectTransform>();
				_page = _nav.parent != null ? _nav.parent.Find("PageCanvas")?.GetComponent<RectTransform>() : null;
				if (_page == null) { _nav = null; return; }
			}

			EnsureToggle();

			// The phone layout has its own drawer, leave it alone.
			var want = _collapsed && Screen.width >= Screen.height;
			if (want) Collapse();
			else Expand();
		}

		private static void Collapse() {
			// The game may lay the sidebar out again (window resized...). If an
			// edge is no longer where we put it, what's there now is the game's.
			if (!NavEdge.IsApplied || _nav.offsetMax != NavEdge.Applied) {
				NavEdge.Original = _nav.offsetMax;
				var collapsedWidth = CollapsedWidth();
				_delta = Mathf.Max(0, _nav.rect.width - collapsedWidth);
				NavEdge.Applied = NavEdge.Original - new Vector2(_delta, 0);
				NavEdge.IsApplied = true;
				_nav.offsetMax = NavEdge.Applied;
				IdleLog.Info($"Sidebar collapsed to {collapsedWidth:0} wide (was {collapsedWidth + _delta:0}).");
			}
			if (!PageEdge.IsApplied || _page.offsetMin != PageEdge.Applied) {
				PageEdge.Original = _page.offsetMin;
				PageEdge.Applied = PageEdge.Original - new Vector2(_delta, 0);
				PageEdge.IsApplied = true;
				_page.offsetMin = PageEdge.Applied;
			}

			var mask = _nav.GetComponent<RectMask2D>();
			if (mask == null) mask = _nav.gameObject.AddComponent<RectMask2D>();
			if (!mask.enabled) mask.enabled = true;
			SetTitles(false);
		}

		private static void Expand() {
			if (NavEdge.IsApplied) {
				if (_nav.offsetMax == NavEdge.Applied) _nav.offsetMax = NavEdge.Original;
				NavEdge.IsApplied = false;
			}
			if (PageEdge.IsApplied) {
				if (_page.offsetMin == PageEdge.Applied) _page.offsetMin = PageEdge.Original;
				PageEdge.IsApplied = false;
			}
			var mask = _nav.GetComponent<RectMask2D>();
			if (mask != null && mask.enabled) mask.enabled = false;
			SetTitles(true);
		}

		/// <summary>Wide enough for a tab's icon with the same margin on both sides.</summary>
		private static float CollapsedWidth() {
			var icon = _nav.Find("AccountSection/HomeTab/ScalingObjects/Icon") as RectTransform;
			if (icon == null) icon = _nav.Find("AccountSection/HomeTab/ScalingObjects/Icon")?.GetComponent<RectTransform>();
			if (icon == null) return 84f;
			var corners = new Vector3[4];
			var array = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
			icon.GetWorldCorners(array);
			for (var i = 0; i < 4; i++) corners[i] = _nav.InverseTransformPoint(array[i]);
			var left = corners[0].x - _nav.rect.xMin;
			var right = corners[2].x - _nav.rect.xMin;
			if (left < 0 || right <= left) return 84f;
			return Mathf.Clamp(right + left, 48f, _nav.rect.width);
		}

		// The section titles ("Account", "Community"...) don't fit the strip. The
		// Account title stays as a row because it holds our button; the others
		// go completely, so they leave no gap. That also takes away the arrow
		// that turns the activities into a grid, which doesn't fit the strip.
		private static void SetTitles(bool visible) {
			for (var i = 0; i < _nav.childCount; i++) {
				var section = _nav.GetChild(i);
				var title = section.Find("Title");
				if (title == null) continue;
				var keepRow = section.name == "AccountSection";
				var rowVisible = visible || keepRow;
				if (title.gameObject.activeSelf != rowVisible) title.gameObject.SetActive(rowVisible);
				var text = title.Find("Text");
				if (text != null && text.gameObject.activeSelf != visible) text.gameObject.SetActive(visible);
			}
		}

		private static void EnsureToggle() {
			var title = _nav.Find("AccountSection/Title");
			if (title == null) return;
			if (_toggleLabel != null) {
				var wanted = _collapsed ? ">" : "<";
				if (_toggleLabel.text != wanted) _toggleLabel.text = wanted;
				return;
			}
			var existing = title.Find(ToggleName);
			if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

			var titleText = title.Find("Text")?.GetComponent<TextMeshProUGUI>();
			if (CraftCalculatorPopup.Font == null && titleText != null) CraftCalculatorPopup.Font = titleText.font;

			var obj = new GameObject(ToggleName);
			var rect = obj.AddComponent<RectTransform>();
			rect.SetParent(title, false);
			rect.sizeDelta = new Vector2(34, 34);
			var element = obj.AddComponent<LayoutElement>();
			element.minWidth = element.preferredWidth = 34;
			element.minHeight = element.preferredHeight = 34;
			element.flexibleWidth = 0;
			element.flexibleHeight = 0;

			// One of the game's teal shades, so the colour theme recolours it too.
			var image = obj.AddComponent<Image>();
			image.color = new Color(0.10f, 0.42f, 0.40f, 1f);
			var button = obj.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { Toggle(); }
				catch (Exception e) { IdleLog.Error("Sidebar toggle failed.", e); }
			}));

			_toggleLabel = CraftCalculatorPopup.Text("Label", rect, _collapsed ? ">" : "<", 22, TextAlignmentOptions.Center);
			_toggleLabel.rectTransform.anchorMin = Vector2.zero;
			_toggleLabel.rectTransform.anchorMax = Vector2.one;
			_toggleLabel.rectTransform.offsetMin = _toggleLabel.rectTransform.offsetMax = Vector2.zero;
			_toggleLabel.fontStyle = FontStyles.Bold;
		}

		private static void Toggle() {
			_collapsed = !_collapsed;
			_nextTick = 0;
			try { SharedFiles.WriteAllText(SaveFile, _collapsed ? "collapsed" : "expanded"); }
			catch (Exception e) { IdleLog.Warn("Couldn't save the sidebar state: " + e.Message); }
		}
	}
}
