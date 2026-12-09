using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using IdlePlus.API.Utility.Game;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Navigation;
using Player;
using Tasks;
using UnityEngine;

namespace IdlePlus.BirdWatching {

	/// <summary>
	/// A skill that isn't one. While the player has no task running, they are
	/// "bird watching": every so often a bird is spotted and gives experience.
	/// It exists only on this computer: nothing is sent to the game's server
	/// and it has no effect on the real game. Kept per account in
	/// <c>plugins/IdlePlus/birdwatching</c>.
	/// </summary>
	public static class BirdWatching {

		public class Bird {
			public readonly string Name;
			public readonly int Level;      // level needed to spot it
			public readonly int Experience;
			public readonly int Weight;     // how common it is among the birds you can spot
			public Bird(string name, int level, int experience, int weight) {
				Name = name; Level = level; Experience = experience; Weight = weight;
			}
		}

		public static readonly Bird[] Birds = {
			new Bird("Sparrow", 1, 5, 100),
			new Bird("Pigeon", 5, 9, 90),
			new Bird("Robin", 10, 15, 80),
			new Bird("Blue jay", 20, 28, 70),
			new Bird("Cardinal", 30, 45, 60),
			new Bird("Woodpecker", 40, 70, 50),
			new Bird("Hummingbird", 50, 105, 45),
			new Bird("Owl", 60, 155, 40),
			new Bird("Heron", 70, 225, 35),
			new Bird("Falcon", 80, 320, 30),
			new Bird("Bald eagle", 90, 450, 25),
			new Bird("Albatross", 100, 620, 20),
			new Bird("Phoenix", 110, 850, 12),
			new Bird("Dodo (supposedly extinct)", 120, 1500, 4),
		};

		/// <summary>Seconds of idling for one sighting.</summary>
		public const float Interval = 12f;

		private const float LookEvery = 0.5f;
		private const float SaveEvery = 60f;

		private static string _account;
		private static long _experience;
		private static readonly int[] Spotted = new int[Birds.Length];
		private static float _progress;                // seconds watched towards the next sighting
		private static float _nextLook, _lastLook = -1f, _nextSave;
		private static bool _dirty, _loggedError;
		private static readonly System.Random Random = new System.Random();

		public static bool Loaded => _account != null;
		public static bool Idle { get; private set; }
		public static long Experience => _experience;
		public static float Progress => Mathf.Clamp01(_progress / Interval);
		public static string LastSighting { get; private set; }
		public static int SpottedCount(int bird) => Spotted[bird];

		public static int Level => SkillUtils.GetLevelForExperience((int)Math.Min(int.MaxValue, _experience));

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "birdwatching");

		private static string FileFor(string account) {
			var safe = new StringBuilder();
			foreach (var c in account) safe.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
			return Path.Combine(Folder, safe + ".txt");
		}

		/// <summary>Called every frame, looks twice a second.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextLook) return;
			var now = Time.unscaledTime;
			_nextLook = now + LookEvery;
			// The game may have been asleep or frozen: never count more than a few seconds at once.
			var passed = _lastLook < 0 ? 0f : Mathf.Min(now - _lastLook, 5f);
			_lastLook = now;
			try {
				Idle = false;
				if (!ModSettings.Features.BirdWatching.Value) return;
				if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != API.Utility.Scenes.Game) return;
				var data = PlayerData.Instance;
				if (data == null || string.IsNullOrEmpty(data.Username)) return;

				if (_account != data.Username) {
					Save();
					Load(data.Username);
				}

				Idle = IsIdle();
				if (Idle) {
					_progress += passed;
					while (_progress >= Interval) {
						_progress -= Interval;
						Spot();
					}
				}

				if (_dirty && now >= _nextSave) Save();
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Bird watching failed.", e);
			}
		}

		// Idle: logged in, on the normal game screen, with no task running.
		private static bool IsIdle() {
			var tasks = TaskManager.Instance;
			if (tasks == null || tasks.ActiveTask != null) return false;
			// Boss fights and minigames hide the normal game screen.
			var nav = NavigationManager.Instance;
			if (nav == null || !nav.gameObject.activeInHierarchy) return false;
			try {
				var fights = global::Combat.CombatStateManager.Instance;
				if (fights != null && fights.IsInCombat) return false;
				var raids = RaidUtils.GetRaidManager();
				if (raids != null && raids.IsInRaid) return false;
			} catch { /* not in a raid as far as we can tell */ }
			return true;
		}

		/// <summary>A bird flying over the page was clicked: one more sighting.</summary>
		public static void Clicked() {
			if (!Loaded) return;
			Spot();
			if (LastSighting != null) LastSighting = "Caught in flight: " + LastSighting;
		}

		private static void Spot() {
			var level = Level;
			var total = 0;
			foreach (var bird in Birds) if (bird.Level <= level) total += bird.Weight;
			if (total <= 0) return;
			var roll = Random.Next(total);
			for (var i = 0; i < Birds.Length; i++) {
				var bird = Birds[i];
				if (bird.Level > level) continue;
				roll -= bird.Weight;
				if (roll >= 0) continue;

				Spotted[i]++;
				_experience += bird.Experience;
				LastSighting = bird.Name + " (+" + bird.Experience.ToString("N0", CultureInfo.InvariantCulture) + " xp)";
				_dirty = true;
				var after = Level;
				if (after > level) {
					LastSighting += "  -  <color=#FDCB6E>Level " + after + "!</color>";
					IdleLog.Info($"Bird watching: level {after}.");
				}
				BirdWatchingExtras.Spotted(bird.Experience);
				return;
			}
		}

		private static void Load(string account) {
			_account = account;
			_experience = 0;
			_progress = 0;
			LastSighting = null;
			Array.Clear(Spotted, 0, Spotted.Length);
			_dirty = false;
			_nextSave = Time.unscaledTime + SaveEvery;
			try {
				var file = FileFor(account);
				if (!File.Exists(file)) return;
				foreach (var line in File.ReadAllLines(file)) {
					var split = line.IndexOf('=');
					if (split <= 0) continue;
					var key = line.Substring(0, split).Trim();
					var value = line.Substring(split + 1).Trim();
					if (key == "experience") {
						if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var experience))
							_experience = Math.Max(0, experience);
						continue;
					}
					if (!key.StartsWith("bird.")) continue;
					var name = key.Substring(5);
					for (var i = 0; i < Birds.Length; i++) {
						if (Birds[i].Name != name) continue;
						if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
							Spotted[i] = Math.Max(0, count);
					}
				}
			} catch (Exception e) {
				IdleLog.Warn("Bird watching: couldn't read the saved progress: " + e.Message);
			}
		}

		/// <summary>Writes the progress to disk, if there is anything new.</summary>
		public static void Save() {
			if (_account == null || !_dirty) return;
			_dirty = false;
			_nextSave = Time.unscaledTime + SaveEvery;
			try {
				Directory.CreateDirectory(Folder);
				var text = new StringBuilder();
				text.Append("experience=").Append(_experience.ToString(CultureInfo.InvariantCulture)).Append('\n');
				for (var i = 0; i < Birds.Length; i++)
					if (Spotted[i] > 0)
						text.Append("bird.").Append(Birds[i].Name).Append('=')
							.Append(Spotted[i].ToString(CultureInfo.InvariantCulture)).Append('\n');
				var file = FileFor(_account);
				var temp = file + ".tmp";
				File.WriteAllText(temp, text.ToString());
				if (File.Exists(file)) File.Delete(file);
				File.Move(temp, file);
			} catch (Exception e) {
				IdleLog.Warn("Bird watching: couldn't save the progress: " + e.Message);
			}
		}

		/// <summary>Back at the login screen: save, and forget whose progress this was.</summary>
		public static void LoggedOut() {
			Save();
			_account = null;
			Idle = false;
			_lastLook = -1f;
		}
	}
}
