using System;
using System.IO;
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
	/// so. The new version is used the next time the game starts.
	/// </summary>
	public static class Updater {

		private static readonly Color PanelColor = new Color(0.10f, 0.12f, 0.16f, 0.98f);
		private static readonly Color Green = new Color(0.13f, 0.50f, 0.40f, 1f);
		private static readonly Color Grey = new Color(0.25f, 0.28f, 0.33f, 1f);

		private static bool _checked;
		private static bool _busy;
		private static UpdateInfo _info;
		private static GameObject _root;
		private static TextMeshProUGUI _status;
		private static GameObject _updateButton, _laterButton, _skipButton;
		private static TextMeshProUGUI _laterLabel;

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus");
		private static string DllPath => Path.Combine(Folder, "IdlePlus.dll");
		private static string SkipFile => Path.Combine(Folder, "update-skip.txt");
		private static string InstalledFile => Path.Combine(Folder, "update-installed.txt");

		/// <summary>Called when the main menu is shown. Only the first call does anything.</summary>
		public static void CheckOnce() {
			if (_checked) return;
			_checked = true;
			try {
				var current = IdlePlus.ModVersion;

				// Tidy up after an earlier update.
				UpdateCore.CleanUp(DllPath);
				var installed = (SharedFiles.ReadAllText(InstalledFile) ?? "").Trim();
				if (installed.Length > 0 && !UpdateCore.IsNewer(installed, current)) {
					try { File.Delete(InstalledFile); } catch { /* another window may be doing the same */ }
					installed = "";
				}

				if (!ModSettings.Features.CheckForUpdates.Value) return;
				var skipped = (SharedFiles.ReadAllText(SkipFile) ?? "").Trim();

				Task.Run(async () => {
					try {
						var info = await UpdateCore.FindNewer(current).ConfigureAwait(false);
						if (info == null) return; // Up to date: stay silent.
						if (info.Version == skipped) {
							IdleLog.Info($"Idle Plus {info.Version} is available, skipped as asked.");
							return;
						}
						MainThread.Post(() => Show(info, installed));
					} catch (Exception e) {
						// No internet, GitHub down...: not worth bothering the player.
						IdleLog.Info("Couldn't check for an Idle Plus update: " + (e.InnerException?.Message ?? e.Message));
					}
				});
			} catch (Exception e) {
				IdleLog.Error("The update check failed.", e);
			}
		}

		private static void Show(UpdateInfo info, string installedByOtherWindow) {
			try {
				_info = info;
				Build();
				// Another game window may already have installed it.
				if (installedByOtherWindow.Length > 0 && !UpdateCore.IsNewer(info.Version, installedByOtherWindow))
					Finished($"Idle Plus {info.Version} is already installed. Restart the game to use it.");
				_root.SetActive(true);
				IdleLog.Info($"Idle Plus {info.Version} is available (this is {IdlePlus.ModVersion}).");
			} catch (Exception e) {
				IdleLog.Error("Couldn't show the update window.", e);
			}
		}

		private static void Hide() {
			if (_root != null) _root.SetActive(false);
		}

		#region Buttons

		private static void OnUpdate() {
			if (_busy || _info == null) return;

			// Another game window may have installed it since this one asked.
			var installed = (SharedFiles.ReadAllText(InstalledFile) ?? "").Trim();
			if (installed.Length > 0 && !UpdateCore.IsNewer(_info.Version, installed)) {
				Finished($"Idle Plus {_info.Version} is already installed. Restart the game to use it.");
				return;
			}

			_busy = true;
			var info = _info;
			_status.text = "Downloading...";
			_updateButton.SetActive(false);
			_skipButton.SetActive(false);

			Task.Run(async () => {
				try {
					var dll = await UpdateCore.Download(info).ConfigureAwait(false);
					UpdateCore.Install(dll, DllPath);
					try { SharedFiles.WriteAllText(InstalledFile, info.Version); } catch { /* only a note for other windows */ }
					IdleLog.Info($"Idle Plus {info.Version} installed, it will be used the next time the game starts.");
					MainThread.Post(() => Finished(
						$"Idle Plus {info.Version} is installed. Restart the game to use it.\nIf you have other game windows open, restart those too."));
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
			if (_busy || _info == null) return;
			try { SharedFiles.WriteAllText(SkipFile, _info.Version); }
			catch (Exception e) { IdleLog.Warn("Couldn't remember the skipped version: " + e.Message); }
			Hide();
		}

		private static void Finished(string message) {
			_busy = false;
			_status.text = message;
			_updateButton.SetActive(false);
			_skipButton.SetActive(false);
			_laterLabel.text = "Close";
		}

		#endregion

		#region Window

		private static void Build() {
			if (_root != null) UnityEngine.Object.Destroy(_root);

			// At the main menu the mod hasn't picked up the game's font yet.
			if (CraftCalculatorPopup.Font == null) {
				var any = UnityEngine.Object.FindObjectOfType<TextMeshProUGUI>();
				if (any != null) CraftCalculatorPopup.Font = any.font;
			}

			_root = new GameObject("IdlePlusUpdate");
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

			var title = CraftCalculatorPopup.Text("Title", panel, "Idle Plus update available", 30, TextAlignmentOptions.Left);
			Place(title.rectTransform, 28, -20, 764, 44);
			title.fontStyle = FontStyles.Bold;

			var versions = CraftCalculatorPopup.Text("Versions", panel,
				$"Version {_info.Version} is available. You have {IdlePlus.ModVersion}.", 21, TextAlignmentOptions.Left);
			Place(versions.rectTransform, 28, -70, 764, 30);

			var notes = CraftCalculatorPopup.Text("Notes", panel,
				string.IsNullOrEmpty(_info.Notes) ? "" : "What's new:\n" + _info.Notes, 18, TextAlignmentOptions.TopLeft);
			Place(notes.rectTransform, 28, -112, 764, 300);
			notes.enableWordWrapping = true;
			notes.overflowMode = TextOverflowModes.Ellipsis;
			notes.enableAutoSizing = true;
			notes.fontSizeMin = 13;
			notes.fontSizeMax = 18;
			notes.richText = false;

			_status = CraftCalculatorPopup.Text("Status", panel,
				"Update now downloads it from the mod's GitHub page and installs it.\nIt is used the next time the game starts.",
				17, TextAlignmentOptions.TopLeft);
			Place(_status.rectTransform, 28, -424, 764, 84);
			_status.enableWordWrapping = true;

			_updateButton = MakeButton("Update", panel, "Update now", Green, OnUpdate, out _).gameObject;
			Place(_updateButton.GetComponent<RectTransform>(), 28, -524, 240, 52);
			_laterButton = MakeButton("Later", panel, "Later", Grey, Hide, out _laterLabel).gameObject;
			Place(_laterButton.GetComponent<RectTransform>(), 290, -524, 240, 52);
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
