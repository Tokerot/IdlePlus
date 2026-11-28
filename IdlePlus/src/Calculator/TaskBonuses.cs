using System;
using System.Collections.Generic;
using HarmonyLib;
using IdlePlus.Utilities;
using Network;
using Popups;
using Tasks;

namespace IdlePlus.Calculator {

	/// <summary>
	/// The player's bonuses for a task, as told by the game server: chance to
	/// save ingredients, fewer ingredients, chance of double items and so on.
	/// The server only sends these for the task that is currently running, so
	/// we remember them per task as they arrive.
	/// </summary>
	public class TaskBonusInfo {
		public int TaskType;
		public int TaskId;
		public DateTime SeenUtc;
		/// <summary>Chance (0-1) that an action uses no ingredients at all.</summary>
		public double CostSaveChance;
		/// <summary>
		/// Share (0-1) of ingredients taken off every action. Informational: the
		/// game already applies it in <c>TaskManager.GetAdjustedItemCost</c>.
		/// </summary>
		public double CostReduction;
		/// <summary>Items per action as worked out by the game itself, 0 if unknown.</summary>
		public double ItemsPerAction;
		/// <summary>Chance (0-1) that an action gives double items.</summary>
		public double DoubleYieldChance;
		/// <summary>Flat extra yield reported by the server (percent).</summary>
		public double ExtraYieldPercent;
		public List<string> Labels = new List<string>();
	}

	[HarmonyPatch]
	public static class TaskBonuses {

		private static readonly Dictionary<long, TaskBonusInfo> Seen = new Dictionary<long, TaskBonusInfo>();

		private static long Key(int taskType, int taskId) => ((long)taskType << 32) | (uint)taskId;

		[HarmonyPostfix]
		[HarmonyPatch(typeof(TaskManager), nameof(TaskManager.SetActiveTaskModifiers))]
		private static void PostfixSetActiveTaskModifiers(TaskModifiersMessage message) {
			try { Remember(message, true); }
			catch (Exception e) { IdleLog.Error("Couldn't read the task bonuses.", e); }
		}

		/// <summary>The bonuses for a task, or null if the game hasn't told us yet.</summary>
		public static TaskBonusInfo Get(int taskType, int taskId) {
			try {
				// The running task's bonuses may have arrived before we were listening.
				var manager = TaskManager.Instance;
				if (manager != null) Remember(manager.ActiveTaskModifiers, false);
			} catch (Exception e) {
				IdleLog.Error("Couldn't read the active task bonuses.", e);
			}
			LoadSaved();
			return Seen.TryGetValue(Key(taskType, taskId), out var info) ? info : null;
		}

		#region Saved between sessions

		// One file per account, so several game windows never share a file.
		private static string _loadedFor;

		private static string SaveFile() {
			var data = Player.PlayerData.Instance;
			if (data == null || string.IsNullOrEmpty(data.Username)) return null;
			var safe = new System.Text.StringBuilder();
			foreach (var c in data.Username.ToLowerInvariant())
				safe.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
			return System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "bonuses", safe + ".txt");
		}

		private static void LoadSaved() {
			try {
				var file = SaveFile();
				if (file == null || file == _loadedFor) return;
				// A different account logged in: forget the previous one's bonuses.
				if (_loadedFor != null) Seen.Clear();
				_loadedFor = file;

				var text = SharedFiles.ReadAllText(file);
				if (text == null) return;
				var inv = System.Globalization.CultureInfo.InvariantCulture;
				foreach (var line in text.Split('\n')) {
					var parts = line.Split('|');
					if (parts.Length < 8) continue;
					var info = new TaskBonusInfo {
						TaskType = int.Parse(parts[0], inv), TaskId = int.Parse(parts[1], inv),
						SeenUtc = new DateTime(long.Parse(parts[2], inv), DateTimeKind.Utc),
						CostSaveChance = double.Parse(parts[3], inv), CostReduction = double.Parse(parts[4], inv),
						DoubleYieldChance = double.Parse(parts[5], inv), ItemsPerAction = double.Parse(parts[6], inv)
					};
					if (parts[7].Length > 0) info.Labels.AddRange(parts[7].Split('\t'));
					// What the server told us this session always wins.
					var key = Key(info.TaskType, info.TaskId);
					if (!Seen.ContainsKey(key)) Seen[key] = info;
				}
			} catch (Exception e) {
				IdleLog.Warn("Couldn't load saved task bonuses: " + e.Message);
			}
		}

		private static void SaveAll() {
			try {
				LoadSaved();
				var file = SaveFile();
				if (file == null) return;
				var inv = System.Globalization.CultureInfo.InvariantCulture;
				var sb = new System.Text.StringBuilder();
				foreach (var info in Seen.Values) {
					var labels = string.Join("\t", info.Labels).Replace("|", "/").Replace("\n", " ");
					sb.Append(string.Join("|", info.TaskType.ToString(inv), info.TaskId.ToString(inv),
						info.SeenUtc.Ticks.ToString(inv), info.CostSaveChance.ToString("R", inv),
						info.CostReduction.ToString("R", inv), info.DoubleYieldChance.ToString("R", inv),
						info.ItemsPerAction.ToString("R", inv), labels)).Append('\n');
				}
				SharedFiles.WriteAllText(file, sb.ToString());
			} catch (Exception e) {
				IdleLog.Warn("Couldn't save task bonuses: " + e.Message);
			}
		}

		#endregion

		private static void Remember(TaskModifiersMessage message, bool log) {
			if (message == null || message.Modifiers == null) return;
			var info = new TaskBonusInfo { TaskType = message.TaskType, TaskId = message.TaskId, SeenUtc = DateTime.UtcNow };

			double keepCosts = 1, missDouble = 1;
			for (var i = 0; i < message.Modifiers.Count; i++) {
				var modifier = message.Modifiers[i];
				if (modifier == null) continue;
				var value = modifier.Value;

				switch (modifier.Effect) {
					case TaskModifierEffect.CostSaveChance: keepCosts *= 1 - Fraction(value); break;
					case TaskModifierEffect.CostReduction: info.CostReduction += Fraction(value); break;
					case TaskModifierEffect.DoubleYieldChance: missDouble *= 1 - Fraction(value); break;
					case TaskModifierEffect.ExtraYield: info.ExtraYieldPercent += value; break;
					default: continue;
				}

				string label;
				try { label = TaskModifierText.GetLabel(modifier, ": "); }
				catch (Exception) { label = modifier.Effect + " " + value; }
				info.Labels.Add(label);
			}

			info.CostSaveChance = 1 - keepCosts;
			info.DoubleYieldChance = 1 - missDouble;
			if (info.CostReduction > 1) info.CostReduction = 1;
			// Keep the game's own items-per-action figure, it covers every yield bonus.
			try {
				var type = (IdleMMOServer.Scripts.Shared.Tasks.TaskType)message.TaskType;
				if (Player.PlayerTaskQueue.TryGetTask(type, message.TaskId, out var task) && task != null) {
					var breakdown = TaskBreakdown.TryCreate(task, type);
					if (breakdown != null && breakdown._itemsPerAction > 0) info.ItemsPerAction = breakdown._itemsPerAction;
				}
			} catch (Exception) { /* fall back to our own sum */ }

			Seen[Key(info.TaskType, info.TaskId)] = info;

			if (log) SaveAll();
		}

		/// <summary>Server values are percentages (50 = 50%).</summary>
		private static double Fraction(float percent) => Math.Max(0, Math.Min(1, percent / 100.0));
	}
}
