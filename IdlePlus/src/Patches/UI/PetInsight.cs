using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Databases;
using IdlePlus.BestInSlot;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Inventory;
using Popups;
using Scripts.Shared.Data.Content.Skills;
using Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Lays out the figures of the game's pet info window as a table, with the
	/// per day and per item rates worked out from them, and shows the chance of
	/// success beside each task in the plundering pet's list.
	/// </summary>
	public static class PetInsight {

		private const string Marker = "\u200B\u200B\u200B";
		private const string ChanceName = "IdlePlusChance";
		private static EquipmentSelectedSkillPetInfo _info;
		private static EquipmentSelectedCombatPetInfo _combat;
		private static bool _loggedText, _loggedChance;
		private static readonly Regex BoldNumber = new Regex(@"<b>\s*(\d[\d.,\u00A0\u202F ]*)\s*</b>");
		private static readonly Regex Bold = new Regex(@"<b>(.*?)</b>");

		public static void Tick() {
			if (!ModSettings.Features.PetInsight.Value) return;
			if (_info == null) {
				foreach (var found in Resources.FindObjectsOfTypeAll<EquipmentSelectedSkillPetInfo>())
					if (found != null && found.gameObject.scene.IsValid()) { _info = found; break; }
			}
			if (_info == null) return;
			Table();
			if (_info.gameObject.activeInHierarchy) Chances();
		}

		private static string Time(double seconds) {
			if (seconds < 60) return seconds.ToString(seconds < 10 ? "0.#" : "0", CultureInfo.InvariantCulture) + "s";
			var whole = (int)Math.Round(seconds);
			return whole / 60 + "m " + (whole % 60 == 0 ? "" : whole % 60 + "s");
		}

		private static string Count(double value) =>
			value >= 100 ? Math.Round(value).ToString("N0", CultureInfo.InvariantCulture) : value.ToString("0.#", CultureInfo.InvariantCulture);

		private const string PictureName = "IdlePlusPetPicture";
		private const float PictureSize = 72f;
		private static Image _picture;
		private static readonly HashSet<string> LoggedTexts = new HashSet<string>();

		private static void Table() {
			var label = OpenLabel();
			var text = label != null ? label.text : null;
			Note(label == null ? "no window" : string.IsNullOrEmpty(text) ? "empty" : text.Contains(Marker) ? "ours"
				: "text " + text.Length + " " + label.name + " panel " + _info.gameObject.activeInHierarchy + ": " + text.Substring(0, Math.Min(text.Length, 500)).Replace("\n", "|"));
			if (string.IsNullOrEmpty(text)) { HidePicture(); return; }
			if (text.Contains(Marker)) { PlacePicture(label); return; }
			HidePicture();
			var skilling = _info.gameObject.activeInHierarchy;
			var entry = skilling ? _info._selectedPetEntry : null;
			var task = entry != null ? entry.ActiveTask : null;

			// The pet info window is the one that speaks of the share of the experience, in bold, with a percent sign.
			text = text.Replace("<br>", "\n");
			var numbers = BoldNumber.Matches(text);
			if (!text.Contains("%") || !text.Contains("<b>")) return;
			double Parse(Match match) {
				var digits = new StringBuilder();
				var raw = match.Groups[1].Value.Trim();
				// A point or comma followed by one or two digits at the end is a decimal mark.
				var mark = Math.Max(raw.LastIndexOf('.'), raw.LastIndexOf(','));
				var decimals = mark >= 0 && raw.Length - mark - 1 <= 2 ? mark : -1;
				for (var i = 0; i < raw.Length; i++) {
					if (char.IsDigit(raw[i])) digits.Append(raw[i]);
					else if (i == decimals) digits.Append('.');
				}
				return digits.Length == 0 ? 0 : double.Parse(digits.ToString(), CultureInfo.InvariantCulture);
			}

			// The paragraph with the last two bold numbers gives the experience and the completions an hour.
			var rows = new List<KeyValuePair<string, string>>();
			string before = text.Trim(), after = "";
			// The last pair of bold numbers that share a paragraph.
			var pair = -1;
			for (var i = numbers.Count - 1; i >= 1 && pair < 0; i--)
				if (text.IndexOf("\n\n", numbers[i - 1].Index, numbers[i].Index - numbers[i - 1].Index, StringComparison.Ordinal) < 0) pair = i;
			if (task != null && pair >= 1) {
				var experience = Parse(numbers[pair - 1]);
				var completions = Parse(numbers[pair]);
				var from = text.LastIndexOf("\n\n", numbers[pair - 1].Index, StringComparison.Ordinal);
				var to = text.IndexOf("\n\n", numbers[pair].Index, StringComparison.Ordinal);
				if (completions > 0 && from >= 0) {
					var paragraph = to >= 0 ? text.Substring(from, to - from) : text.Substring(from);
					before = text.Substring(0, from).Trim();
					after = to >= 0 ? text.Substring(to).Trim() : "";
					var name = Bold.Match(paragraph);
					var taskName = name.Success && !BoldNumber.IsMatch(name.Value) ? name.Groups[1].Value : GearAdvisor.EnemyName(task);
					rows.Add(new KeyValuePair<string, string>("Current task", taskName));
					rows.Add(new KeyValuePair<string, string>("Completion time", Time(3600.0 / completions)));
					rows.Add(new KeyValuePair<string, string>(text.Substring(numbers[pair].Index).Contains("%") && numbers.Count - 1 > pair ? "Attempts per hour" : "Completions per hour", Count(completions)));
					rows.Add(new KeyValuePair<string, string>("EXP per hour", Count(experience)));
					rows.Add(new KeyValuePair<string, string>("EXP per day", Count(experience * 24)));
					if (task.ItemReward > 0 && ItemDatabase.ItemList.TryGetValue(task.ItemReward, out var item) && item != null) {
						var each = Math.Max(1, task.ItemAmount);
						var itemName = GearAdvisor.ItemName(item);
						rows.Add(new KeyValuePair<string, string>(itemName + " per hour", Count(completions * each)));
						rows.Add(new KeyValuePair<string, string>(itemName + " per day", Count(completions * each * 24)));
					}
				}
			}
			var gameChance = numbers.Count > 0 && pair >= 0 && pair < numbers.Count - 1 ? Parse(numbers[numbers.Count - 1]) : -1;
			if (gameChance >= 0 && rows.Count > 0) {
				rows.Add(new KeyValuePair<string, string>("Chance of success", gameChance.ToString("0.#", CultureInfo.InvariantCulture) + "%"));
				rows.Add(new KeyValuePair<string, string>("Successes per hour", Count(Parse(numbers[pair]) * gameChance / 100.0)));
				after = "";
			} else if (task != null && task.BaseSuccessChancePercentage > 0) {
				if (rows.Count == 0) rows.Add(new KeyValuePair<string, string>("Current task", GearAdvisor.EnemyName(task)));
				var chance = Chance(task);
				if (chance >= 0) rows.Add(new KeyValuePair<string, string>("Chance of success", Math.Round(chance) + "%"));
			}

			var built = new StringBuilder();
			if (_combat == null)
				foreach (var found in Resources.FindObjectsOfTypeAll<EquipmentSelectedCombatPetInfo>())
					if (found != null && found.gameObject.scene.IsValid()) { _combat = found; break; }
			var fighting = !skilling && _combat != null && _combat.gameObject.activeInHierarchy;
			if (!skilling && !fighting) return; // not a pet's window
			var nameText = skilling ? _info._nameText : _combat._nameText;
			var levelText = skilling ? _info._levelText : _combat._levelText;
			var icon = skilling ? _info._petIconImage : _combat._petIconImage;
			var petName = nameText != null ? nameText.text : null;
			var level = levelText != null ? levelText.text : null;
			var sprite = icon != null ? icon.sprite : null;
			if (skilling && task == null) rows.Add(new KeyValuePair<string, string>("Current task", "<color=#E0A040>none, the pet is idle</color>"));
			if (fighting && _combat._levelProgressText != null && !string.IsNullOrEmpty(_combat._levelProgressText.text))
				rows.Add(new KeyValuePair<string, string>("Experience", _combat._levelProgressText.text));
			// The game's title stays on top, then the pet, then the game's own lines.
			var first = before.IndexOf("\n\n", StringComparison.Ordinal);
			if (first > 0 && first < 60) { built.Append(before.Substring(0, first)).Append("\n"); before = before.Substring(first).Trim(); }
			// A tall empty line: the picture is laid over it.
			if (sprite != null) built.Append("<size=").Append((int)PictureSize).Append(">\u00A0</size>\n");
			if (!string.IsNullOrEmpty(petName)) built.Append("<size=115%><b>").Append(petName).Append("</b></size>");
			if (!string.IsNullOrEmpty(level)) built.Append("\n<color=#B8B8B8>").Append(level).Append("</color>");
			if (before.Length > 0) built.Append("\n\n").Append(before);
			if (rows.Count > 0) {
				built.Append("\n\n<align=left>");
				foreach (var row in rows)
					built.Append("<pos=12%>").Append(row.Key).Append(":<pos=58%><b>").Append(row.Value).Append("</b>\n");
				built.Append("</align>");
			}
			if (after.Length > 0) built.Append("\n").Append(after);
			built.Append(Marker);
			label.text = built.ToString();

			if (sprite != null) {
				if (_picture != null && _picture.transform.parent != label.transform) { UnityEngine.Object.Destroy(_picture.gameObject); _picture = null; }
				if (_picture == null) {
					var made = new GameObject(PictureName);
					made.transform.SetParent(label.transform, false);
					_picture = made.AddComponent<Image>();
					_picture.raycastTarget = false;
					_picture.preserveAspect = true;
					var rect = made.GetComponent<RectTransform>();
					rect.sizeDelta = new Vector2(PictureSize, PictureSize);
					rect.pivot = new Vector2(0.5f, 0.5f);
				}
				_picture.sprite = sprite;
				_picture.color = icon.color;
			}
		}

		private static string _noted;
		private static int _notes;

		private static void Note(string state) {
			if (_noted == state || _notes > 60) return;
			_noted = state;
			_notes++;
		}

		private static readonly List<GenericPopup> Popups = new List<GenericPopup>();
		private static Transform _holder;
		private static string _foundIn;

		// The text of the pet info window that is open: the game has more than one window it may use.
		private static TextMeshProUGUI OpenLabel() {
			if (Popups.Count == 0) {
				foreach (var found in Resources.FindObjectsOfTypeAll<GenericPopup>())
					if (found != null && found.gameObject.scene.IsValid()) Popups.Add(found);
				if (Popups.Count > 0) _holder = Popups[0].transform.parent;
			}
			foreach (var popup in Popups)
				if (popup != null && popup.gameObject.activeInHierarchy && popup._messageText != null) return Found(popup._messageText, popup.name);
			if (_holder == null) return null;
			for (var i = 0; i < _holder.childCount; i++) {
				var child = _holder.GetChild(i);
				if (!child.gameObject.activeInHierarchy) continue;
				foreach (var text in child.GetComponentsInChildren<TextMeshProUGUI>(false)) {
					if (text == null || text.name == ChanceName || string.IsNullOrEmpty(text.text)) continue;
					if (text.text.Contains(Marker) || (text.text.Contains("<b>") && text.text.Contains("%") && text.text.Length > 120)) return Found(text, child.name);
				}
			}
			return null;
		}

		private static TextMeshProUGUI Found(TextMeshProUGUI text, string where) {
			if (_foundIn != where) { _foundIn = where; IdleLog.Info("Pet info: the window in use is " + where + "."); }
			return text;
		}

		private static void HidePicture() {
			if (_picture != null && _picture.gameObject.activeSelf) _picture.gameObject.SetActive(false);
		}

		// Over the tall empty line, wherever the text put it.
		private static void PlacePicture(TextMeshProUGUI label) {
			if (_picture == null || _picture.transform.parent != label.transform) return;
			var info = label.textInfo;
			if (info == null) return;
			var characters = info.characterInfo;
			var count = Math.Min(info.characterCount, characters != null ? characters.Length : 0);
			for (var i = 0; i < count; i++) {
				var character = characters[i];
				if (character.pointSize < PictureSize - 1) continue;
				var lines = info.lineInfo;
				if (lines == null || character.lineNumber >= lines.Length) break;
				var line = lines[character.lineNumber];
				var rect = label.rectTransform.rect;
				var spot = new Vector3(rect.center.x, (line.ascender + line.descender) / 2f, 0);
				if (!_picture.gameObject.activeSelf) _picture.gameObject.SetActive(true);
				if ((_picture.transform.localPosition - spot).sqrMagnitude > 0.5f) _picture.transform.localPosition = spot;
				return;
			}
			HidePicture();
		}

		private static double Chance(JobTask task) {
			var manager = PetManager.Instance;
			if (manager == null) return -1;
			var value = (double)manager.CalculatePlunderingTaskSuccessChance(task);
			if (!_loggedChance) { _loggedChance = true; IdleLog.Info($"Pet plundering: the game gives {value} as the chance for {task.Name}."); }
			if (value <= 1.0001) value *= 100; // a share of one
			return Math.Max(0, Math.Min(100, value));
		}

		private static Dictionary<string, JobTask> _plunders;

		private static void Chances() {
			var dropdown = _info._taskDropdown;
			if (dropdown == null) return;
			var list = dropdown.transform.Find("Content/Item List/Scroll Area/List");
			if (list == null || !list.gameObject.activeInHierarchy || list.childCount == 0) return;
			if (_info._selectedPetSkill != Skill.Plundering) {
				for (var i = 0; i < list.childCount; i++) {
					var old = list.GetChild(i).Find(ChanceName);
					if (old != null && old.gameObject.activeSelf) old.gameObject.SetActive(false);
				}
				return;
			}
			if (_plunders == null) {
				_plunders = new Dictionary<string, JobTask>(StringComparer.OrdinalIgnoreCase);
				foreach (var byType in TaskDatabase.Tasks) {
					if (byType.Value == null) continue;
					foreach (var pair in byType.Value) {
						var task = pair.Value;
						if (task == null || task.BaseSuccessChancePercentage <= 0 || string.IsNullOrEmpty(task.Name)) continue;
						_plunders[task.Name] = task;
						_plunders[task.Name.Replace('_', ' ')] = task;
						try { var english = GearAdvisor.EnemyName(task); if (!string.IsNullOrEmpty(english)) _plunders[english] = task; } catch { /* next */ }
					}
				}
				IdleLog.Info($"Pet plundering: {_plunders.Count} names of plundering tasks known.");
			}
			for (var i = 0; i < list.childCount; i++) {
				var row = list.GetChild(i);
				var have = row.Find(ChanceName);
				if (have != null && have.gameObject.activeSelf) continue;
				TextMeshProUGUI title = null;
				foreach (var candidate in row.GetComponentsInChildren<TextMeshProUGUI>(true))
					if (candidate != null && candidate.name != ChanceName) { title = candidate; break; }
				if (title == null || string.IsNullOrEmpty(title.text)) continue;
				if (!_plunders.TryGetValue(title.text.Trim(), out var task)) continue;
				var chance = Chance(task);
				if (chance < 0) continue;
				TextMeshProUGUI text;
				if (have != null) { have.gameObject.SetActive(true); text = have.GetComponent<TextMeshProUGUI>(); }
				else {
					var made = UnityEngine.Object.Instantiate(title.gameObject, row, false);
					made.name = ChanceName;
					foreach (var localization in made.GetComponents<global::LocalizationText>()) UnityEngine.Object.DestroyImmediate(localization);
					var layout = made.GetComponent<LayoutElement>();
					if (layout == null) layout = made.AddComponent<LayoutElement>();
					layout.ignoreLayout = true;
					var rect = made.GetComponent<RectTransform>();
					rect.anchorMin = new Vector2(1, 0); rect.anchorMax = new Vector2(1, 1); rect.pivot = new Vector2(1, 0.5f);
					rect.sizeDelta = new Vector2(90, 0);
					rect.anchoredPosition = new Vector2(-14, 0);
					text = made.GetComponent<TextMeshProUGUI>();
					text.alignment = TextAlignmentOptions.MidlineRight;
					text.raycastTarget = false;
				}
				if (text != null) text.text = Math.Round(chance) + "%";
			}
		}
	}
}
