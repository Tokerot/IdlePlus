using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using IdlePlus.Utilities;
using Popups;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Keeps the last 50 of the game's small notices (the ones that slide in and
	/// fade), so one that went by too fast can be read again in the Planner.
	/// Kept for this run of the game only.
	/// </summary>
	[HarmonyPatch]
	public static class NoticeHistory {

		private const int Kept = 50;
		private class Notice { public DateTime At; public string Title, Message; public int Times = 1; }
		private static readonly List<Notice> Notices = new List<Notice>();
		private static bool _told;

		// The game fills a notice's text in just after showing it, so it is read a moment later.
		private static readonly List<KeyValuePair<SoftMessagePopup, int>> Pending = new List<KeyValuePair<SoftMessagePopup, int>>();

		[HarmonyPostfix]
		[HarmonyPatch(typeof(SoftPopupManager), nameof(SoftPopupManager.OnShowSoftPopup))]
		private static void PostfixShow(SoftMessagePopup __0) {
			if (__0 != null) Pending.Add(new KeyValuePair<SoftMessagePopup, int>(__0, UnityEngine.Time.frameCount));
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (Pending.Count == 0) return;
			try {
				for (var i = Pending.Count - 1; i >= 0; i--) {
					var popup = Pending[i].Key;
					var waited = UnityEngine.Time.frameCount - Pending[i].Value;
					if (waited < 2) continue;
					if (popup == null) { Pending.RemoveAt(i); continue; }
					var title = Clean(popup._titleText != null ? popup._titleText.text : null);
					var message = Clean(popup._messageText != null ? popup._messageText.text : null);
					// Still the placeholder text: give it a little longer.
					if (title == "Title" && message == "body" && waited < 40) continue;
					Pending.RemoveAt(i);
					if (title.Length == 0 && message.Length == 0) continue;
					if (Notices.Count > 0) {
						var last = Notices[Notices.Count - 1];
						if (last.Title == title && last.Message == message && (DateTime.Now - last.At).TotalSeconds < 60) { last.Times++; last.At = DateTime.Now; continue; }
					}
					Notices.Add(new Notice { At = DateTime.Now, Title = title, Message = message });
					while (Notices.Count > Kept) Notices.RemoveAt(0);
				}
			} catch (Exception e) {
				Pending.Clear();
				if (_told) return;
				_told = true;
				IdleLog.Error("Notice history: a notice could not be kept.", e);
			}
		}

		/// <summary>Lets the mod list a notice of its own.</summary>
		public static void Add(string title, string message) {
			Notices.Add(new Notice { At = DateTime.Now, Title = Clean(title), Message = Clean(message) });
			while (Notices.Count > Kept) Notices.RemoveAt(0);
		}

		private static string Clean(string text) =>
			string.IsNullOrEmpty(text) ? "" : text.Replace("\r", "").Replace("\n", "  ").Trim();

		/// <summary>The Planner's page: newest first. Returns the note under it.</summary>
		public static string Page(List<string> lines) {
			if (Notices.Count == 0) {
				lines.Add("No notices yet. The game's small notices are listed here as they appear.");
				return "Kept for this run of the game only.";
			}
			for (var i = Notices.Count - 1; i >= 0; i--) {
				var notice = Notices[i];
				var text = notice.Title.Length > 0 && notice.Message.Length > 0 ? "<b>" + notice.Title + "</b>  " + notice.Message : notice.Title + notice.Message;
				if (text.Length > 150) text = text.Substring(0, 149) + "...";
				lines.Add("<color=#9AA3B2>" + notice.At.ToString(global::IdlePlus.Utilities.Clock.Hms, CultureInfo.InvariantCulture) + "</color><pos=11%>" + text +
				          (notice.Times > 1 ? "  <color=#FFD060>x" + notice.Times + "</color>" : ""));
			}
			return "The last " + Kept + " notices the game showed, newest first. Kept for this run of the game only.";
		}
	}
}
