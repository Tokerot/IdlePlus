using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using IdlePlus.Utilities;

namespace IdlePlus.Webhooks {

	/// <summary>
	/// With several game windows open, every window in the same clan or party
	/// is told about the same thing. This makes sure it is only reported once.
	///
	/// The windows share a small file listing what was reported in the last
	/// few seconds. Each window counts how many times it has seen a report; it
	/// only sends its Nth sighting if fewer than N were sent so far. That way
	/// one event seen by three windows is sent once, while the same thing
	/// really happening twice in a row is still sent twice.
	/// </summary>
	public static class ReportOnce {

		private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
		private static readonly Dictionary<string, KeyValuePair<int, DateTime>> Seen =
			new Dictionary<string, KeyValuePair<int, DateTime>>();
		private static readonly char[] Separators = { ',', '[', ']', '{', '}', '\n' };
		private static bool _loggedError;

		private static string SharedFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "webhook-recent.txt");

		/// <summary>
		/// True if this window should report it, false if another window already did.
		/// </summary>
		/// <param name="description">Everything that makes the report what it is. Order of its parts doesn't matter.</param>
		public static bool Claim(string description) {
			try {
				var key = Key(description);
				var now = DateTime.UtcNow;

				var sighting = 1;
				if (Seen.TryGetValue(key, out var seen) && now - seen.Value < Window) sighting = seen.Key + 1;
				if (Seen.Count > 500) Seen.Clear();
				Seen[key] = new KeyValuePair<int, DateTime>(sighting, now);

				using (var file = Open()) {
					// Couldn't get the file: better a double report than a lost one.
					if (file == null) return true;

					var entries = new Dictionary<string, KeyValuePair<int, DateTime>>();
					using (var reader = new StreamReader(file, Encoding.ASCII, false, 1024, true)) {
						string line;
						while ((line = reader.ReadLine()) != null) {
							var parts = line.Split('|');
							if (parts.Length != 3) continue;
							if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)) continue;
							if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)) continue;
							var time = new DateTime(ticks, DateTimeKind.Utc);
							if (now - time < Window && time <= now.AddSeconds(5)) entries[parts[0]] = new KeyValuePair<int, DateTime>(count, time);
						}
					}

					var sent = entries.TryGetValue(key, out var entry) ? entry.Key : 0;
					var claim = sent < sighting;
					if (claim) entries[key] = new KeyValuePair<int, DateTime>(sighting, now);

					var text = new StringBuilder();
					foreach (var pair in entries)
						text.Append(pair.Key).Append('|').Append(pair.Value.Key.ToString(CultureInfo.InvariantCulture)).Append('|')
							.Append(pair.Value.Value.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
					var bytes = Encoding.ASCII.GetBytes(text.ToString());
					file.SetLength(0);
					file.Position = 0;
					file.Write(bytes, 0, bytes.Length);
					return claim;
				}
			} catch (Exception e) {
				if (!_loggedError) {
					_loggedError = true;
					IdleLog.Warn("Couldn't check whether another game window already reported something: " + e.Message);
				}
				return true;
			}
		}

		// Only one window may read and update the file at a time.
		private static FileStream Open() {
			for (var attempt = 0; attempt < 20; attempt++) {
				try {
					return new FileStream(SharedFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
				} catch (IOException) {
					Thread.Sleep(10);
				}
			}
			return null;
		}

		// Windows can list the same players or items in a different order, so
		// the parts are sorted before being turned into a short fingerprint.
		private static string Key(string description) {
			var parts = (description ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries);
			Array.Sort(parts, StringComparer.Ordinal);
			using (var sha = SHA1.Create()) {
				var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", parts)));
				var text = new StringBuilder();
				for (var i = 0; i < 12; i++) text.Append(hash[i].ToString("x2"));
				return text.ToString();
			}
		}
	}
}
