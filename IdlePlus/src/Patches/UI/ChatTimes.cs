using System;
using System.Collections.Generic;
using System.Globalization;
using ChatboxLogic;
using HarmonyLib;
using IdlePlus.Settings;
using IdlePlus.Utilities;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// The game's chat shows no time on a message. This puts the time each
	/// message was sent after it, in the player's own time zone: the time the
	/// server stamped on it where it has one (so older messages loaded on login
	/// keep their real time), otherwise the moment it arrived.
	/// </summary>
	[HarmonyPatch]
	public static class ChatTimes {

		private const string Mark = "<size=70%><color=#8890A0>";
		private static readonly Dictionary<IntPtr, DateTime> Times = new Dictionary<IntPtr, DateTime>();
		private static DateTime? _stamp;
		private static bool _told;

		private static void Once(Exception e) {
			if (_told) return;
			_told = true;
			IdleLog.Error("Chat times failed.", e);
		}

		private static DateTime? Local(Il2CppSystem.DateTime stamp) {
			try {
				var ticks = stamp.Ticks;
				// Before 2020 means the message carried no time.
				if (ticks < 637134336000000000L) return null;
				return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
			} catch { return null; }
		}

		[HarmonyPrefix]
		[HarmonyPatch(typeof(ChatboxManager), nameof(ChatboxManager.AddReceivedChatboxMessage))]
		private static void PrefixReceived(global::Networking.Chat.ChatboxMessage __0) {
			try { _stamp = __0 != null ? Local(__0.Timestamp) : null; } catch (Exception e) { Once(e); }
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(ChatboxManager), nameof(ChatboxManager.AddReceivedChatboxMessage))]
		private static void PostfixReceived() { _stamp = null; }

		[HarmonyPrefix]
		[HarmonyPatch(typeof(ChatboxManager), nameof(ChatboxManager.SetupHistoricChatMessage))]
		private static void PrefixHistoric(MongoChatMessage __0) {
			try { _stamp = __0 != null ? Local(__0.Timestamp) : null; } catch (Exception e) { Once(e); }
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(ChatboxManager), nameof(ChatboxManager.SetupHistoricChatMessage))]
		private static void PostfixHistoric() { _stamp = null; }

		// Every message shown goes through here once; remember when it was sent.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(ChatboxManager), nameof(ChatboxManager.CreateMessageData))]
		private static void PostfixCreate(ChatMessageData __result) {
			try {
				if (__result == null) return;
				if (Times.Count > 6000) Times.Clear();
				Times[__result.Pointer] = _stamp ?? DateTime.Now;
			} catch (Exception e) { Once(e); }
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(ChatboxMessageEntry), nameof(ChatboxMessageEntry.Setup))]
		private static void PostfixEntry(ChatboxMessageEntry __instance, ChatMessageData __0) {
			try {
				if (__instance == null || __0 == null || !ModSettings.Features.ChatTimes.Value) return;
				var label = __instance._text;
				if (label == null || string.IsNullOrEmpty(label.text) || label.text.IndexOf(Mark, StringComparison.Ordinal) >= 0) return;
				if (!Times.TryGetValue(__0.Pointer, out var at)) return;
				// Today's messages show the time alone; older ones the day as well.
				var shown = at.Date == DateTime.Now.Date ? at.ToString(global::IdlePlus.Utilities.Clock.Hm, CultureInfo.InvariantCulture) : at.ToString("MMM d " + global::IdlePlus.Utilities.Clock.Hm, CultureInfo.InvariantCulture);
				label.text += "  " + Mark + shown + "</color></size>";
			} catch (Exception e) { Once(e); }
		}
	}
}
