using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Combat;
using IdlePlus.Utilities;
using Player;
using UnityEngine;

namespace IdlePlus.Patches.UI {

	/// <summary>
	/// Running counts kept on this computer from the day the mod first saw the
	/// character: gold in and out, enemies killed, and boss and raid clears.
	/// Worked out only from what the game already shows; nothing is asked of the server.
	/// </summary>
	public static class Tallies {

		private static string _for;
		private static string _since;
		private static double _in, _out, _away, _lastGold = -1;
		private static long _kills, _clearsBase = -1, _clearsNow;
		private static int _sessionKills = -1;
		private static bool _dirty, _firstReading;
		private static float _next, _saveAt;
		private static CombatKillGoalCounter _counter;

		/// <summary>Kills the game's fight counter doesn't show, such as those in the Arcane Tower.</summary>
		internal static void AddKills(long count) {
			if (count <= 0 || _for == null) return;
			_kills += count; _dirty = true;
		}

		private static string FileFor(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "tallies-" + safe + ".txt");
		}

		private static double Number(string text) =>
			double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

		private static void Load(string name) {
			_for = name;
			_since = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
			_in = _out = _away = 0; _kills = 0; _clearsBase = -1; _lastGold = -1; _sessionKills = -1;
			_firstReading = true;
			var text = SharedFiles.ReadAllText(FileFor(name));
			if (text == null) { _dirty = true; return; }
			foreach (var line in text.Split('\n')) {
				var split = line.IndexOf('=');
				if (split <= 0) continue;
				var key = line.Substring(0, split).Trim();
				var value = line.Substring(split + 1).Trim();
				if (key == "since") _since = value;
				else if (key == "in") _in = Number(value);
				else if (key == "out") _out = Number(value);
				else if (key == "away") _away = Number(value);
				else if (key == "gold") _lastGold = Number(value);
				else if (key == "kills") _kills = (long)Number(value);
				else if (key == "clearsBase") _clearsBase = (long)Number(value);
			}
		}

		private static void Save() {
			var c = CultureInfo.InvariantCulture;
			SharedFiles.WriteAllText(FileFor(_for),
				"since=" + _since + "\nin=" + _in.ToString("0", c) + "\nout=" + _out.ToString("0", c) + "\naway=" + _away.ToString("0", c) +
				"\ngold=" + _lastGold.ToString("0", c) + "\nkills=" + _kills + "\nclearsBase=" + _clearsBase);
			_dirty = false;
		}

		public static void Tick() {
			if (Time.unscaledTime < _next) return;
			_next = Time.unscaledTime + 1f;
			var data = PlayerData.Instance;
			if (data == null || string.IsNullOrEmpty(data.Username) || data.Inventory == null) return;
			if (_for != data.Username) Load(data.Username);

			var gold = Math.Floor(Il2CppSystem.Decimal.ToDouble(data.Inventory.Gold));
			if (_lastGold >= 0 && gold != _lastGold) {
				var change = gold - _lastGold;
				// The first reading after a launch is what happened while the game was closed: only the net is known.
				if (_firstReading) _away += change;
				else if (change > 0) _in += change;
				else _out -= change;
				_dirty = true;
			}
			if (_lastGold < 0) _dirty = true;
			_lastGold = gold;
			_firstReading = false;

			// Kills: the game counts them for the fight in progress; the count starts over with each fight.
			if (_counter == null)
				foreach (var found in Resources.FindObjectsOfTypeAll<CombatKillGoalCounter>())
					if (found != null && found.gameObject.scene.IsValid()) { _counter = found; break; }
			var tracker = _counter != null ? _counter._tracker : null;
			if (tracker != null) {
				var now = tracker.EnemiesKilled;
				if (_sessionKills >= 0 && now > _sessionKills) { _kills += now - _sessionKills; _dirty = true; }
				_sessionKills = now;
			}

			// Boss, raid and tower clears: the game's own lifetime counts, measured from the first time seen.
			var stats = data.Stats;
			var counts = stats != null ? stats._completionCounts : null;
			if (counts != null) {
				long total = 0;
				foreach (var pair in counts) total += pair.Value;
				_clearsNow = total;
				if (_clearsBase < 0) { _clearsBase = total; _dirty = true; }
			}

			if (_dirty && _saveAt <= 0) _saveAt = Time.unscaledTime + 20f;
			if (_dirty && Time.unscaledTime >= _saveAt) { _saveAt = 0; Save(); }
		}

		private static string Gold(double value) => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);

		/// <summary>The Planner's page.</summary>
		public static string Page(List<string> lines) {
			if (_for == null) { lines.Add("Nothing counted yet."); return ""; }
			const string good = "#7CD67C", warn = "#F0B44C", dim = "#9AA3B2";
			lines.Add($"<b>{_for}</b>, counted since <b>{_since}</b> <color={dim}>(the day Idle Plus first kept count on this computer)</color>");
			lines.Add("");
			lines.Add("<b>Gold</b>");
			lines.Add($"      Earned while playing: <color={good}><b>{Gold(_in)}</b></color>");
			lines.Add($"      Spent while playing: <color={warn}><b>{Gold(_out)}</b></color>");
			lines.Add($"      Net while the game was closed: <b>{(_away >= 0 ? "+" : "-")}{Gold(Math.Abs(_away))}</b>");
			var net = _in - _out + _away;
			lines.Add($"      Net in all: <color={(net >= 0 ? good : warn)}><b>{(net >= 0 ? "+" : "-")}{Gold(Math.Abs(net))}</b></color>");
			lines.Add("");
			lines.Add("<b>Combat</b>");
			lines.Add($"      Enemies killed with the game open: <b>{_kills.ToString("N0", CultureInfo.InvariantCulture)}</b>");
			if (_clearsBase >= 0)
				lines.Add($"      Boss, raid and tower clears: <b>{Math.Max(0, _clearsNow - _clearsBase).ToString("N0", CultureInfo.InvariantCulture)}</b> <color={dim}>({_clearsNow.ToString("N0", CultureInfo.InvariantCulture)} in all, by the game's own count)</color>");
			return "Counted on this computer only, from the gold and kill figures the game shows. Gold put into the clan vault or the invocation coffer counts as spent, " +
			       "and taking it back as earned. Kills made while the game is closed are not seen. Nothing from before the first day can be known.";
		}
	}
}
