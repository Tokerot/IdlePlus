using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Databases;
using GameContent;
using HarmonyLib;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Player;
using Popups;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using TaskType = IdleMMOServer.Scripts.Shared.Tasks.TaskType;

namespace IdlePlus.Records {

	/// <summary>
	/// For players with premium only: a small "i" on each skilling task that
	/// shows where that task's speed, experience and item boosts come from,
	/// without having to start it. The game only works these out for the task
	/// being run, so the mod remembers what the game's own task stats said the
	/// last time each task ran, per character, and shows that. A task never run
	/// shows the latest figures from another task of the same skill, marked as
	/// such. Nothing is asked of the server.
	/// </summary>
	[HarmonyPatch]
	public static class TaskBoosts {

		private class Record { public int Type, Id; public string Skill; public DateTime At; public List<string> Lines = new List<string>(); }

		private const string ButtonName = "IdlePlusBoostInfo";
		private static readonly Dictionary<long, Record> Records = new Dictionary<long, Record>();
		private static readonly Regex Sprite = new Regex("<sprite[^>]*>", RegexOptions.Compiled);
		private static string _for;
		private static int _pendingType = -1, _pendingId, _pendingFrame, _tries;
		private static float _nextButtons;
		private static bool _told, _dirty;

		private static GameObject _root;
		private static TextMeshProUGUI _title, _text;

		private static long Key(int type, int id) => ((long)type << 32) | (uint)id;

		private static bool Premium() {
			try {
				var purchases = PlayerRealMoneyPurchases.Instance;
				return purchases != null && purchases.IsPremium;
			} catch { return false; }
		}

		private static void Once(string what, Exception e) {
			if (_told) return;
			_told = true;
			IdleLog.Error("Task boosts: " + what, e);
		}

		// The game has just been told the boosts of the task now running.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(TaskManager), nameof(TaskManager.SetActiveTaskModifiers))]
		private static void PostfixModifiers(global::Network.TaskModifiersMessage __0) {
			if (__0 == null) return;
			_pendingType = __0.TaskType; _pendingId = __0.TaskId; _pendingFrame = Time.frameCount; _tries = 0;
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				var data = PlayerData.Instance;
				var name = data != null ? data.Username : null;
				if (string.IsNullOrEmpty(name)) { if (_root != null && _root.activeSelf) _root.SetActive(false); return; }
				if (name != _for) Load(name);
				if (_root != null && _root.activeSelf && Input.GetKeyDown(KeyCode.Escape)) _root.SetActive(false);
				if (_pendingType >= 0 && Time.frameCount - _pendingFrame > 30) Capture();
				if (Time.unscaledTime >= _nextButtons) { _nextButtons = Time.unscaledTime + 2f; Buttons(); }
			} catch (Exception e) { Once("failed.", e); }
		}

		private static JobTask TaskOf(int type, int id) {
			var tasks = TaskDatabase.Tasks;
			if (tasks == null) return null;
			foreach (var byType in tasks) {
				if ((int)byType.Key != type || byType.Value == null) continue;
				foreach (var pair in byType.Value) if (pair.Value != null && pair.Value.TaskId == id) return pair.Value;
			}
			return null;
		}

		private static string Plain(string text) =>
			string.IsNullOrEmpty(text) ? "" : Sprite.Replace(text, "").Replace("\r", "").Replace("\t", " ").Trim();

		// Reads the game's own breakdown of the running task and keeps its lines.
		private static void Capture() {
			var type = _pendingType; var id = _pendingId;
			if (!Premium() || !ModSettings.Features.BoostInfo.Value) { _pendingType = -1; return; }
			var task = TaskOf(type, id);
			if (task == null || type == (int)TaskType.Combat) { _pendingType = -1; return; }
			TaskBreakdown breakdown = null;
			try { breakdown = TaskBreakdown.TryCreate(task, (TaskType)type); } catch (Exception e) { Once("the game's breakdown could not be read.", e); }
			if (breakdown == null) {
				// Not ready yet: look again shortly, a few times.
				if (++_tries > 6) _pendingType = -1; else _pendingFrame = Time.frameCount + 30;
				return;
			}
			_pendingType = -1;
			var record = new Record { Type = type, Id = id, Skill = task.Skill.ToString(), At = DateTime.UtcNow };
			Stat(record.Lines, breakdown.Completions);
			Stat(record.Lines, breakdown.Experience);
			Stat(record.Lines, breakdown.Items);
			Sources(record.Lines, "Extra loot", breakdown.LootSources);
			Sources(record.Lines, "Costs", breakdown.CostSources);
			if (record.Lines.Count == 0) return;
			Records[Key(type, id)] = record;
			_dirty = true;
			Save();
		}

		private static void Stat(List<string> lines, TaskStat stat) {
			if (stat == null) return;
			Sources(lines, Plain(stat.Header), stat.Sources);
		}

		private static void Sources(List<string> lines, string header, Il2CppSystem.Collections.Generic.List<TaskStatSource> sources) {
			if ((string.IsNullOrEmpty(header) || header.IndexOf(':') < 0) && (sources == null || sources.Count == 0)) return;
			lines.Add("H\t" + header.Replace("\n", "  "));
			for (var i = 0; sources != null && i < sources.Count; i++) {
				var source = sources[i];
				if (source == null) continue;
				lines.Add("S\t" + Plain(source.ChipText).Replace("\n", " ") + "\t" + Plain(source.Tooltip).Replace("\n", "\\n"));
			}
		}

		#region The "i" on task cards

		private static void Buttons() {
			var on = ModSettings.Features.BoostInfo.Value && Premium();
			var cards = Object.FindObjectsOfType<UITask>();
			if (cards == null) return;
			foreach (var card in cards) {
				if (card == null || card.Task == null) continue;
				if (card.TaskType == TaskType.Combat || card.TryCast<UITaskCombat>() != null || card.TryCast<UITaskExterminating>() != null) continue;
				var found = card.transform.Find(ButtonName);
				// Directly under the craft calculator's button where a card has one, in its place otherwise.
				var calculator = card.transform.Find("IdlePlusCraftCalculatorButton");
				var at = new Vector2(6, calculator != null && calculator.gameObject.activeSelf ? -44 : -6);
				if (found != null) {
					if (found.gameObject.activeSelf != on) found.gameObject.SetActive(on);
					var placed = found.GetComponent<RectTransform>();
					if (placed != null && placed.anchoredPosition != at) placed.anchoredPosition = at;
					continue;
				}
				if (!on) continue;
				var shown = card;
				var button = LoadoutWindow.MakeButton(ButtonName, card.transform, "i", () => Show(shown));
				button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, 1);
				button.anchoredPosition = at;
				button.sizeDelta = new Vector2(34, 34);
				button.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
				var image = button.GetComponent<Image>();
				if (image != null) image.color = new Color(0.12f, 0.14f, 0.19f, 0.92f);
				var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
				if (label != null) { label.fontSize = 22; label.fontStyle = FontStyles.Bold | FontStyles.Italic; label.color = new Color(1f, 0.82f, 0.38f, 1f); }
			}
		}

		#endregion

		#region The window

		private static void Show(UITask card) {
			try {
				if (card == null || card.Task == null || !Premium()) return;
				if (_root == null) Build();
				var task = card.Task;
				var type = (int)card.TaskType;
				var name = GearAdvisor.EnemyName(task);
				_title.text = "Boosts - " + name;
				var text = new StringBuilder();
				Record record;
				// What the card itself says, which the game works out for every task: time and experience
				// for one action, with the player's boosts in them.
				try {
					var info = card._infoText != null ? Sprite.Replace(card._infoText.text ?? "", "") : "";
					var found = CardFigure.Matches(Regex.Replace(info, "<[^>]+>", ""));
					if (found.Count >= 2 &&
					    double.TryParse(found[0].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var each) &&
					    double.TryParse(found[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0) {
						var hourly = 3600.0 / seconds;
						text.Append("<b><color=#FFD060>From the task card</color></b>\n  ")
							.Append(seconds.ToString("0.#", CultureInfo.InvariantCulture)).Append(" seconds each: <b>").Append(hourly.ToString("N0", CultureInfo.InvariantCulture))
							.Append("</b> completions per hour\n  ").Append(each.ToString("0.#", CultureInfo.InvariantCulture)).Append(" XP each: <b>")
							.Append((each * hourly).ToString("N0", CultureInfo.InvariantCulture)).Append("</b> XP per hour\n\n");
					}
				} catch { /* the card's line is in a form the mod does not know */ }
				if (Records.TryGetValue(Key(type, task.TaskId), out record)) {
					text.Append("<color=#9AA3B2>As the game's task stats showed when you last ran this, ").Append(Ago(record.At)).Append(".</color>\n\n");
				} else {
					// Never run: the latest from the same skill is the nearest thing.
					var skill = task.Skill.ToString();
					foreach (var other in Records.Values)
						if (other.Skill == skill && (record == null || other.At > record.At)) record = other;
					if (record != null) {
						var from = TaskOf(record.Type, record.Id);
						var worked = from != null ? Scaled(record, from, task) : null;
						if (worked != null) {
							record = worked;
							text.Append("<color=#FFD060>Worked out for this task from ").Append(GearAdvisor.EnemyName(from))
								.Append(" (same skill, run ").Append(Ago(record.At))
								.Append("): the same boosts, on this task's own base time, experience and amount. A boost tied to one particular item may differ.</color>\n\n");
						} else
							text.Append("<color=#FFD060>These are from ").Append(from != null ? GearAdvisor.EnemyName(from) : "another task")
								.Append(", the same skill, ").Append(Ago(record.At)).Append(". The base figures of this task differ.</color>\n\n");
					}
				}
				if (record == null)
					text.Append("Nothing is remembered for this skill yet.\n\nThe game only works out a task's boosts while it is running. Run any task of this skill once and its boosts are remembered here from then on.");
				else
					foreach (var line in record.Lines) {
						var parts = line.Split('\t');
						if (parts[0] == "H") text.Append("\n<b><color=#FFD060>").Append(parts.Length > 1 ? parts[1] : "").Append("</color></b>\n");
						else if (parts.Length >= 3) {
							var tip = parts[2].Replace("\\n", "   ");
							text.Append("  ").Append(parts[1]).Append("<pos=11%>").Append(tip).Append('\n');
						}
					}
				_text.text = text.ToString();
				_root.SetActive(true);
			} catch (Exception e) { Once("the window could not be opened.", e); }
		}

		private static readonly Regex Figure = new Regex(@"(?<![#\w.])\d[\d,]*(?:\.\d+)?(?![\w%.])", RegexOptions.Compiled);

		private static string Times(string text, double by) =>
			Figure.Replace(text, match => {
				if (!double.TryParse(match.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return match.Value;
				value *= by;
				return value >= 100 ? value.ToString("N0", CultureInfo.InvariantCulture) : value.ToString("0.#", CultureInfo.InvariantCulture);
			});

		// The boosts of a skill are percentages, so what one task of the skill showed carries over
		// to another: the same percentages, on the other task's own base time, experience and amount.
		private static Record Scaled(Record record, JobTask from, JobTask to) {
			try {
				if (from.BaseTime <= 0 || to.BaseTime <= 0) return null;
				double actions = from.BaseTime / to.BaseTime;
				double experience = actions * (from.ExpReward > 0 && to.ExpReward > 0 ? to.ExpReward / from.ExpReward : 1);
				double items = actions * (from.ItemAmount > 0 && to.ItemAmount > 0 ? (double)to.ItemAmount / from.ItemAmount : 1);
				var made = new Record { Type = record.Type, Id = record.Id, Skill = record.Skill, At = record.At };
				var by = actions;
				var loot = false;
				foreach (var line in record.Lines) {
					var parts = line.Split('\t');
					if (parts[0] == "H") {
						var header = parts.Length > 1 ? parts[1] : "";
						by = header.StartsWith("Experience", StringComparison.OrdinalIgnoreCase) ? experience
							: header.StartsWith("Items", StringComparison.OrdinalIgnoreCase) ? items : actions;
						loot = header.IndexOf(':') < 0;
						made.Lines.Add("H\t" + Times(header, by));
					} else if (parts.Length >= 3) {
						// Percentages stay; what each is worth per hour, on the tip's last line, moves with the task.
						var tip = parts[2];
						var cut = tip.LastIndexOf("\\n", StringComparison.Ordinal);
						tip = cut >= 0 ? tip.Substring(0, cut) + Times(tip.Substring(cut), by) : tip;
						made.Lines.Add("S\t" + (loot ? Times(parts[1], by) : parts[1]) + "\t" + tip);
					}
				}
				return made;
			} catch { return null; }
		}

		private static readonly Regex CardFigure = new Regex(@"\d[\d,]*(?:\.\d+)?", RegexOptions.Compiled);

		private static string Ago(DateTime at) {
			var span = DateTime.UtcNow - at;
			if (span.TotalMinutes < 2) return "just now";
			if (span.TotalHours < 1) return (int)span.TotalMinutes + " minutes ago";
			if (span.TotalDays < 1) return (int)span.TotalHours + " hours ago";
			return (int)span.TotalDays + " days ago";
		}

		private static void Build() {
			_root = new GameObject("IdlePlusTaskBoosts");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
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
			dimButton.onClick.AddListener((UnityAction)(() => _root.SetActive(false)));

			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(900, 860);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);
			// Clicks on the window itself must not fall through to the dim behind it.
			panel.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			_title = CraftCalculatorPopup.Text("Title", header, "Boosts", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_title.rectTransform, 20, 0, 70, 0);
			_title.fontStyle = FontStyles.Bold;
			_title.enableWordWrapping = false;
			_title.overflowMode = TextOverflowModes.Ellipsis;
			var close = LoadoutWindow.MakeButton("Close", header, "X", () => _root.SetActive(false));
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);

			_text = CraftCalculatorPopup.Text("Text", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.Stretch(_text.rectTransform, 24, 20, 24, 70);
			_text.richText = true;
			_text.enableWordWrapping = true;
			_text.overflowMode = TextOverflowModes.Truncate;
			_text.raycastTarget = false;
		}

		#endregion

		#region File

		private static string FileFor(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "boosts-" + safe + ".txt");
		}

		private static void Load(string name) {
			_for = name;
			Records.Clear();
			try {
				var file = FileFor(name);
				if (!File.Exists(file)) return;
				Record record = null;
				foreach (var line in File.ReadAllLines(file)) {
					if (line.StartsWith("T\t")) {
						var parts = line.Split('\t');
						if (parts.Length < 5 || !int.TryParse(parts[1], out var type) || !int.TryParse(parts[2], out var id)) { record = null; continue; }
						DateTime.TryParse(parts[3], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at);
						record = new Record { Type = type, Id = id, At = at, Skill = parts[4] };
						Records[Key(type, id)] = record;
					} else if (record != null && line.Length > 2) record.Lines.Add(line);
				}
			} catch (Exception e) { Once("the remembered boosts could not be read.", e); }
		}

		private static void Save() {
			if (_for == null || !_dirty) return;
			_dirty = false;
			try {
				var text = new StringBuilder();
				foreach (var record in Records.Values) {
					text.Append("T\t").Append(record.Type).Append('\t').Append(record.Id).Append('\t')
						.Append(record.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\t').Append(record.Skill).Append('\n');
					foreach (var line in record.Lines) text.Append(line).Append('\n');
				}
				File.WriteAllText(FileFor(_for), text.ToString());
			} catch (Exception e) { Once("the boosts could not be saved.", e); }
		}

		#endregion
	}
}
