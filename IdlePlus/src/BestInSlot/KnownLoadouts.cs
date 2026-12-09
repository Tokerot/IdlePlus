using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using IdlePlus.Utilities;
using Player;
using Popups;
using UnityEngine;

namespace IdlePlus.BestInSlot {

	/// <summary>
	/// The last known state of things the game only shows once a screen has been opened: the
	/// skilling loadouts (each is only loaded when chosen), which loadout each skill auto-equips,
	/// and the combat loadouts. They are watched while their screens are open and kept in a file
	/// for each character, so they are there on the next launch. Nothing is asked of the server.
	/// </summary>
	public static class KnownLoadouts {

		public class Loadout {
			public string Name = "";
			public HashSet<int> Items = new HashSet<int>();
		}

		/// <summary>Skilling loadouts by their place in the game's list.</summary>
		public static readonly SortedDictionary<int, Loadout> Skilling = new SortedDictionary<int, Loadout>();
		/// <summary>Combat loadouts.</summary>
		public static readonly List<Loadout> Combat = new List<Loadout>();
		/// <summary>The loadout each kind of task auto-equips, by the task kind's name.</summary>
		public static readonly Dictionary<string, string> Assigned = new Dictionary<string, string>();
		/// <summary>How many skilling loadouts the game lists, with or without known contents.</summary>
		public static int SkillingListed { get; private set; }

		private static string _loadedFor, _saved = "";
		private static float _nextLook;
		private static bool _loggedError;

		private static string FileFor(string name) {
			var safe = new StringBuilder();
			foreach (var c in name ?? "") safe.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
			return System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "known-loadouts-" + safe + ".txt");
		}

		private static string Clean(string text) => (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace("\r", "").Trim();

		private static string Write() {
			var text = new StringBuilder("v1\n");
			text.Append("N\t").Append(SkillingListed).Append('\n');
			foreach (var pair in Skilling)
				text.Append("S\t").Append(pair.Key).Append('\t').Append(Clean(pair.Value.Name)).Append('\t').Append(Ids(pair.Value.Items)).Append('\n');
			foreach (var loadout in Combat)
				text.Append("C\t").Append(Clean(loadout.Name)).Append('\t').Append(Ids(loadout.Items)).Append('\n');
			var kinds = new List<string>(Assigned.Keys);
			kinds.Sort(StringComparer.Ordinal);
			foreach (var kind in kinds) text.Append("A\t").Append(kind).Append('\t').Append(Clean(Assigned[kind])).Append('\n');
			return text.ToString();
		}

		private static string Ids(HashSet<int> items) {
			var ids = new List<int>(items);
			ids.Sort();
			return string.Join(",", ids);
		}

		private static HashSet<int> Parse(string ids) {
			var items = new HashSet<int>();
			foreach (var part in (ids ?? "").Split(','))
				if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) items.Add(id);
			return items;
		}

		private static void Load(string username) {
			_loadedFor = username;
			Skilling.Clear(); Combat.Clear(); Assigned.Clear(); SkillingListed = 0;
			var saved = SharedFiles.ReadAllText(FileFor(username));
			if (!string.IsNullOrEmpty(saved) && saved.StartsWith("v1\n"))
				foreach (var line in saved.Split('\n')) {
					var f = line.Split('\t');
					if (f[0] == "N" && f.Length >= 2 && int.TryParse(f[1], out var listed)) SkillingListed = listed;
					else if (f[0] == "S" && f.Length >= 4 && int.TryParse(f[1], out var index)) Skilling[index] = new Loadout { Name = f[2], Items = Parse(f[3]) };
					else if (f[0] == "C" && f.Length >= 3) Combat.Add(new Loadout { Name = f[1], Items = Parse(f[2]) });
					else if (f[0] == "A" && f.Length >= 3) Assigned[f[1]] = f[2];
				}
			_saved = Write();
			IdleLog.Info($"Known loadouts: {Skilling.Count} skilling, {Combat.Count} combat and {Assigned.Count} skill settings remembered for {username}.");
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _nextLook) return;
			_nextLook = Time.unscaledTime + 1f;
			try {
				var data = PlayerData.Instance;
				if (data == null || string.IsNullOrEmpty(data.Username)) return;
				if (_loadedFor != data.Username) Load(data.Username);

				// Combat loadouts: the game has them all once their screen has been opened.
				var store = data.CombatLoadouts;
				var live = store != null ? store.Loadouts : null;
				if (live != null && live.Count > 0) {
					Combat.Clear();
					foreach (var pair in live) {
						var loadout = pair.Value;
						if (loadout == null || loadout.Items == null) continue;
						var known = new Loadout { Name = Clean(loadout.Name) };
						for (var i = 0; i < loadout.Items.Count; i++) known.Items.Add(loadout.Items[i]);
						Combat.Add(known);
					}
				}

				// Skilling loadouts: names for all of them, contents for those chosen so far.
				foreach (var popup in Resources.FindObjectsOfTypeAll<LoadoutsPopup>()) {
					if (popup == null || !popup.gameObject.scene.IsValid() || !popup.gameObject.activeInHierarchy) continue;
					var names = popup._loadoutNames;
					// How many the player has: the list's own entries (the names can run longer).
					var listed = 0;
					// The game adds the names again every time the popup opens, so their count can't be used.
					try { if (popup._loadouts != null) listed = popup._loadouts.Count; } catch { /* by the names below */ }
					if (names != null && names.Count > 0) {
						if (listed <= 0 || listed > names.Count) listed = names.Count;
						SkillingListed = listed;
						foreach (var index in new List<int>(Skilling.Keys))
							if (index >= names.Count) Skilling.Remove(index);
							else Skilling[index].Name = Clean(names[index]);
					}
					var sets = popup._loadouts;
					if (sets != null)
						foreach (var pair in sets) {
							var items = new HashSet<int>();
							if (pair.Value != null) foreach (var item in pair.Value) if (item != null) items.Add(item.ItemId);
							// An empty set may only mean "not loaded yet", unless it is the one on screen.
							if (items.Count == 0 && pair.Key != popup._activeLoadoutIndex) continue;
							var name = names != null && pair.Key >= 0 && pair.Key < names.Count ? Clean(names[pair.Key]) : "Loadout " + (pair.Key + 1);
							Skilling[pair.Key] = new Loadout { Name = name, Items = items };
						}
					break;
				}

				// Which loadout each skill auto-equips, while that screen is open.
				foreach (var config in Resources.FindObjectsOfTypeAll<LoadoutsTaskConfigurationPopup>()) {
					if (config == null || !config.gameObject.scene.IsValid() || !config.gameObject.activeInHierarchy) continue;
					var entries = config._instantiedEntries;
					if (entries == null) break;
					foreach (var pair in entries) {
						if (pair.Value == null || pair.Value._loadoutDropdown == null) continue;
						string chosen = null;
						try { chosen = pair.Value._loadoutDropdown.GetCurrentlySelectedItemName; } catch { /* none */ }
						if (chosen != null) Assigned[pair.Key.ToString()] = Clean(chosen);
					}
					break;
				}

				var now = Write();
				if (now == _saved) return;
				_saved = now;
				SharedFiles.WriteAllText(FileFor(data.Username), now);
				IdleLog.Info($"Known loadouts: saved {Skilling.Count} of {SkillingListed} skilling, {Combat.Count} combat, {Assigned.Count} skill settings.");
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Known loadouts could not be kept.", e);
			}
		}
	}
}
