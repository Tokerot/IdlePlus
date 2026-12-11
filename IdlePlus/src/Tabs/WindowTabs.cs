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
		private static readonly Color CloseColor = new Color(0.70f, 0.16f, 0.16f, 1f);

		private static readonly int Me = Process.GetCurrentProcess().Id;
		private static long _started;
		private static float _nextTick, _nextHeartbeat, _noClaimUntil, _nextTaskbarRepeat;
		private static string _ownFileText;
		private static bool _attention;
		private static bool _loggedError;
		private static bool _taskbarHidden;
		private static bool _minimizedToFollow;

		// The strip can be folded into a small tab and slid along the top of the window.
		private static bool _stripLoaded, _collapsed;
		private static float _offset;                     // sideways position, as a fraction of the window's width
		private static RectTransform _handle;
		private static float _scale = 1f;
		private static bool _dragging, _dragMoved;
		private static float _dragStartX, _dragStartOffset;

		// Closing everything with the X, and opening it all again next time.
		private static float _closeArmedUntil = -1f;      // the X was clicked once, waiting for the second click
		private static bool _sessionChecked;
		private static int _restoreCount;                 // how many windows the last session had
		private static string _restoreLayout;
		private static float _restoreGiveUp, _restoreApplyAt = -1f, _restoreSettleAt = -1f;
		private static int _restorePlaced;                // how many windows were there the last time we placed them
		private static string _settleLayout;

		// What all windows agree on.
		private static List<Window> _windows = new List<Window>();
		private static int _active;
		private static string _layout = TabLayouts.Free;
		private static string _savedRect = "";

		private static GameObject _root, _menu;
		private static RectTransform _strip;
		private static string _shown;

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "windows");
		private static string OwnFile => Path.Combine(Folder, Me.ToString(CultureInfo.InvariantCulture) + ".txt");
		private static string StateFile => Path.Combine(Folder, "state.txt");
		private static string ClosingFile => Path.Combine(Folder, "closing.txt");
		private static string SessionFile => Path.Combine(Folder, "last-session.txt");
		private static string StripFile => Path.Combine(Folder, "strip.txt");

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
				if (Mode != 0) { Shortcuts(); DragHandle(); }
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
			// Another window's X asked every game window to close.
			if (CloseRequested()) {
				IdleLog.Info("Account tabs: closing, as asked by another game window.");
				TryDelete(OwnFile);
				Application.Quit();
				return;
			}
			WriteOwnFile(handle);
			ReadWindows();
			ReadState();
			Restore();
			Settle();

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
			_layout = TabLayouts.Free;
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
			var hide = several && _active != Me && _layout != TabLayouts.Free && ModSettings.Features.AccountTabsOneTaskbarButton.Value;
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

		/// <param name="planned">How many windows there will be, when some are still starting: each window
		/// that is already there then goes straight to its final place.</param>
		private static void ApplyLayout(string layout, int planned = 0) {
			var handle = MyHandle;
			if (_menu != null) _menu.SetActive(false);
			var saved = _savedRect;

			// Remember where the tabs were, to go back to.
			if (_layout == TabLayouts.Tabs && layout != TabLayouts.Tabs && Win32.TryGetRect(handle, out var now)) {
				saved = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4}",
					now.Left, now.Top, now.Right, now.Bottom, Win32.IsZoomed(handle) ? 1 : 0);
				// A maximised window can't be placed in a cell.
			}

			if (layout == TabLayouts.Free) {
				// Normal windows: coming from tabs they all sit on one spot, so step them apart once.
				if (_layout == TabLayouts.Tabs && !Win32.IsZoomed(handle) && Win32.TryGetRect(handle, out var from)) {
					var step = 0;
					foreach (var window in _windows) {
						if (window.Pid == Me || !Win32.IsWindow(window.Handle)) continue;
						step += 40;
						if (Win32.IsIconic(window.Handle) || Win32.IsZoomed(window.Handle)) Win32.ShowWindow(window.Handle, Win32.SW_SHOWNOACTIVATE);
						Win32.Place(window.Handle, new Win32.RECT { Left = from.Left + step, Top = from.Top + step, Right = from.Right + step, Bottom = from.Bottom + step });
					}
				}
			} else if (layout == TabLayouts.Tabs) {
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
				var cells = TabLayouts.Cells(layout, Math.Max(_windows.Count, planned), area);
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
		#region Folding and sliding the strip

		private static void LoadStrip() {
			if (_stripLoaded) return;
			_stripLoaded = true;
			try {
				var text = SharedFiles.ReadAllText(StripFile);
				if (string.IsNullOrEmpty(text)) return;
				foreach (var line in text.Split('\n')) {
					var split = line.IndexOf('=');
					if (split <= 0) continue;
					var value = line.Substring(split + 1).Trim();
					if (line.StartsWith("collapsed")) _collapsed = value == "1";
					else if (line.StartsWith("offset") && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var offset))
						_offset = Mathf.Clamp(offset, -0.47f, 0.47f);
				}
			} catch { /* start in the middle, open */ }
		}

		private static void SaveStrip() {
			try {
				Directory.CreateDirectory(Folder);
				SharedFiles.WriteAllText(StripFile, "collapsed=" + (_collapsed ? "1" : "0") + "\noffset=" +
				                                    _offset.ToString("0.###", CultureInfo.InvariantCulture));
			} catch { /* it is only a preference */ }
		}

		// Where the strip sits sideways. The remembered position is where its middle should be; if
		// the strip is too wide to fit there (unfolded near an edge) it is pushed back inside the
		// window, without forgetting where the folded tab was.
		private static float StripX() {
			var scale = Mathf.Max(0.1f, _scale);
			var wanted = _offset * Screen.width / scale;
			if (_strip == null) return wanted;
			var room = Screen.width / scale / 2f - _strip.rect.width / 2f - 2f;
			return room <= 0 ? 0f : Mathf.Clamp(wanted, -room, room);
		}

		private static void PlaceStrip() {
			if (_strip == null) return;
			var x = StripX();
			_strip.anchoredPosition = new Vector2(x, 0f);
			if (_menu != null) {
				var menu = _menu.GetComponent<RectTransform>();
				if (menu != null) menu.anchoredPosition = new Vector2(x, menu.anchoredPosition.y);
			}
		}

		// The handle at the left of the strip: a click folds or unfolds it, a drag slides it sideways.
		// Called every frame.
		private static void DragHandle() {
			if (_root == null || !_root.activeSelf || _handle == null) { _dragging = false; return; }
			var mouse = Input.mousePosition;
			if (Input.GetMouseButtonDown(0) &&
			    RectTransformUtility.RectangleContainsScreenPoint(_handle, new Vector2(mouse.x, mouse.y), null)) {
				_dragging = true;
				_dragMoved = false;
				_dragStartX = mouse.x;
				_dragStartOffset = _offset;
			}
			if (!_dragging) return;

			if (Input.GetMouseButton(0)) {
				var moved = mouse.x - _dragStartX;
				if (Mathf.Abs(moved) > 6f) _dragMoved = true;
				if (_dragMoved) {
					_offset = Mathf.Clamp(_dragStartOffset + moved / Mathf.Max(1f, Screen.width), -0.47f, 0.47f);
					PlaceStrip();
				}
				return;
			}

			// Released.
			_dragging = false;
			if (!_dragMoved) {
				_collapsed = !_collapsed;
				_shown = null; // draw it again, folded or unfolded
			}
			SaveStrip();
		}

		#endregion

		#region Close all, and open it all again

		// The X: the first click arms it for a few seconds, the second one closes every game window.
		private static void CloseAllClicked() {
			if (Time.unscaledTime > _closeArmedUntil) {
				_closeArmedUntil = Time.unscaledTime + 4f;
				_shown = null;
				return;
			}
			try {
				Directory.CreateDirectory(Folder);
				// What to open again next time: how many windows, in which layout.
				SharedFiles.WriteAllText(SessionFile, "count=" + _windows.Count.ToString(CultureInfo.InvariantCulture) + "\nlayout=" + _layout);
				SharedFiles.WriteAllText(ClosingFile, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
			} catch (Exception e) {
				IdleLog.Warn("Account tabs: couldn't tell the other windows to close: " + e.Message);
			}
			IdleLog.Info($"Account tabs: closing all {_windows.Count} game windows.");
			TryDelete(OwnFile);
			Application.Quit();
		}

		// True for a few seconds after any window's X was confirmed.
		private static bool CloseRequested() {
			try {
				var text = SharedFiles.ReadAllText(ClosingFile);
				if (string.IsNullOrEmpty(text)) return false;
				if (!long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)) return false;
				var age = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
				// A game started after the request must not close itself.
				var mine = _started > 0 ? (DateTime.UtcNow - new DateTime(_started, DateTimeKind.Utc)).TotalSeconds : 0;
				if (age < 0 || age > 12 || mine < age) { if (age > 12) TryDelete(ClosingFile); return false; }
				return true;
			} catch { return false; }
		}

		// The first game window started after a "close all" opens the others again and, once they
		// are all there, puts them back in the layout they had.
		private static void Restore() {
			if (!_sessionChecked) {
				_sessionChecked = true;
				try {
					var text = SharedFiles.ReadAllText(SessionFile);
					if (!string.IsNullOrEmpty(text)) {
						// Only one window may act on it: take the note away straight away.
						TryDelete(SessionFile);
						int count = 0; string layout = TabLayouts.Tabs;
						foreach (var line in text.Split('\n')) {
							var split = line.IndexOf('=');
							if (split <= 0) continue;
							var value = line.Substring(split + 1).Trim();
							if (line.StartsWith("count")) int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
							else if (line.StartsWith("layout") && Array.IndexOf(TabLayouts.Ids, value) >= 0) layout = value;
						}
						if (count >= 2 && count <= 8 && ModSettings.Features.AccountTabsReopen.Value) {
							_restoreCount = count;
							_restoreLayout = layout;
							_restoreGiveUp = Time.unscaledTime + 180f;
							_restorePlaced = 0;
							IdleLog.Info($"Account tabs: opening {count - 1} more game window(s), as before, layout '{layout}'.");
							// All of them straight away: they load side by side instead of one after another.
							for (var i = 1; i < count; i++) {
								try { OpenAnother(); }
								catch (Exception e) { IdleLog.Error("Account tabs: couldn't open a game window.", e); }
							}
						}
					}
				} catch (Exception e) {
					IdleLog.Warn("Account tabs: couldn't read the last session: " + e.Message);
				}
			}
			if (_restoreCount == 0) return;

			// Put every window in its final place the moment it shows up, so they are already
			// arranged while they load, rather than all moving at the end.
			if (_restoreLayout != TabLayouts.Tabs && _restoreLayout != TabLayouts.Free && _windows.Count != _restorePlaced) {
				_restorePlaced = _windows.Count;
				try { ApplyLayout(_restoreLayout, _restoreCount); }
				catch (Exception e) { IdleLog.Error("Account tabs: couldn't place a game window.", e); }
			}

			// All there (or it has taken too long): once more, in case a window resized itself
			// while it was starting up, and again a little later.
			var allHere = _windows.Count >= _restoreCount;
			if (_restoreApplyAt < 0 && (allHere || Time.unscaledTime >= _restoreGiveUp)) _restoreApplyAt = Time.unscaledTime + 2f;
			if (_restoreApplyAt >= 0 && Time.unscaledTime >= _restoreApplyAt) {
				var layout = _restoreLayout;
				_restoreCount = 0;
				_restoreApplyAt = -1f;
				if (layout != TabLayouts.Tabs && layout != TabLayouts.Free && _windows.Count >= 2) {
					try { ApplyLayout(layout); }
					catch (Exception e) { IdleLog.Error("Account tabs: couldn't restore the layout.", e); }
					_settleLayout = layout;
					_restoreSettleAt = Time.unscaledTime + 8f;
				}
			}
		}

		// A last pass a few seconds after everything is in place.
		private static void Settle() {
			if (_restoreSettleAt < 0 || Time.unscaledTime < _restoreSettleAt) return;
			_restoreSettleAt = -1f;
			// Only if the player hasn't picked another layout in the meantime.
			if (_settleLayout != null && _settleLayout == _layout && _windows.Count >= 2) {
				try { ApplyLayout(_settleLayout); }
				catch (Exception e) { IdleLog.Error("Account tabs: couldn't settle the layout.", e); }
			}
		}

		#endregion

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
			var armed = Time.unscaledTime <= _closeArmedUntil;
			signature.Append(_active).Append('/').Append(_layout).Append('/').Append(Screen.height).Append(armed ? "/armed" : "")
				.Append(_collapsed ? "/folded" : "");
			foreach (var window in _windows)
				signature.Append('/').Append(window.Pid).Append(':').Append(window.Name).Append(window.Attention ? "!" : "");

			if (_root != null && _root.activeSelf && signature.ToString() == _shown) return;
			var menuOpen = _menu != null && _menu.activeSelf;
			Build();
			_shown = signature.ToString();
			_menu.SetActive(menuOpen && !_collapsed);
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
			_scale = Mathf.Clamp(Screen.height / 1000f, 0.85f, 1.5f);
			scaler.scaleFactor = _scale;
			_root.AddComponent<GraphicRaycaster>();

			_strip = Rect("Strip", _root.transform);
			_strip.anchorMin = _strip.anchorMax = _strip.pivot = new Vector2(0.5f, 1f);
			LoadStrip();
			_strip.gameObject.AddComponent<Image>().color = StripColor;
			var row = _strip.gameObject.AddComponent<HorizontalLayoutGroup>();
			row.spacing = 3;
			row.padding = new RectOffset(4, 4, 2, 2);
			row.childAlignment = TextAnchor.MiddleCenter;
			row.childControlWidth = row.childControlHeight = true;
			row.childForceExpandWidth = row.childForceExpandHeight = false;
			var fitter = _strip.gameObject.AddComponent<ContentSizeFitter>();
			fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			// The handle: click to fold the strip away or bring it back, drag to slide it along the top.
			// It is not a button; DragHandle() watches the mouse so it can tell a click from a drag.
			var attention = false;
			foreach (var window in _windows) if (window.Attention && window.Pid != Me) attention = true;
			var handle = Rect("Handle", _strip);
			var handleSize = handle.gameObject.AddComponent<LayoutElement>();
			handleSize.minWidth = handleSize.preferredWidth = _collapsed ? 64 : 20;
			handleSize.minHeight = handleSize.preferredHeight = StripHeight - 4;
			handle.gameObject.AddComponent<Image>().color = _collapsed ? CurrentTabColor : ButtonColor;
			var handleText = CraftCalculatorPopup.Text("Label", handle,
				_collapsed ? (attention ? "<color=#FDCB6E>!</color> " : "") + "Tabs " + _windows.Count : "::", 13, TextAlignmentOptions.Center);
			handleText.richText = true;
			handleText.enableWordWrapping = false;
			handleText.rectTransform.anchorMin = Vector2.zero;
			handleText.rectTransform.anchorMax = Vector2.one;
			handleText.rectTransform.offsetMin = handleText.rectTransform.offsetMax = Vector2.zero;
			_handle = handle;

			if (!_collapsed) {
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
				// Closes every game window. Asks once more first, so a slip of the mouse does nothing.
				if (Time.unscaledTime <= _closeArmedUntil)
					Button("CloseAll", _strip, _windows.Count >= 2 ? "Close all " + _windows.Count + "?" : "Close game?", CloseColor, 110, CloseAllClicked);
				else
					Button("CloseAll", _strip, "X", CloseColor, 28, CloseAllClicked);
			}
			PlaceStrip();

			// The layout choices, opening below the strip.
			var menu = Rect("LayoutMenu", _root.transform);
			menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0.5f, 1f);
			menu.anchoredPosition = new Vector2(_offset * Screen.width / Mathf.Max(0.1f, _scale), -(StripHeight + 6));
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
			// Its width is only known once it has been laid out; then it can be kept inside the window.
			LayoutRebuilder.ForceRebuildLayoutImmediate(_strip);
			PlaceStrip();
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
