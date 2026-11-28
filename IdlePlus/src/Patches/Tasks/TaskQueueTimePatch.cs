using System;
using System.Collections.Generic;
using Databases;
using HarmonyLib;
using IdlePlus.Utilities;
using Player;
using Popups;
using Tasks;

namespace IdlePlus.Patches.Tasks {

	/// <summary>
	/// Shows an estimated total time at the top of the task queue when it has
	/// steps set to run until out of materials, which the game leaves out.
	/// Display only.
	/// </summary>
	[HarmonyPatch(typeof(TaskQueuePopup))]
	public static class TaskQueueTimePatch {

		private const string Marker = "Est. total";
		private static bool _loggedError;

		[HarmonyPostfix]
		[HarmonyPatch(nameof(TaskQueuePopup.GetQueueSummary))]
		private static void PostfixGetQueueSummary(TaskQueueState state, ref string __result) {
			__result = Decorate(state, __result);
		}

		// In case the game inlined GetQueueSummary into its caller.
		[HarmonyPostfix]
		[HarmonyPatch(nameof(TaskQueuePopup.RefreshQueue))]
		private static void PostfixRefreshQueue(TaskQueuePopup __instance) {
			try {
				var text = __instance._queueSummaryText;
				var queue = __instance._taskQueue;
				if (text == null || queue == null) return;
				text.text = Decorate(queue.State, text.text);
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		private static string Decorate(TaskQueueState state, string summary) {
			try {
				if (!Settings.ModSettings.Features.QueueTimeEstimate.Value) return summary;
				if (summary != null && summary.Contains(Marker)) return summary;
				var estimate = Estimate(state);
				if (estimate == null) return summary;
				return string.IsNullOrEmpty(summary) ? estimate : summary + "  |  " + estimate;
			} catch (Exception e) {
				LogOnce(e);
				return summary;
			}
		}

		/// <summary>
		/// The estimate text, or null when the queue has no "until out of
		/// materials" step (the game's own summary covers that case).
		/// </summary>
		private static string Estimate(TaskQueueState state) {
			if (state == null || state.Entries == null || state.Entries.Count == 0) return null;
			var untilOut = TaskQueueRules.UntilOutOfMaterials;

			// Walk the queue in order, tracking what earlier steps use up and
			// produce, so a later step sees the materials an earlier one made.
			var delta = new Dictionary<int, long>();
			double totalMs = 0;
			var anyUntilOut = false;
			var unknownSteps = 0;

			for (var i = 0; i < state.Entries.Count; i++) {
				var entry = state.Entries[i];
				if (entry == null || entry.GoalReached) continue;
				if (!PlayerTaskQueue.TryGetTask(entry.TaskType, entry.TaskId, out var task) || task == null) {
					unknownSteps++;
					continue;
				}

				var timeMs = TaskQueuePopup.GetTaskTimeMs(task);
				long actions;

				if (entry.Goal == untilOut) {
					anyUntilOut = true;
					actions = AffordableActions(task, delta);
				} else if (entry.RemainingActions > 0 && entry.TargetLevel <= 0) {
					actions = entry.RemainingActions;
					var affordable = AffordableActions(task, delta);
					if (affordable >= 0 && affordable < actions) actions = affordable;
				} else {
					// Level targets, quests and the like: no action count to go on.
					unknownSteps++;
					continue;
				}

				if (actions < 0 || timeMs <= 0 || task.IsCombatTask()) {
					unknownSteps++;
					continue;
				}

				ApplyActions(task, actions, delta);
				totalMs += actions * (double)timeMs;
			}

			if (!anyUntilOut) return null;
			var text = Marker + " ~" + FormatDuration(totalMs);
			if (unknownSteps > 0) text += " + " + unknownSteps + (unknownSteps == 1 ? " untimed step" : " untimed steps");
			return text;
		}

		/// <summary>How many actions the materials allow, or -1 if the task has no costs.</summary>
		private static long AffordableActions(JobTask task, Dictionary<int, long> delta) {
			var costs = task.Costs;
			if (costs == null || costs.Length == 0) return -1;
			var goldId = ItemDatabase.GOLD_ITEM_ID;
			var best = long.MaxValue;

			for (var i = 0; i < costs.Length; i++) {
				var cost = costs[i];
				if (cost == null || cost.Amount <= 0) continue;
				long owned;
				if (cost.Item == goldId) {
					owned = PlayerData.Instance != null ? (long)Il2CppSystem.Decimal.ToDouble(PlayerData.Instance.Inventory.Gold) : 0;
				} else {
					ItemDatabase.ItemList.TryGetValue(cost.Item, out var item);
					owned = TaskQueuePopup.GetOwnedAmount(task, cost.Item, item);
				}
				if (delta.TryGetValue(cost.Item, out var change)) owned += change;
				if (owned < 0) owned = 0;
				best = Math.Min(best, owned / cost.Amount);
			}
			return best == long.MaxValue ? -1 : best;
		}

		private static void ApplyActions(JobTask task, long actions, Dictionary<int, long> delta) {
			var costs = task.Costs;
			for (var i = 0; costs != null && i < costs.Length; i++) {
				var cost = costs[i];
				if (cost == null || cost.Amount <= 0) continue;
				delta.TryGetValue(cost.Item, out var change);
				delta[cost.Item] = change - actions * cost.Amount;
			}
			if (task.ItemReward > 0) {
				delta.TryGetValue(task.ItemReward, out var change);
				delta[task.ItemReward] = change + actions * Math.Max(1, task.ItemAmount);
			}
		}

		private static string FormatDuration(double ms) {
			var span = TimeSpan.FromMilliseconds(Math.Max(0, ms));
			if (span.TotalDays >= 1) return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m";
			if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
			if (span.TotalMinutes >= 1) return $"{(int)span.TotalMinutes}m {span.Seconds}s";
			return $"{span.Seconds}s";
		}

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Task queue time estimate failed.", e);
		}
	}
}
