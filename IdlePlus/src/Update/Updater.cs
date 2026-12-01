using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace IdlePlus.Update {

	/// <summary>
	/// When the game starts, looks on GitHub for a newer version of the mod.
	/// If there is none nothing is shown. If there is one, a window offers to
	/// download and install it; nothing is downloaded unless the player says
	/// so. The new version is used the next time the game starts, and the
	/// window offers to restart the game. After the restart a window confirms
	/// the update and shows what changed.
	///
	/// While a newer version exists and isn't in use, the settings show it: a
	/// "!" on the Idle Plus tab and both versions next to the mod's version.
	/// </summary>
	public static class Updater {

		private const string SettingsPopupPath = "PopupManager/Canvas/HardPopups/SettingsPopup2";
		private const string MarkName = "IdlePlusUpdateMark";
		private const string LogoPath = "GameCanvas/UISafeArea/HeaderPanel/Logo";
		private const string NoticeName = "IdlePlusUpdateNotice";
		private const float CheckEvery = 3600f; // seconds
		private const string Orange = "#FDCB6E";

		private static readonly Color PanelColor = new Color(0.10f, 0.12f, 0.16f, 0.98f);
		private static readonly Color Green = new Color(0.13f, 0.50f, 0.40f, 1f);
		private static readonly Color Grey = new Color(0.25f, 0.28f, 0.33f, 1f);

		private static bool _checked;
		private static bool _busy;
		private static UpdateInfo _available;   // a newer version exists
		private static string _installed = "";  // a newer version is installed, waiting for a restart

		private static GameObject _root;
		private static TextMeshProUGUI _status, _closeLabel;
		private static GameObject _updateButton, _skipButton, _restartButton;

		private static float _nextIndicatorTick;
		private static float _nextCheck;
		private static bool _checking;
		private static string _skipped = "";
		private static GameObject _notice;
		private static TextMeshProUGUI _noticeLabel;
		private static TextMeshProUGUI _versionText;
		private static GameObject _tabMark;
		private static string _shownVersionText;

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus");
		// Where the mod's file actually is. Most people have it in plugins/IdlePlus, but it also
		// works straight in the plugins folder or in a folder with another name, and the update
		// has to replace that file, wherever it is.
		private static string _dllPath;
		private static string DllPath {
			get {
				if (_dllPath != null) return _dllPath;
				var standard = Path.Combine(Folder, "IdlePlus.dll");
				try {
					// The file this running mod was loaded from.
					var loaded = typeof(global::IdlePlus.IdlePlus).Assembly.Location;
					if (!string.IsNullOrEmpty(loaded) && File.Exists(loaded)) return _dllPath = loaded;
				} catch { /* fall through */ }
				if (File.Exists(standard)) return _dllPath = standard;
				try {
					var found = Directory.GetFiles(BepInEx.Paths.PluginPath, "IdlePlus.dll", SearchOption.AllDirectories);
					if (found.Length > 0) return _dllPath = found[0];
				} catch { /* fall through */ }
				return standard;
			}
		}
		private static string SkipFile => Path.Combine(Folder, "update-skip.txt");
		private static string InstalledFile => Path.Combine(Folder, "update-installed.txt");
		private static string NotesFile => Path.Combine(Folder, "update-notes.txt");

		private static string Current => IdlePlus.ModVersion;

		/// <summary>Called when the main menu is shown. Only the first call does anything.</summary>
		public static void CheckOnce() {
			if (_checked) return;
			_checked = true;
			_nextCheck = Time.unscaledTime + CheckEvery;
			try {
				UpdateCore.CleanUp(DllPath);
				try {
					var plugins = Path.GetFullPath(BepInEx.Paths.PluginPath);
					var where = Path.GetFullPath(DllPath);
					IdleLog.Info("Idle Plus is installed at plugins" +
					             (where.StartsWith(plugins, StringComparison.OrdinalIgnoreCase) ? where.Substring(plugins.Length) : " (elsewhere)") +
					             (File.Exists(where) ? "" : " (file not found)"));
				} catch { /* only a note for the log */ }

				var installed = (SharedFiles.ReadAllText(InstalledFile) ?? "").Trim();
				if (installed.Length > 0 && !UpdateCore.IsNewer(installed, Current)) {
					// We are running what an earlier update installed.
					ShowUpdated();
					try { File.Delete(InstalledFile); } catch { /* another window may be doing the same */ }
					try { File.Delete(NotesFile); } catch { /* same */ }
					installed = "";
				}
				_installed = installed;

				if (!ModSettings.Features.CheckForUpdates.Value) return;
				var skipped = (SharedFiles.ReadAllText(SkipFile) ?? "").Trim();
				_skipped = skipped;

				Task.Run(async () => {
					try {
						var info = await UpdateCore.FindNewer(Current).ConfigureAwait(false);
						if (info == null) return; // Up to date: stay silent.
						MainThread.Post(() => {
							_available = info;
							IdleLog.Info($"Idle Plus {info.Version} is available (this is {Current}).");
							// A skipped version still shows in the settings, it just doesn't pop up.
							if (info.Version != skipped) ShowAvailable();
						});
					} catch (Exception e) {
						// No internet, GitHub down...: not worth bothering the player.
						IdleLog.Info("Couldn't check for an Idle Plus update: " + (e.InnerException?.Message ?? e.Message));
					}
				});
			} catch (Exception e) {
				IdleLog.Error("The update check failed.", e);
			}
		}

		#region The three windows

		// "A new version is available."
		private static void ShowAvailable() {
			try {
				if (_available == null) return;
				RefreshInstalled();
				Build("Idle Plus update available",
					$"Version {_available.Version} is available. You have {Current}.",
					_available.Notes,
					"Update now downloads it from the mod's GitHub page and installs it.\nIt is used the next time the game starts.");
				if (IsInstalled(_available.Version)) Finished($"Idle Plus {_available.Version} is already installed. Restart the game to use it.");
				_root.SetActive(true);
			} catch (Exception e) {
				IdleLog.Error("Couldn't show the update window.", e);
			}
		}

		// "The update worked", after the restart.
		private static void ShowUpdated() {
			try {
				var text = SharedFiles.ReadAllText(NotesFile);
				if (string.IsNullOrEmpty(text)) return;
				var newline = text.IndexOf('\n');
				var version = (newline < 0 ? text : text.Substring(0, newline)).Trim();
				if (version != Current) return;
				var notes = newline < 0 ? "" : text.Substring(newline + 1).Trim();

				Build("Idle Plus was updated", $"You are now using version {Current}.", notes, "");
				_updateButton.SetActive(false);
				_skipButton.SetActive(false);
				_closeLabel.text = "Close";
				_root.SetActive(true);
				IdleLog.Info($"Idle Plus was updated to {Current}.");
			} catch (Exception e) {
				IdleLog.Error("Couldn't show the update notes.", e);
			}
		}

		private static void Hide() {
			if (_root != null) _root.SetActive(false);
		}

		// The installed-by-another-window note may have changed since we looked.
		private static void RefreshInstalled() {
			var installed = (SharedFiles.ReadAllText(InstalledFile) ?? "").Trim();
			if (installed.Length > 0 && UpdateCore.IsNewer(installed, Current)) _installed = installed;
		}

		private static bool IsInstalled(string version) =>
			_installed.Length > 0 && !UpdateCore.IsNewer(version, _installed);

		#endregion

		#region Buttons

		private static void OnUpdate() {
			if (_busy || _available == null) return;
			var info = _available;

			// Another game window may have installed it since this one asked.
			RefreshInstalled();
			if (IsInstalled(info.Version)) {
				Finished($"Idle Plus {info.Version} is already installed. Restart the game to use it.");
				return;
			}

			_busy = true;
			_status.text = "Downloading...";
			_updateButton.SetActive(false);
			_skipButton.SetActive(false);

			Task.Run(async () => {
				try {
					var dll = await UpdateCore.Download(info).ConfigureAwait(false);
					UpdateCore.Install(dll, DllPath);
					try {
						// For other game windows, and for the "what changed" window after the restart.
						SharedFiles.WriteAllText(InstalledFile, info.Version);
						SharedFiles.WriteAllText(NotesFile, info.Version + "\n" + (info.Notes ?? ""));
					} catch { /* only notes */ }
					IdleLog.Info($"Idle Plus {info.Version} installed, it will be used the next time the game starts.");
					MainThread.Post(() => {
						_installed = info.Version;
						Finished($"Idle Plus {info.Version} is installed. Restart the game to use it.\n" +
						         "If you have other game windows open, restart those too.");
					});
				} catch (Exception e) {
					var reason = e.InnerException?.Message ?? e.Message;
					IdleLog.Error("Couldn't install the Idle Plus update.", e);
					MainThread.Post(() => {
						_busy = false;
						_status.text = "<color=#FF7675>The update couldn't be installed: " + reason +
						               "</color>\nNothing was changed. You can try again or download it from GitHub.";
						_updateButton.SetActive(true);
					});
				}
			});
		}

		private static void OnSkip() {
			if (_busy || _available == null) return;
			_skipped = _available.Version;
			try { SharedFiles.WriteAllText(SkipFile, _available.Version); }
			catch (Exception e) { IdleLog.Warn("Couldn't remember the skipped version: " + e.Message); }
			Hide();
		}

		// Installed: all that is left is restarting.
		private static void Finished(string message) {
			_busy = false;
			_status.text = message;
			_updateButton.SetActive(false);
			_skipButton.SetActive(false);
			_restartButton.SetActive(true);
			_closeLabel.text = "Later";
		}

		/// <summary>
		/// Close this game window and start the game again, the same way this
		/// window was started. Only this window: other windows are left alone.
		/// </summary>
		private static void OnRestart() {
			try {
				var exe = Process.GetCurrentProcess().MainModule.FileName;
				var args = new StringBuilder();
				var all = Environment.GetCommandLineArgs();
				for (var i = 1; i < all.Length; i++) {
					// Only pass on plain arguments, nothing that could break out of the quotes below.
					if (all[i].IndexOfAny(new[] { '"', '&', '|', '<', '>', '^', '%' }) >= 0) continue;
					args.Append(" \"").Append(all[i]).Append('"');
				}
				if (exe.IndexOfAny(new[] { '"', '&', '|', '<', '>', '^', '%' }) >= 0)
					throw new InvalidOperationException("The game is installed in a folder this can't restart from.");

				// Wait a few seconds so this window is gone before the new one starts.
				var start = new ProcessStartInfo("cmd.exe",
					"/c ping -n 4 127.0.0.1 >nul & start \"\" \"" + exe + "\"" + args) {
					UseShellExecute = false,
					CreateNoWindow = true,
					WorkingDirectory = Path.GetDirectoryName(exe) ?? ""
				};
				// Without this the restarted game would come up without the mod loader.
				global::IdlePlus.Tabs.Win32.ForFreshGame(start);
				Process.Start(start);
				IdleLog.Info("Restarting the game to use the updated Idle Plus.");
				Application.Quit();
			} catch (Exception e) {
				IdleLog.Error("Couldn't restart the game.", e);
				if (_status != null) _status.text = "The game couldn't be restarted automatically. Please close and start it yourself.";
			}
		}

		#endregion

		#region Shown in the settings

		/// <summary>Called every frame, does its work a few times a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextIndicatorTick) return;
			_nextIndicatorTick = Time.unscaledTime + 0.3f;
			if (_checked && Time.unscaledTime >= _nextCheck) CheckAgain();
			if (_available == null && _installed.Length == 0) return;
			try { UpdateIndicators(); }
			catch { /* the settings window isn't there in this scene, try again later */ }
			try { UpdateNotice(); }
			catch { /* not in the game yet, try again later */ }
		}

		// While the game stays open, look again every hour. A new version found
		// this way doesn't pop up in the middle of playing: it shows as a small
		// notice next to the game's logo, which opens the update window.
		private static void CheckAgain() {
			_nextCheck = Time.unscaledTime + CheckEvery;
			if (_checking || _busy || !ModSettings.Features.CheckForUpdates.Value) return;
			try { RefreshInstalled(); } catch { /* another window's note, not essential */ }
			_checking = true;
			Task.Run(async () => {
				UpdateInfo info = null;
				try { info = await UpdateCore.FindNewer(Current).ConfigureAwait(false); }
				catch (Exception e) {
					IdleLog.Info("Couldn't check for an Idle Plus update: " + (e.InnerException?.Message ?? e.Message));
				}
				MainThread.Post(() => {
					_checking = false;
					if (info == null) return;
					if (_available == null || _available.Version != info.Version)
						IdleLog.Info($"Idle Plus {info.Version} is available (this is {Current}).");
					_available = info;
				});
			});
		}

		// The small notice in the game's header, to the right of the logo.
		private static void UpdateNotice() {
			if (_notice == null) {
				var logo = GameObject.Find(LogoPath);
				if (logo == null) return; // the main menu, or a screen without the header
				var old = logo.transform.Find(NoticeName);
				if (old != null) UnityEngine.Object.Destroy(old.gameObject);

				var rect = new GameObject(NoticeName).AddComponent<RectTransform>();
				rect.SetParent(logo.transform, false);
				// Hangs off the logo's right edge, so it follows wherever the game puts the logo.
				rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
				rect.pivot = new Vector2(0f, 0.5f);
				rect.anchoredPosition = new Vector2(14f, 0f);
				rect.sizeDelta = new Vector2(210f, 34f);
				var image = rect.gameObject.AddComponent<Image>();
				image.color = new Color(0.72f, 0.48f, 0.10f, 1f);
				var button = rect.gameObject.AddComponent<Button>();
				button.targetGraphic = image;
				button.onClick.AddListener((UnityAction)(() => {
					try { if (_available != null) ShowAvailable(); }
					catch (Exception e) { IdleLog.Error("Couldn't open the update window.", e); }
				}));
				_noticeLabel = CraftCalculatorPopup.Text("Label", rect, "", 16, TextAlignmentOptions.Center);
				_noticeLabel.rectTransform.anchorMin = Vector2.zero;
				_noticeLabel.rectTransform.anchorMax = Vector2.one;
				_noticeLabel.rectTransform.offsetMin = _noticeLabel.rectTransform.offsetMax = Vector2.zero;
				_noticeLabel.enableWordWrapping = false;
				_noticeLabel.enableAutoSizing = true;
				_noticeLabel.fontSizeMin = 10;
				_noticeLabel.fontSizeMax = 16;
				_notice = rect.gameObject;
			}

			var newest = _available != null ? _available.Version : _installed;
			// A version the player chose to skip doesn't nag here either (it still shows in the settings).
			if (!IsInstalled(newest) && newest == _skipped) {
				if (_notice.activeSelf) _notice.SetActive(false);
				return;
			}
			var wanted = IsInstalled(newest) ? "Idle Plus " + newest + ": restart to use" : "Idle Plus " + newest + " available";
			if (_noticeLabel != null && _noticeLabel.text != wanted) _noticeLabel.text = wanted;
			// Only something to click when there is an update to show.
			var clickable = _available != null;
			var graphic = _notice.GetComponent<Image>();
			if (graphic != null && graphic.raycastTarget != clickable) graphic.raycastTarget = clickable;
			if (!_notice.activeSelf) _notice.SetActive(true);
		}

		private static void UpdateIndicators() {
			if (_versionText == null || _tabMark == null) {
				var popup = GameObject.Find(SettingsPopupPath);
				if (popup == null) return; // closed, or not in this scene
				var root = popup.transform;

				if (_versionText == null) {
					var text = root.Find("IdlePlusText");
					_versionText = text != null ? text.GetComponent<TextMeshProUGUI>() : null;
					if (_versionText != null) {
						_shownVersionText = null;
						_versionText.richText = true;
						_versionText.raycastTarget = true;
						// Clicking the version opens the update window again.
						var button = _versionText.gameObject.GetComponent<Button>();
						if (button == null) button = _versionText.gameObject.AddComponent<Button>();
						button.onClick = new Button.ButtonClickedEvent();
						button.onClick.AddListener((UnityAction)(() => {
							try { if (_available != null) ShowAvailable(); }
							catch (Exception e) { IdleLog.Error("Couldn't open the update window.", e); }
						}));
					}
				}

				if (_tabMark == null) {
					var tab = root.Find("NavigationButtons/IdlePlusTab");
					if (tab != null) {
						var existing = tab.Find(MarkName);
						if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);
						var mark = CraftCalculatorPopup.Text(MarkName, tab, "<color=" + Orange + ">!</color>", 30, TextAlignmentOptions.Center);
						mark.fontStyle = FontStyles.Bold;
						mark.richText = true;
						var rect = mark.rectTransform;
						rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0.5f);
						rect.anchoredPosition = new Vector2(-8f, 0f);
						rect.sizeDelta = new Vector2(28f, 36f);
						_tabMark = mark.gameObject;
					}
				}
			}

			if (_versionText != null) {
				string wanted;
				var newest = _available != null ? _available.Version : _installed;
				if (IsInstalled(newest))
					wanted = $"Idle Plus: v{Current}\n<color={Orange}>v{newest} installed, restart to use it</color>";
				else
					wanted = $"Idle Plus: v{Current}\n<color={Orange}>v{newest} available, click to update</color>";
				if (wanted != _shownVersionText || _versionText.text != wanted) {
					_shownVersionText = wanted;
					_versionText.text = wanted;
				}
			}
		}

		#endregion

		#region Window

		private static void Build(string title, string subtitle, string notes, string status) {
			if (_root != null) UnityEngine.Object.Destroy(_root);

			// At the main menu the mod hasn't picked up the game's font yet.
			if (CraftCalculatorPopup.Font == null) {
				var any = UnityEngine.Object.FindObjectOfType<TextMeshProUGUI>();
				if (any != null) CraftCalculatorPopup.Font = any.font;
			}

			_root = new GameObject("IdlePlusUpdate");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			UnityEngine.Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = Rect("Dim", _root.transform);
			dim.anchorMin = Vector2.zero;
			dim.anchorMax = Vector2.one;
			dim.offsetMin = dim.offsetMax = Vector2.zero;
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.6f);

			var panel = Rect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(820, 600);
			panel.gameObject.AddComponent<Image>().color = PanelColor;

			var titleText = CraftCalculatorPopup.Text("Title", panel, title, 30, TextAlignmentOptions.Left);
			Place(titleText.rectTransform, 28, -20, 764, 44);
			titleText.fontStyle = FontStyles.Bold;

			var versions = CraftCalculatorPopup.Text("Versions", panel, subtitle, 21, TextAlignmentOptions.Left);
			Place(versions.rectTransform, 28, -70, 764, 30);

			var notesText = CraftCalculatorPopup.Text("Notes", panel,
				string.IsNullOrEmpty(notes) ? "" : "What's new:\n" + notes, 18, TextAlignmentOptions.TopLeft);
			Place(notesText.rectTransform, 28, -112, 764, 300);
			notesText.enableWordWrapping = true;
			notesText.overflowMode = TextOverflowModes.Ellipsis;
			notesText.enableAutoSizing = true;
			notesText.fontSizeMin = 13;
			notesText.fontSizeMax = 18;
			notesText.richText = false;

			_status = CraftCalculatorPopup.Text("Status", panel, status, 17, TextAlignmentOptions.TopLeft);
			Place(_status.rectTransform, 28, -424, 764, 84);
			_status.enableWordWrapping = true;

			// Update now and Restart game share the first place: only one shows at a time.
			_updateButton = MakeButton("Update", panel, "Update now", Green, OnUpdate, out _).gameObject;
			Place(_updateButton.GetComponent<RectTransform>(), 28, -524, 240, 52);
			_restartButton = MakeButton("Restart", panel, "Restart game", Green, OnRestart, out _).gameObject;
			Place(_restartButton.GetComponent<RectTransform>(), 28, -524, 240, 52);
			_restartButton.SetActive(false);
			var close = MakeButton("Later", panel, "Later", Grey, Hide, out _closeLabel);
			Place(close, 290, -524, 240, 52);
			_skipButton = MakeButton("Skip", panel, "Skip this version", Grey, OnSkip, out _).gameObject;
			Place(_skipButton.GetComponent<RectTransform>(), 552, -524, 240, 52);
		}

		private static RectTransform Rect(string name, Transform parent) {
			var rect = new GameObject(name).AddComponent<RectTransform>();
			rect.SetParent(parent, false);
			return rect;
		}

		private static void Place(RectTransform rect, float x, float y, float width, float height) {
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = new Vector2(x, y);
			rect.sizeDelta = new Vector2(width, height);
		}

		private static RectTransform MakeButton(string name, Transform parent, string label, Color color, Action onClick,
			out TextMeshProUGUI text) {
			var rect = Rect(name, parent);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener((UnityAction)(() => {
				try { onClick(); }
				catch (Exception e) { IdleLog.Error($"Update window button '{name}' failed.", e); }
			}));
			text = CraftCalculatorPopup.Text("Label", rect, label, 19, TextAlignmentOptions.Center);
			text.rectTransform.anchorMin = Vector2.zero;
			text.rectTransform.anchorMax = Vector2.one;
			text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
			return rect;
		}

		#endregion
	}
}
