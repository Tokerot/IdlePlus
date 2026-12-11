using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Combat;
using Databases;
using HarmonyLib;
using IdlePlus.Utilities;
using IdlePlus.Webhooks;
using Network;
using Player;
using Tasks;
using UnityEngine;

namespace IdlePlus.Records {

	/// <summary>
	/// Keeps, per character and on this computer only, a history of everything
	/// that dropped in a fight (ordinary enemies, key bosses, Kronos, the Arcane
	/// Tower and its chests) and how many of each enemy were killed. It only
	/// listens to what the game is already told; nothing is asked of the server.
	/// </summary>
	public static class DropLog {

		private class Seen { public int Item, Amount, Frame; public float At; public bool Used; }

		// What the tower handed out, which the fight's tally repeats.
		private static readonly List<Seen> FromTower = new List<Seen>();
		private static bool _inTower;
		private static float _towerQuietAt;

		private static readonly List<Seen> FromManager = new List<Seen>();
		private static readonly List<Seen> FromTracker = new List<Seen>();
		private static readonly Dictionary<int, long> Kills = new Dictionary<int, long>();
		private static readonly List<int> FloorEnemies = new List<int>();
		// For each enemy and item: how many of the enemy had been killed when the item last dropped.
		private static readonly Dictionary<long, long> LastDrop = new Dictionary<long, long>();
		private static long Pair(int taskId, int itemId) => ((long)taskId << 32) | (uint)itemId;
		private static readonly StringBuilder Waiting = new StringBuilder();

		private static string _for, _lastEnemy = "";
		private static int _sessionKills = -1;
		private static bool _killsDirty;
		private static float _next, _saveAt;

		public static void Apply(Harmony harmony) {
			Add(harmony, typeof(CombatLootManager), "AddLoot", nameof(ManagerLoot));
			Add(harmony, typeof(CombatSessionStatsTracker), "AddLoot", nameof(TrackerLoot));
			Add(harmony, typeof(TowerClient), "HandleFloorStarted", nameof(FloorStarted));
			Add(harmony, typeof(TowerClient), "HandleFloorCleared", nameof(FloorCleared));
			Add(harmony, typeof(TowerClient), "HandleBossChest", nameof(BossChest));
			Add(harmony, typeof(TowerClient), "HandleRunEnded", nameof(RunEnded));
		}

		private static void Add(Harmony harmony, Type type, string method, string postfix) {
			try {
				var target = AccessTools.Method(type, method);
				if (target == null) { IdleLog.Warn($"Drop history: the game no longer has {type.Name}.{method}, that part is off."); return; }
				harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(DropLog), postfix)));
			} catch (Exception e) {
				IdleLog.Error($"Drop history: couldn't listen to {type.Name}.{method}, that part is off.", e);
			}
		}

		#region What the game tells us

		// CombatLootManager.AddLoot(itemId, amount, task): our own loot from a fight, with the enemy.
		public static void ManagerLoot(int __0, int __1, JobTask __2) {
			Heard("loot from a fight");
			try {
				FromManager.Add(new Seen { Item = __0, Amount = __1, Frame = Time.frameCount });
				var enemy = __2 != null ? BossDrops.Spaced(__2.Name) : Enemy();
				if (__2 != null && _for != null) {
					Kills.TryGetValue(__2.TaskId, out var killed);
					LastDrop[Pair(__2.TaskId, __0)] = killed;
					if (!_killsDirty) _saveAt = Time.unscaledTime + 20f;
					_killsDirty = true;
				}
				Record(__2 != null && __2.IsBoss ? "boss" : "enemy", enemy, Me(), __0, __1);
			} catch (Exception e) { Once("loot", e); }
		}

		// CombatSessionStatsTracker.AddLoot(itemId, amount): the fight's own tally. Kronos hands out
		// his loot by a way of his own, which only shows up here.
		public static void TrackerLoot(int __0, int __1) {
			Heard("the fight tally");
			try { FromTracker.Add(new Seen { Item = __0, Amount = __1, Frame = Time.frameCount, At = Time.unscaledTime }); }
			catch (Exception e) { Once("tally", e); }
		}

		public static void FloorStarted(TowerFloorStartedMessage __0) {
			Heard("a tower floor starting");
			try {
				FloorEnemies.Clear();
				_inTower = true;
				var enemies = __0 != null ? __0.Enemies : null;
				for (var i = 0; enemies != null && i < enemies.Length; i++)
					if (enemies[i] != null) FloorEnemies.Add(enemies[i].TaskId);
			} catch (Exception e) { Once("floor", e); }
		}

		public static void FloorCleared(TowerFloorClearedMessage __0) {
			Heard("a tower floor cleared");
			try {
				if (__0 == null) return;
				var source = "Arcane Tower floor " + __0.Floor;
				_towerQuietAt = Time.unscaledTime + 5f;
				foreach (var id in FloorEnemies) Killed(id, 1);
				global::IdlePlus.Patches.UI.Tallies.AddKills(FloorEnemies.Count);
				FloorEnemies.Clear();

				var mine = __0.Rewards;
				for (var i = 0; mine != null && i < mine.Length; i++)
					if (mine[i] != null) {
						Record("tower", source, Me(), mine[i].ItemId, mine[i].Amount);
						FromTower.Add(new Seen { Item = mine[i].ItemId, Amount = mine[i].Amount, At = Time.unscaledTime });
					}
				var others = __0.MemberRewards;
				for (var i = 0; others != null && i < others.Length; i++) {
					var reward = others[i];
					if (reward == null || string.Equals(reward.Username, Me(), StringComparison.OrdinalIgnoreCase)) continue;
					Record("tower", source, reward.Username, reward.ItemId, reward.Amount);
				}
			} catch (Exception e) { Once("cleared", e); }
		}

		public static void RunEnded() {
			_inTower = false;
			_towerQuietAt = Time.unscaledTime + 5f;
			FloorEnemies.Clear();
		}

		public static void BossChest(TowerBossChestMessage __0) {
			Heard("a tower chest");
			try {
				if (__0 == null) return;
				var hits = __0.Hits;
				for (var i = 0; hits != null && i < hits.Length; i++) {
					if (hits[i] != null && string.Equals(hits[i].Username, Me(), StringComparison.OrdinalIgnoreCase)) FromTower.Add(new Seen { Item = hits[i].ItemId, Amount = hits[i].Amount, At = Time.unscaledTime });
					if (hits[i] != null) Record("tower-chest", "Arcane Tower chest, floor " + __0.Floor, hits[i].Username, hits[i].ItemId, hits[i].Amount); }
			} catch (Exception e) { Once("chest", e); }
		}

		#endregion

		/// <summary>Called a few times a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _next) return;
			_next = Time.unscaledTime + 0.25f;
			try {
				var name = Me();
				if (string.IsNullOrEmpty(name)) return;
				if (name != _for) Load(name);

				// Loot the fight's tally saw but the usual way didn't bring.
				var frame = Time.frameCount;
				foreach (var seen in FromTracker) {
					// Wait a moment: the tower tells of the same loot in its own way, a little before or after.
					if (Time.unscaledTime - seen.At < 2f) continue;
					seen.Used = true;
					Seen tower = null;
					foreach (var other in FromTower)
						if (!other.Used && other.Item == seen.Item && other.Amount == seen.Amount && Mathf.Abs(other.At - seen.At) <= 6f) { tower = other; break; }
					if (tower != null) { tower.Used = true; continue; }
					Seen match = null;
					foreach (var other in FromManager)
						if (!other.Used && other.Item == seen.Item && other.Amount == seen.Amount && Math.Abs(other.Frame - seen.Frame) <= 2) { match = other; break; }
					if (match != null) { match.Used = true; continue; }
					Record("boss", Enemy(), name, seen.Item, seen.Amount);
				}
				FromTracker.RemoveAll(seen => seen.Used);
				FromManager.RemoveAll(seen => seen.Used || frame - seen.Frame > 600);
				FromTower.RemoveAll(seen => seen.Used || Time.unscaledTime - seen.At > 30f);

				// Kills in an ordinary fight: the game counts them for the fight in progress.
				var state = CombatStateManager.Instance;
				var tracker = state != null ? state.SessionTracker : null;
				if (tracker != null) {
					var now = tracker.EnemiesKilled;
					JobTask task = null;
					if (state.IsInCombat) task = state.ActiveTask;
					if (task != null) _lastEnemy = BossDrops.Spaced(task.Name);
					// In the tower the kills are counted floor by floor, from the tower's own word.
					var tower = _inTower || Time.unscaledTime < _towerQuietAt;
					if (!tower && _sessionKills >= 0 && now > _sessionKills && task != null) Killed(task.TaskId, now - _sessionKills);
					_sessionKills = now;
				}

				if (Waiting.Length > 0) Flush();
				KillLabels();
				if (_killsDirty && Time.unscaledTime > _saveAt) SaveKills();
			} catch (Exception e) { Once("tick", e); }
		}

		#region Shown to the player

		/// <summary>
		/// For an enemy's rare drops (under 2%): how many kills it has been since each last dropped.
		/// Null when there is nothing to say.
		/// </summary>
		public static string DryLines(JobTask task) {
			try {
				if (task == null || _for == null) return null;
				var kills = KillsOf(task.TaskId);
				var loot = task.Loot;
				if (kills <= 0 || loot == null || loot.Length == 0) return null;
				double total = 0;
				foreach (var entry in loot) if (entry != null) total += entry.Weight;
				var scale = total > 100.5 ? 100.0 / total : 1.0;
				var rare = new List<KeyValuePair<double, string>>();
				foreach (var entry in loot) {
					if (entry == null || entry.Weight <= 0) continue;
					var chance = entry.Weight * scale;
					if (chance >= 2) continue;
					var had = LastDrop.TryGetValue(Pair(task.TaskId, entry.ItemId), out var at);
					var since = Math.Max(0, kills - (had ? at : 0));
					rare.Add(new KeyValuePair<double, string>(chance, BossDrops.ItemName(entry.ItemId) + ": " +
						(had ? since.ToString("N0", CultureInfo.InvariantCulture) + " kills since the last one"
						     : "none yet in " + since.ToString("N0", CultureInfo.InvariantCulture) + " kills")));
				}
				if (rare.Count == 0) return null;
				rare.Sort((a, b) => a.Key.CompareTo(b.Key));
				var text = new StringBuilder();
				for (var i = 0; i < rare.Count && i < 3; i++) { if (i > 0) text.Append('\n'); text.Append(rare[i].Value); }
				return text.ToString();
			} catch { return null; }
		}

		private const string LabelName = "IdlePlusKills";
		private static readonly List<Tasks.UITaskCombat> Cards = new List<Tasks.UITaskCombat>();
		private static float _nextCards, _nextLabels;

		// On each enemy's card in the combat list: how many of it this character has killed.
		private static void KillLabels() {
			if (Time.unscaledTime < _nextLabels) return;
			_nextLabels = Time.unscaledTime + 1f;
			if (Time.unscaledTime >= _nextCards) {
				_nextCards = Time.unscaledTime + 4f;
				Cards.Clear();
				foreach (var card in Resources.FindObjectsOfTypeAll<Tasks.UITaskCombat>())
					if (card != null && card.gameObject.scene.IsValid()) Cards.Add(card);
			}
			// The exterminating assignment in hand, if any.
			global::Network.ActiveExterminatingAssignment assignment = null;
			global::Player.PlayerExterminating exterminating = null;
			try {
				var data = global::Player.PlayerData.Instance;
				exterminating = data != null ? data.Exterminating : null;
				assignment = exterminating != null ? exterminating.CurrentAssignment : null;
				if (assignment != null && assignment.KillsRequired <= 0) assignment = null;
			} catch { assignment = null; }
			try { ExpertLabels(assignment); } catch { /* the page keeps its own look */ }
			foreach (var card in Cards) {
				if (card == null || !card.gameObject.activeInHierarchy || card.Task == null) continue;
				var count = KillsOf(card.Task.TaskId);
				var assigned = false;
				try { assigned = assignment != null && exterminating.TaskIsCurrentAssignment(card.Task); } catch { }
				var at = card.transform.Find(LabelName);
				if (count <= 0 && !assigned) { if (at != null && at.gameObject.activeSelf) at.gameObject.SetActive(false); continue; }
				TMPro.TextMeshProUGUI label;
				if (at == null) {
					label = global::IdlePlus.Calculator.CraftCalculatorPopup.Text(LabelName, card.transform, "", 15, TMPro.TextAlignmentOptions.BottomRight);
					label.richText = true;
					var rect = label.rectTransform;
					// Just above the DPS button, at the card's lower right.
					rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
					rect.anchoredPosition = new Vector2(-18, 58);
					rect.sizeDelta = new Vector2(260, 44);
					label.raycastTarget = false;
					label.enableWordWrapping = false;
					label.color = new Color(0.78f, 0.80f, 0.86f, 0.9f);
					var ignore = label.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
					ignore.ignoreLayout = true;
				} else {
					label = at.GetComponent<TMPro.TextMeshProUGUI>();
					if (!at.gameObject.activeSelf) at.gameObject.SetActive(true);
				}
				var text = (assigned ? "<color=#FFD060>Assignment: " + assignment.KillsAcquired + " / " + assignment.KillsRequired + "</color>" : "") +
				           (assigned && count > 0 ? "\n" : "") +
				           (count > 0 ? "Kills: " + count.ToString("N0", CultureInfo.InvariantCulture) : "");
				if (label != null && label.text != text) label.text = text;
			}
		}

		private static bool _groupRead, _groupControl, _groupExpand;
		private static float _groupSpacing;

		// On the exterminating page: the expert who gave the assignment in hand is marked with it.
		private static void ExpertLabels(global::Network.ActiveExterminatingAssignment assignment) {
			var experts = UnityEngine.Object.FindObjectsOfType<Tasks.UITaskExterminating>();
			if (experts == null) return;
			foreach (var card in experts) {
				if (card == null) continue;
				var info = card._expertInfo;
				var mine = assignment != null && info != null && info.Id == assignment.AssigningExpertId;
				var under = card._pointsPerTaskText;
				var lines = under != null ? under.transform.parent : null;
				if (lines == null) continue;
				var at = lines.Find("IdlePlusAssignment");
				// With a fourth line in it, the card's lines are packed evenly into the room they have.
				var group = lines.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
				if (group != null) {
					if (!_groupRead) { _groupRead = true; _groupSpacing = group.spacing; _groupControl = group.childControlHeight; _groupExpand = group.childForceExpandHeight; }
					var spacing = mine ? 0f : _groupSpacing;
					var control = mine || _groupControl;
					var expand = mine || _groupExpand;
					if (group.spacing != spacing || group.childControlHeight != control || group.childForceExpandHeight != expand) {
						group.spacing = spacing; group.childControlHeight = control; group.childForceExpandHeight = expand;
					}
				}
				if (!mine) { if (at != null && at.gameObject.activeSelf) at.gameObject.SetActive(false); continue; }
				TMPro.TextMeshProUGUI label;
				if (at == null) {
					// A copy of the line above it, so it looks and lays out the same.
					var copy = UnityEngine.Object.Instantiate(under.gameObject, lines, false);
					copy.name = "IdlePlusAssignment";
					copy.transform.SetAsLastSibling();
					label = copy.GetComponent<TMPro.TextMeshProUGUI>();
					label.enableWordWrapping = false;
					label.overflowMode = TMPro.TextOverflowModes.Overflow;
					label.color = new Color(1f, 0.82f, 0.38f, 1f);
				} else {
					label = at.GetComponent<TMPro.TextMeshProUGUI>();
					if (!at.gameObject.activeSelf) at.gameObject.SetActive(true);
				}
				var text = "Your assignment: " + BossDrops.Spaced(assignment.MonsterName) + "  " + assignment.KillsAcquired + " / " + assignment.KillsRequired;
				if (label != null && label.text != text) label.text = text;
			}
		}

		/// <summary>The Planner's page: every drop recorded, newest first. Returns the note under it.</summary>
		public static string Page(List<string> lines) {
			var name = _for ?? Me();
			if (string.IsNullOrEmpty(name)) { lines.Add("Log in first."); return ""; }
			if (Waiting.Length > 0) Flush();
			var text = SharedFiles.ReadAllText(DropFile(name));
			var rows = text != null ? text.Split('\n') : new string[0];
			var shown = 0;
			var total = 0;
			string first = null;
			for (var i = 1; i < rows.Length; i++) if (rows[i].Length > 10) { total++; if (first == null) first = rows[i]; }
			for (var i = rows.Length - 1; i >= 1 && shown < 290; i--) {
				var row = Fields(rows[i].TrimEnd('\r'));
				if (row.Count < 7) continue;
				var when = row[0];
				if (DateTime.TryParseExact(row[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
					    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time))
					when = time.ToLocalTime().ToString("MMM d  " + global::IdlePlus.Utilities.Clock.Hm, CultureInfo.InvariantCulture);
				var amount = long.TryParse(row[6], out var count) && count > 1 ? count.ToString("N0", CultureInfo.InvariantCulture) + " x " : "";
				lines.Add("<color=#9AA3B2>" + when + "</color><pos=13%>" + Clean(row[2]) + "<pos=45%><color=#9AA3B2>" + Clean(row[3]) + "</color><pos=62%>" + amount + Clean(row[5]));
				shown++;
			}
			if (shown == 0) { lines.Add("Nothing has dropped in a fight since this history began."); return "Kept on this computer only. It fills in as you fight."; }
			var since = first != null && first.Length >= 10 ? first.Substring(0, 10) : "";
			return total.ToString("N0", CultureInfo.InvariantCulture) + " drops recorded since " + since + ", newest first" + (total > shown ? " (the latest " + shown + " shown)" : "") +
			       ". Covers your fights and your party's loot in the tower. Kept on this computer only, in drops-" + Safe(name) + ".csv.";
		}

		private static string Clean(string value) => (value ?? "").Replace("<", "\u2039");

		private static List<string> Fields(string row) {
			var fields = new List<string>();
			var field = new StringBuilder();
			var quoted = false;
			for (var i = 0; i < row.Length; i++) {
				var c = row[i];
				if (quoted) {
					if (c == '"' && i + 1 < row.Length && row[i + 1] == '"') { field.Append('"'); i++; }
					else if (c == '"') quoted = false;
					else field.Append(c);
				} else if (c == '"') quoted = true;
				else if (c == ',') { fields.Add(field.ToString()); field.Clear(); }
				else field.Append(c);
			}
			fields.Add(field.ToString());
			return fields;
		}

		#endregion

		/// <summary>How many of an enemy this character has killed since the count began, or -1 when unknown.</summary>
		/// <summary>Kills of an enemy since an item last dropped from it; -1 when none are recorded.</summary>
		public static long Since(int taskId, int itemId) {
			var kills = KillsOf(taskId);
			if (kills <= 0) return -1;
			return Math.Max(0, kills - (LastDrop.TryGetValue(Pair(taskId, itemId), out var at) ? at : 0));
		}

		public static long KillsOf(int taskId) => _for != null && Kills.TryGetValue(taskId, out var count) ? count : 0;

		private static void Killed(int taskId, long count) {
			if (count <= 0) return;
			Kills.TryGetValue(taskId, out var before);
			Kills[taskId] = before + count;
			if (!_killsDirty) _saveAt = Time.unscaledTime + 20f;
			_killsDirty = true;
		}

		private static string Me() {
			var data = PlayerData.Instance;
			return data != null ? data.Username : null;
		}

		private static string Enemy() {
			try {
				var state = CombatStateManager.Instance;
				if (state != null && state.IsInCombat && state.ActiveTask != null) return BossDrops.Spaced(state.ActiveTask.Name);
			} catch { /* the last one known */ }
			return string.IsNullOrEmpty(_lastEnemy) ? "Unknown" : _lastEnemy;
		}

		#region Files

		private static string Safe(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return safe.ToString();
		}

		private static string DropFile(string name) => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "drops-" + Safe(name) + ".csv");
		private static string KillFile(string name) => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "kills-" + Safe(name) + ".txt");

		private static void Load(string name) {
			if (_for != null) { Flush(); if (_killsDirty) SaveKills(); }
			_for = name;
			Kills.Clear();
			LastDrop.Clear();
			_sessionKills = -1;
			var text = SharedFiles.ReadAllText(KillFile(name));
			if (text == null) return;
			foreach (var line in text.Split('\n')) {
				var split = line.IndexOf('=');
				if (split <= 0) continue;
				var colon = line.IndexOf(':');
				if (colon > 0 && colon < split) {
					if (int.TryParse(line.Substring(0, colon), out var enemy) && int.TryParse(line.Substring(colon + 1, split - colon - 1), out var thing) &&
					    long.TryParse(line.Substring(split + 1).Trim(), out var when)) LastDrop[Pair(enemy, thing)] = when;
					continue;
				}
				if (int.TryParse(line.Substring(0, split).Trim(), out var id) &&
				    long.TryParse(line.Substring(split + 1).Trim(), out var count)) Kills[id] = count;
			}
		}

		private static void SaveKills() {
			_killsDirty = false;
			if (_for == null) return;
			try {
				var text = new StringBuilder();
				foreach (var pair in Kills) text.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
				foreach (var pair in LastDrop) text.Append((int)(pair.Key >> 32)).Append(':').Append((int)(pair.Key & 0xFFFFFFFF)).Append('=').Append(pair.Value).Append('\n');
				File.WriteAllText(KillFile(_for), text.ToString());
			} catch (Exception e) { IdleLog.Warn("Drop history: couldn't save the kill counts: " + e.Message); }
		}

		private static void Record(string kind, string source, string player, int itemId, int amount) {
			if (itemId <= 0 || amount <= 0) return;
			var time = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
			Waiting.Append(time).Append(',').Append(kind).Append(',').Append(Csv(source)).Append(',').Append(Csv(player ?? "")).Append(',')
				.Append(itemId.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Csv(BossDrops.ItemName(itemId))).Append(',')
				.Append(amount.ToString(CultureInfo.InvariantCulture)).Append('\n');
		}

		private static void Flush() {
			var name = _for ?? Me();
			if (string.IsNullOrEmpty(name)) return;
			try {
				var path = DropFile(name);
				var header = !File.Exists(path) ? "time_utc,kind,source,player,item_id,item,amount\n" : "";
				using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
				using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
					writer.Write(header + Waiting);
				Waiting.Length = 0;
			} catch (Exception e) {
				if (Waiting.Length > 200000) Waiting.Length = 0;
				Once("write", e);
			}
		}

		private static string Csv(string value) {
			value = value ?? "";
			if (value.Length > 0 && "=+-@".IndexOf(value[0]) >= 0) value = "'" + value;
			if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
			return "\"" + value.Replace("\"", "\"\"") + "\"";
		}

		private static readonly HashSet<string> HeardOf = new HashSet<string>();
		private static void Heard(string what) { if (HeardOf.Add(what)) IdleLog.Info("Drop history: first sign of " + what + " this session."); }

		private static readonly HashSet<string> Told = new HashSet<string>();
		private static void Once(string what, Exception e) {
			if (Told.Add(what)) IdleLog.Error("Drop history: " + what + " failed.", e);
		}

		#endregion
	}
}
