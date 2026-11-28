using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Tabs {

	/// <summary>
	/// Browser-like tabs for people who play several accounts. Every account
	/// still runs in its own game window; each window shows a strip with one
	/// tab per open window. Clicking a tab brings that window forward in the
	/// same place, so it looks like the content changed. The windows can also
	/// be laid out side by side, and only one of them has a taskbar button.
	///
	/// The windows know about each other through small files in the mod's
	/// folder. All of this is window handling on the player's own computer;
	/// nothing is sent to the game.
	/// </summary>
	public static class WindowTabs {

		private class Window {
			public int Pid;
			public IntPtr Handle;
			public long Started;
			public string Name;
			public bool Attention;
		}

		private const float TickEvery = 0.25f;
		private const float StripHeight = 26f;

		private static readonly Color StripColor = new Color(0.07f, 0.08f, 0.11f, 0.94f);
		private static readonly Color TabColor = new Color(0.17f, 0.19f, 0.24f, 1f);
		private static readonly Color CurrentTabColor = new Color(0.13f, 0.50f, 0.40f, 1f);
		private static readonly Color ButtonColor = new Color(0.25f, 0.28f, 0.33f, 1f);

		private static readonly int Me = Process.GetCurrentProcess().Id;
		private static long _started;
		private static float _nextTick, _nextHeartbeat, _noClaimUntil, _nextTaskbarRepeat;
		private static string _ownFileText;
		private static bool _attention;
		private static bool _loggedError;
		private static bool _taskbarHidden;
		private static bool _minimizedToFollow;

		// What all windows agree on.
		private static List<Window> _windows = new List<Window>();
		private static int _active;
		private static string _layout = TabLayouts.Tabs;
		private static string _savedRect = "";

		private static GameObject _root, _menu;
		private static RectTransform _strip;
		private static string _shown;

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "windows");
		private static string OwnFile => Path.Combine(Folder, Me.ToString(CultureInfo.InvariantCulture) + ".txt");
		private static string StateFile => Path.Combine(Folder, "state.txt");

		private static IntPtr MyHandle {
			get {
				if (IdlePlus.WindowHandle != IntPtr.Zero) return IdlePlus.WindowHandle;
				try { return Process.GetCurrentProcess().MainWindowHandle; } catch { return IntPtr.Zero; }
			}
		}

		// 0: off, 1: always, 2: only when several windows are open.
		private static int Mode => ModSettings.Features.AccountTabs.Value;

		/// <summary>Something happened in this window the player should look at (idle, died...).</summary>
		public static void NeedAttention() {
			try { if (!Application.isFocused) _attention = true; } catch { /* not important */ }
		}

		#region Every frame

		public static void Tick() {
			try {
				if (Mode != 0) Shortcuts();
				if (Time.unscaledTime < _nextTick) return;
				_nextTick = Time.unscaledTime + TickEvery;
				Update();
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Account tabs failed.", e);
			}
		}

		private static void Update() {
			var handle = MyHandle;
			if (handle == IntPtr.Zero) return;

			if (Mode == 0) {
				// Turned off: leave no trace.
				if (_ownFileText != null) { TryDelete(OwnFile); _ownFileText = null; }
				if (_taskbarHidden && Win32.SetTaskbarButton(handle, true)) _taskbarHidden = false;
				if (_root != null) _root.SetActive(false);
				return;
			}

			var focused = Application.isFocused;
			if (focused) _attention = false;
			WriteOwnFile(handle);
			ReadWindows();
			ReadState();

			// Nobody is the current window (it was closed): the oldest one takes over.
			if (Find(_active) == null && _windows.Count > 0 && _windows[0].Pid == Me) WriteState(Me, _layout, _savedRect);
			// The player clicked this window or switched to it some other way.
			if (focused && _active != Me && Time.unscaledTime >= _noClaimUntil) WriteState(Me, _layout, _savedRect);

			var several = _windows.Count >= 2;
			UpdateTaskbar(handle, several);
			if (several && _layout == TabLayouts.Tabs && _active != Me) Follow(handle);
			else _minimizedToFollow = false;

			var show = Mode == 1 || several;
			if (!show) {
				if (_root != null) _root.SetActive(false);
				return;
			}
			Draw();
		}

		// Ctrl+1..9 goes to that tab, Ctrl+Tab to the next one.
		private static void Shortcuts() {
			if (_windows.Count < 2 || !Application.isFocused) return;
			if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
			if (Input.GetKeyDown(KeyCode.Tab)) {
				var index = _windows.FindIndex(w => w.Pid == Me);
				if (index >= 0) SwitchTo(_windows[(index + 1) % _windows.Count]);
				return;
			}
			for (var i = 0; i < 9 && i < _windows.Count; i++) {
				if (!Input.GetKeyDown(KeyCode.Alpha1 + i)) continue;
				if (_windows[i].Pid != Me) SwitchTo(_windows[i]);
				return;
			}
		}

		#endregion

		#region What the windows share

		private static void WriteOwnFile(IntPtr handle) {
			if (_started == 0) {
				try { _started = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks; }
				catch { _started = DateTime.UtcNow.Ticks; }
			}
			var name = "Main menu";
			try {
				if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == API.Utility.Scenes.Game) {
					var data = global::Player.PlayerData.Instance;
					if (data != null && !string.IsNullOrEmpty(data.Username)) name = data.Username;
				}
			} catch { /* keep "Main menu" */ }

			var text = handle.ToInt64().ToString(CultureInfo.InvariantCulture) + "|" +
			           _started.ToString(CultureInfo.InvariantCulture) + "|" + (_attention ? "1" : "0") + "|" + name.Replace('|', ' ');
			if (text == _ownFileText && Time.unscaledTime < _nextHeartbeat) return;
			_nextHeartbeat = Time.unscaledTime + 5f;
			_ownFileText = text;
			try {
				Directory.CreateDirectory(Folder);
				SharedFiles.WriteAllText(OwnFile, text);
			} catch { /* try again next time */ }
		}

		private static void ReadWindows() {
			var windows = new List<Window>();
			if (Directory.Exists(Folder)) {
				foreach (var file in Directory.GetFiles(Folder, "*.txt")) {
					var fileName = Path.GetFileNameWithoutExtension(file);
					if (!int.TryParse(fileName, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) continue;
					var parts = (SharedFiles.ReadAllText(file) ?? "").Split(new[] { '|' }, 4);
					if (parts.Length != 4 ||
					    !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var handle) ||
					    !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var started)) continue;
					var window = new Window {
						Pid = pid, Handle = new IntPtr(handle), Started = started, Attention = parts[2] == "1", Name = parts[3].Trim()
					};
					// A game that was closed (or crashed) leaves its file behind.
					if (pid != Me && !Win32.IsWindow(window.Handle)) { TryDelete(file); continue; }
					windows.Add(window);
				}
			}
			windows.Sort((a, b) => a.Started != b.Started ? a.Started.CompareTo(b.Started) : a.Pid.CompareTo(b.Pid));
			_windows = windows;
		}

		private static void ReadState() {
			_active = 0;
			_layout = TabLayouts.Tabs;
			_savedRect = "";
			var text = SharedFiles.ReadAllText(StateFile);
			if (string.IsNullOrEmpty(text)) return;
			foreach (var line in text.Split('\n')) {
				var split = line.IndexOf('=');
				if (split <= 0) continue;
				string key = line.Substring(0, split).Trim(), value = line.Substring(split + 1).Trim();
				if (key == "active") int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _active);
				else if (key == "layout" && Array.IndexOf(TabLayouts.Ids, value) >= 0) _layout = value;
				else if (key == "rect") _savedRect = value;
			}
		}

		private static void WriteState(int active, string layout, string savedRect) {
			_active = active;
			_layout = layout;
			_savedRect = savedRect ?? "";
			try {
				Directory.CreateDirectory(Folder);
				SharedFiles.WriteAllText(StateFile, "active=" + active.ToString(CultureInfo.InvariantCulture) +
				                                    "\nlayout=" + layout + "\nrect=" + _savedRect);
			} catch { /* the other windows will sort it out */ }
		}

		private static Window Find(int pid) => _windows.Find(w => w.Pid == pid);

		private static void TryDelete(string file) {
			try { File.Delete(file); } catch { /* another window may have done it */ }
		}

		/// <summary>The game is closing: take this window off the list straight away.</summary>
		public static void Closing() {
			TryDelete(OwnFile);
		}

		#endregion

		#region Taskbar and staying in step

		// Only the current window keeps its taskbar button.
		private static void UpdateTaskbar(IntPtr handle, bool several) {
			var hide = several && _active != Me && ModSettings.Features.AccountTabsOneTaskbarButton.Value;
			if (hide) {
				// Windows puts the button back now and then (after a restore...), so repeat it.
				if (_taskbarHidden && Time.unscaledTime < _nextTaskbarRepeat) return;
				_nextTaskbarRepeat = Time.unscaledTime + 2f;
				if (Win32.SetTaskbarButton(handle, false)) _taskbarHidden = true;
			} else if (_taskbarHidden) {
				if (Win32.SetTaskbarButton(handle, true)) _taskbarHidden = false;
			}
		}

		// In tabs layout the windows behind stay exactly where the current one is,
		// so moving, resizing or minimising it behaves like one window.
		private static void Follow(IntPtr handle) {
			var active = Find(_active);
			if (active == null || !Win32.IsWindow(active.Handle)) return;

			if (Win32.IsIconic(active.Handle)) {
				if (!Win32.IsIconic(handle)) {
					Win32.ShowWindow(handle, Win32.SW_SHOWMINNOACTIVE);
					_minimizedToFollow = true;
				}
				return;
			}
			if (Win32.IsIconic(handle)) {
				if (!_minimizedToFollow) return; // the player minimised this one, leave it
				Win32.ShowWindow(handle, Win32.SW_SHOWNOACTIVATE);
				_minimizedToFollow = false;
				return;
			}
			_minimizedToFollow = false;

			if (Win32.IsZoomed(handle)) {
				if (!Win32.IsZoomed(active.Handle)) Win32.ShowWindow(handle, Win32.SW_SHOWNOACTIVATE);
				return;
			}
			if (!Win32.TryGetRect(active.Handle, out var wanted) || !Win32.TryGetRect(handle, out var mine)) return;
			if (wanted.Width < 200 || wanted.Height < 150) return;
			if (!wanted.Same(mine)) Win32.Place(handle, wanted);
		}

		#endregion

		#region What the buttons do

		private static void SwitchTo(Window target) {
			if (target == null || target.Pid == Me || !Win32.IsWindow(target.Handle)) return;
			var handle = MyHandle;
			_noClaimUntil = Time.unscaledTime + 1.5f;
			WriteState(target.Pid, _layout, _savedRect);

			if (_layout == TabLayouts.Tabs) {
				if (Win32.IsZoomed(handle)) {
					Win32.ShowWindow(target.Handle, Win32.SW_MAXIMIZE);
				} else {
					if (Win32.IsIconic(target.Handle) || Win32.IsZoomed(target.Handle)) Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
					if (Win32.TryGetRect(handle, out var rect)) Win32.Place(target.Handle, rect);
				}
			} else if (Win32.IsIconic(target.Handle)) {
				Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
			}
			Win32.SetForegroundWindow(target.Handle);
		}

		private static void ApplyLayout(string layout) {
			var handle = MyHandle;
			if (_menu != null) _menu.SetActive(false);
			var saved = _savedRect;

			// Remember where the tabs were, to go back to.
			if (_layout == TabLayouts.Tabs && layout != TabLayouts.Tabs && Win32.TryGetRect(handle, out var now)) {
				saved = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4}",
					now.Left, now.Top, now.Right, now.Bottom, Win32.IsZoomed(handle) ? 1 : 0);
				// A maximised window can't be placed in a cell.
			}

			if (layout == TabLayouts.Tabs) {
				// Put this window back where the tabs were; the others follow it by themselves.
				var parts = (saved ?? "").Split(',');
				if (parts.Length == 5 && parts[4] == "1") {
					Win32.ShowWindow(handle, Win32.SW_MAXIMIZE);
				} else if (parts.Length == 5 &&
				           int.TryParse(parts[0], out var left) && int.TryParse(parts[1], out var top) &&
				           int.TryParse(parts[2], out var right) && int.TryParse(parts[3], out var bottom) &&
				           right - left >= 200 && bottom - top >= 150) {
					if (Win32.IsZoomed(handle)) Win32.ShowWindow(handle, Win32.SW_RESTORE);
					Win32.Place(handle, new Win32.RECT { Left = left, Top = top, Right = right, Bottom = bottom });
				} else {
					Win32.ShowWindow(handle, Win32.SW_MAXIMIZE);
				}
			} else {
				if (!Win32.TryGetWorkArea(handle, out var area)) return;
				var cells = TabLayouts.Cells(layout, _windows.Count, area);
				for (var i = 0; i < _windows.Count && i < cells.Count; i++) {
					var window = _windows[i];
					if (!Win32.IsWindow(window.Handle)) continue;
					if (Win32.IsIconic(window.Handle) || Win32.IsZoomed(window.Handle))
						Win32.ShowWindow(window.Handle, Win32.SW_SHOWNOACTIVATE);
					Win32.Place(window.Handle, Win32.WithInvisibleBorder(window.Handle, cells[i]));
				}
			}

			_noClaimUntil = 0;
			WriteState(Me, layout, saved);
			_shown = null;
		}

		// Start another copy of the game, the same way this one was started, to log another account in.
		private static void OpenAnother() {
			var exe = Process.GetCurrentProcess().MainModule.FileName;
			var start = new ProcessStartInfo(exe) {
				UseShellExecute = false,
				WorkingDirectory = Path.GetDirectoryName(exe) ?? ""
			};
			Win32.ForFreshGame(start);
			Process.Start(start);
			IdleLog.Info("Account tabs: started another game window.");
		}

		#endregion

		#region The strip

		private static void Draw() {
			var signature = new StringBuilder();
			signature.Append(_active).Append('/').Append(_layout).Append('/').Append(Screen.height);
			foreach (var window in _windows)
				signature.Append('/').Append(window.Pid).Append(':').Append(window.Name).Append(window.Attention ? "!" : "");

			if (_root != null && _root.activeSelf && signature.ToString() == _shown) return;
			var menuOpen = _menu != null && _menu.activeSelf;
			Build();
			_shown = signature.ToString();
			_menu.SetActive(menuOpen);
			_root.SetActive(true);
		}

		private static void Build() {
			if (_root != null) UnityEngine.Object.Destroy(_root);
			if (CraftCalculatorPopup.Font == null) {
				var any = UnityEngine.Object.FindObjectOfType<TextMeshProUGUI>();
				if (any != null) CraftCalculatorPopup.Font = any.font;
			}

			_root = new GameObject("IdlePlusTabs");
			UnityEngine.Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 29990;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
			// Stay readable in a small window of a grid layout, don't get huge on a big screen.
			scaler.scaleFactor = Mathf.Clamp(Screen.height / 1000f, 0.85f, 1.5f);
			_root.AddComponent<GraphicRaycaster>();

			_strip = Rect("Strip", _root.transform);
			_strip.anchorMin = _strip.anchorMax = _strip.pivot = new Vector2(0.5f, 1f);
			_strip.anchoredPosition = Vector2.zero;
			_strip.gameObject.AddComponent<Image>().color = StripColor;
			var row = _strip.gameObject.AddComponent<HorizontalLayoutGroup>();
			row.spacing = 3;
			row.padding = new RectOffset(4, 4, 2, 2);
			row.childAlignment = TextAnchor.MiddleCenter;
			row.childControlWidth = row.childControlHeight = true;
			row.childForceExpandWidth = row.childForceExpandHeight = false;
			var fitter = _strip.gameObject.AddComponent<ContentSizeFitter>();
			fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			for (var i = 0; i < _windows.Count; i++) {
				var window = _windows[i];
				var label = (window.Attention ? "<color=#FDCB6E>!</color> " : "") + window.Name;
				var current = window.Pid == Me;
				Button("Tab" + window.Pid, _strip, label, current ? CurrentTabColor : TabColor, 150, () => SwitchTo(window));
			}
			Button("Add", _strip, "+", ButtonColor, 28, OpenAnother);
			// With a single window there is nothing to lay out.
			if (_windows.Count >= 2)
				Button("Layout", _strip, "Layout", ButtonColor, 64, () => _menu.SetActive(!_menu.activeSelf));

			// The layout choices, opening below the strip.
			var menu = Rect("LayoutMenu", _root.transform);
			menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0.5f, 1f);
			menu.anchoredPosition = new Vector2(0, -(StripHeight + 6));
			menu.gameObject.AddComponent<Image>().color = StripColor;
			var column = menu.gameObject.AddComponent<VerticalLayoutGroup>();
			column.spacing = 3;
			column.padding = new RectOffset(4, 4, 4, 4);
			column.childControlWidth = column.childControlHeight = true;
			column.childForceExpandWidth = true;
			column.childForceExpandHeight = false;
			var menuFitter = menu.gameObject.AddComponent<ContentSizeFitter>();
			menuFitter.horizontalFit = menuFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			for (var i = 0; i < TabLayouts.Ids.Length; i++) {
				var id = TabLayouts.Ids[i];
				Button("Layout" + id, menu, TabLayouts.Names[i], id == _layout ? CurrentTabColor : TabColor, 190, () => ApplyLayout(id));
			}
			_menu = menu.gameObject;
			_menu.SetActive(false);
		}

		private static RectTransform Rect(string name, Transform parent) {
			var rect = new GameObject(name).AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Button(string name, Transform parent, string label, Color color, float width, Action onClick) {
			var rect = Rect(name, parent);
			var element = rect.gameObject.AddComponent<LayoutElement>();
			element.minWidth = element.preferredWidth = width;
			element.minHeight = element.preferredHeight = StripHeight - 4;
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Account tabs button '{name}' failed.", e); }
			}));
			var text = CraftCalculatorPopup.Text("Label", rect, label, 13, TextAlignmentOptions.Center);
			text.richText = true;
			text.enableWordWrapping = false;
			text.overflowMode = TextOverflowModes.Ellipsis;
			text.rectTransform.anchorMin = Vector2.zero;
			text.rectTransform.anchorMax = Vector2.one;
			text.rectTransform.offsetMin = new Vector2(4, 0);
			text.rectTransform.offsetMax = new Vector2(-4, 0);
		}

		#endregion
	}
}
