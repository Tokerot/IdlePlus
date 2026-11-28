using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using IdlePlus.Attributes;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Main;
using Player;
using Scripts.Shared.Data.Content.Skills;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Xp {

	/// <summary>
	/// Hover a skill's experience to see how much was gained in the last hour,
	/// the last 24 hours and the current session. Uses the game's own hover
	/// text; where the game already shows one, ours is added below it.
	/// Display only: it reads the experience the game already has.
	/// </summary>
	[HarmonyPatch]
	public static class XpHover {

		private const float LookEvery = 5f;
		private const float SaveEvery = 60f;
		private const string Marker = "<size=0%>xp</size>";

		private static XpHistory _history;
		private static string _account;
		private static float _nextLook, _nextSave;
		private static bool _loggedError;

		// Hovers we added ourselves, and the game's own on a skill entry.
		private static readonly Dictionary<int, int> OurHovers = new Dictionary<int, int>();
		private static readonly Dictionary<int, int> GameHovers = new Dictionary<int, int>(); // 0: not a skill hover

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "xp");

		private static string FileFor(string account) {
			var safe = new System.Text.StringBuilder();
			foreach (var c in account) safe.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
			return Path.Combine(Folder, safe + ".txt");
		}

		#region Keeping the history

		/// <summary>Called every frame, looks at the experience every few seconds.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextLook) return;
			_nextLook = Time.unscaledTime + LookEvery;
			try {
				if (!ModSettings.Features.XpHistory.Value) return;
				if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != API.Utility.Scenes.Game) return;
				var data = PlayerData.Instance;
				if (data == null || data.Skills == null || string.IsNullOrEmpty(data.Username)) return;

				if (_history == null || _account != data.Username) {
					Save();
					_account = data.Username;
					_history = XpHistory.Parse(SharedFiles.ReadAllText(FileFor(_account)));
					_nextSave = Time.unscaledTime + SaveEvery;
				}

				var experiences = data.Skills.GetExperiences();
				if (experiences == null) return;
				var now = DateTime.UtcNow;
				foreach (var entry in experiences) _history.Observe((int)entry.Key, entry.Value, now);

				if (Time.unscaledTime >= _nextSave) {
					_nextSave = Time.unscaledTime + SaveEvery;
					Save();
				}
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		/// <summary>Write the history to disk. Also called when logging out and when the game closes.</summary>
		public static void Save() {
			try {
				if (_history == null || _account == null || !_history.Dirty) return;
				Directory.CreateDirectory(Folder);
				SharedFiles.WriteAllText(FileFor(_account), _history.Serialize());
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		/// <summary>Logged out: the next character gets its own history.</summary>
		public static void LoggedOut() {
			Save();
			_history = null;
			_account = null;
		}

		#endregion

		#region The hover

		/// <summary>Runs every time a character logs in: put a hover on each skill page's experience.</summary>
		[Initialize]
		private static void Initialize() {
			try {
				OurHovers.Clear();
				GameHovers.Clear();

				// Borrow the hover popup from any hover text the game already has.
				global::Popups.ShortHoverInfoPopup popup = null;
				foreach (var existing in Resources.FindObjectsOfTypeAll<HoverableInformationText>()) {
					if (existing == null || existing._popup == null) continue;
					popup = existing._popup;
					break;
				}

				var count = 0;
				foreach (var page in Resources.FindObjectsOfTypeAll<SkillingContentPage>()) {
					if (page == null || !page.gameObject.scene.IsValid()) continue;
					var text = page._skillExperienceText;
					if (text == null) continue;
					var skill = (int)page._skillType;
					if (skill == 0) continue;

					var target = text.gameObject;
					var hover = target.GetComponent<HoverableInformationText>();
					if (hover != null) {
						// The game already explains something here, ours goes below it.
						GameHovers[hover.GetInstanceID()] = skill;
					} else {
						hover = target.AddComponent<HoverableInformationText>();
						if (hover._popup == null) hover._popup = popup;
						hover.SetCustomText("Experience gained");
						OurHovers[hover.GetInstanceID()] = skill;
					}
					// The hover only triggers on something the mouse can hit.
					var graphic = target.GetComponent<Graphic>();
					if (graphic != null) graphic.raycastTarget = true;
					count++;
				}
				IdleLog.Info($"Experience history: hover added to {count} skill pages.");
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		// Work the numbers out fresh each time the mouse moves onto the experience.
		[HarmonyPrefix]
		[HarmonyPatch(typeof(HoverableInformationText), nameof(HoverableInformationText.OnPointerEnter))]
		private static bool PrefixOnPointerEnter(HoverableInformationText __instance) {
			try {
				var id = __instance.GetInstanceID();
				var enabled = ModSettings.Features.XpHistory.Value;

				if (OurHovers.TryGetValue(id, out var skill)) {
					if (!enabled) return false;
					__instance.SetCustomText(Text(skill));
					return true;
				}

				// The game's own hover on a skill's progress (level and experience to go).
				if (!GameHovers.TryGetValue(id, out skill)) {
					skill = 0;
					var entry = __instance.GetComponentInParent<SkillProgressEntry>();
					if (entry != null && entry._hoverableInformationText != null &&
					    entry._hoverableInformationText.GetInstanceID() == id) skill = (int)entry.Skill;
					GameHovers[id] = skill;
				}
				if (skill == 0) return true;

				// Take our part off again (the game may have rewritten its own part), then add it fresh.
				var own = __instance.CustomText ?? "";
				var cut = own.IndexOf(Marker, StringComparison.Ordinal);
				if (cut >= 0) own = own.Substring(0, cut).TrimEnd('\n');
				if (own.Length == 0) return true; // the game shows a text of its own we can't read
				__instance.SetCustomText(enabled ? own + "\n" + Marker + "\n" + Text(skill) : own);
			} catch (Exception e) {
				LogOnce(e);
			}
			return true;
		}

		private static string Text(int skill) {
			var name = ((Skill)skill).ToString();
			if (_history == null) return name + " experience gained\n<size=80%>Not tracked yet.</size>";

			var now = DateTime.UtcNow;
			// Count what was gained since the last look as well.
			try {
				var data = PlayerData.Instance;
				if (data != null && data.Skills != null) _history.Observe(skill, data.Skills.GetExperience((Skill)skill), now);
			} catch { /* use what we have */ }

			var text = name + " experience gained";
			var session = _history.Session(skill, now);

			// A period only tells something new once the session is longer than it:
			// before that, "last hour" would just repeat the session.
			var length = session != null ? session.Duration : TimeSpan.Zero;
			if (length > TimeSpan.FromHours(1)) {
				var hour = _history.Gained(skill, TimeSpan.FromHours(1), now, out var hourCovered);
				text += "\nLast hour: " + Amount(hour) + Since(hourCovered, TimeSpan.FromHours(1));
			}
			if (length > TimeSpan.FromHours(24)) {
				var day = _history.Gained(skill, TimeSpan.FromHours(24), now, out var dayCovered);
				text += "\nLast 24 hours: " + Amount(day) + Since(dayCovered, TimeSpan.FromHours(24));
			}

			if (session == null) {
				text += "\nThis session: none yet";
			} else {
				// No per-hour rate: the game sells experience per hour as a premium feature.
				text += session.Active
					? "\nThis session: " + Amount(session.Gained) + " in " + Span(session.Duration)
					: "\nLast session: " + Amount(session.Gained) + " in " + Span(session.Duration) +
					  "\n<size=80%>Ended " + Span(session.EndedAgo) + " ago</size>";
			}
			return text;
		}

		private static string Amount(double xp) => Numbers.Format((long)Math.Round(xp));

		// When the history is shorter than the period, say how far back it goes.
		private static string Since(TimeSpan covered, TimeSpan period) =>
			covered < period - TimeSpan.FromMinutes(1) ? " <size=80%>(tracked for " + Span(covered) + ")</size>" : "";

		private static string Span(TimeSpan span) {
			if (span.TotalMinutes < 1) return "under a minute";
			if (span.TotalHours < 1) return (int)span.TotalMinutes + "m";
			if (span.TotalDays < 1) return (int)span.TotalHours + "h " + span.Minutes + "m";
			return (int)span.TotalDays + "d " + span.Hours + "h";
		}

		#endregion

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Experience history failed.", e);
		}
	}
}
