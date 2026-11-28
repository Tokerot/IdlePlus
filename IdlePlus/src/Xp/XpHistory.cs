using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace IdlePlus.Xp {

	/// <summary>
	/// Remembers how much experience each skill had over the last day or so,
	/// so the experience gained in a period can be worked out, and keeps track
	/// of "sessions": stretches of training a skill without a real break.
	///
	/// Nothing here knows about the game, it is only given "skill X has this
	/// much experience now", so it can be tested on its own.
	/// </summary>
	public class XpHistory {

		/// <summary>A pause longer than this ends a session. Switching task within a skill is much shorter.</summary>
		public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(5);
		public static readonly TimeSpan Keep = TimeSpan.FromHours(26);
		private static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(60);

		private struct Sample {
			public DateTime Time;
			public double Xp;
		}

		private class Track {
			public readonly List<Sample> Samples = new List<Sample>();
			public double Xp;                 // at LastSeen
			public DateTime LastSeen;
			public DateTime SessionStart;     // MinValue: no session yet
			public double SessionStartXp;
			public DateTime LastGain;
			public bool SeenSinceLoad;        // false until the first look after loading from file
		}

		public class SessionInfo {
			public bool Active;
			public double Gained;
			public TimeSpan Duration;
			public TimeSpan EndedAgo;
		}

		private readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
		public bool Dirty { get; private set; }

		/// <summary>Tell the history what a skill's experience is right now.</summary>
		public void Observe(int skill, double xp, DateTime now) {
			if (!_tracks.TryGetValue(skill, out var track)) {
				track = new Track { Xp = xp, LastSeen = now, SeenSinceLoad = true };
				track.Samples.Add(new Sample { Time = now, Xp = xp });
				_tracks[skill] = track;
				Dirty = true;
				return;
			}

			var firstLookAfterLoad = !track.SeenSinceLoad;
			track.SeenSinceLoad = true;

			if (xp > track.Xp + 0.0001) {
				// While the game was closed the character kept working: if the session was
				// still going when we last looked, what was gained since belongs to it.
				var alive = track.SessionStart != DateTime.MinValue &&
				            (firstLookAfterLoad ? track.LastSeen - track.LastGain : now - track.LastGain) <= SessionGap;
				if (!alive) {
					track.SessionStart = firstLookAfterLoad ? track.LastSeen : now;
					track.SessionStartXp = track.Xp;
				}
				track.LastGain = now;

				var last = track.Samples[track.Samples.Count - 1];
				// Mark where the flat stretch before this gain ended, so a quiet
				// hour isn't read as slow steady progress.
				if (track.LastSeen - last.Time >= SampleEvery) {
					track.Samples.Add(new Sample { Time = track.LastSeen, Xp = track.Xp });
					last = track.Samples[track.Samples.Count - 1];
				}
				if (now - last.Time >= SampleEvery) track.Samples.Add(new Sample { Time = now, Xp = xp });
				track.Xp = xp;
				Dirty = true;
			} else if (xp < track.Xp - 0.0001) {
				// Shouldn't happen (another character under the same name?): start over.
				track.Samples.Clear();
				track.Samples.Add(new Sample { Time = now, Xp = xp });
				track.Xp = xp;
				track.SessionStart = DateTime.MinValue;
				Dirty = true;
			}
			track.LastSeen = now;

			// Forget what is too old, but keep one point from before the window.
			var cutoff = now - Keep;
			while (track.Samples.Count > 2 && track.Samples[1].Time < cutoff) track.Samples.RemoveAt(0);
		}

		/// <summary>
		/// Experience gained in the last <paramref name="period"/>. <paramref name="covered"/>
		/// is how much of that period we actually have history for.
		/// </summary>
		public double Gained(int skill, TimeSpan period, DateTime now, out TimeSpan covered) {
			covered = TimeSpan.Zero;
			if (!_tracks.TryGetValue(skill, out var track) || track.Samples.Count == 0) return 0;
			var from = now - period;
			var first = track.Samples[0];
			if (from <= first.Time) {
				covered = now - first.Time;
				return Math.Max(0, track.Xp - first.Xp);
			}
			covered = period;
			return Math.Max(0, track.Xp - XpAt(track, from, now));
		}

		// Between two points the experience is assumed to have grown evenly.
		private static double XpAt(Track track, DateTime time, DateTime now) {
			var samples = track.Samples;
			for (var i = samples.Count - 1; i >= 0; i--) {
				if (samples[i].Time > time) continue;
				var a = samples[i];
				var b = i + 1 < samples.Count ? samples[i + 1] : new Sample { Time = now, Xp = track.Xp };
				var span = (b.Time - a.Time).TotalSeconds;
				if (span <= 0) return a.Xp;
				var part = Math.Min(1, Math.Max(0, (time - a.Time).TotalSeconds / span));
				return a.Xp + (b.Xp - a.Xp) * part;
			}
			return samples[0].Xp;
		}

		/// <summary>The current session, or the last one if the skill isn't being trained now. Null if there never was one.</summary>
		public SessionInfo Session(int skill, DateTime now) {
			if (!_tracks.TryGetValue(skill, out var track) || track.SessionStart == DateTime.MinValue) return null;
			var active = now - track.LastGain <= SessionGap;
			var end = active ? now : track.LastGain;
			return new SessionInfo {
				Active = active,
				Gained = Math.Max(0, track.Xp - track.SessionStartXp),
				Duration = end > track.SessionStart ? end - track.SessionStart : TimeSpan.Zero,
				EndedAgo = active ? TimeSpan.Zero : now - track.LastGain
			};
		}

		#region Saving

		private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
		private static string N(DateTime value) => value.Ticks.ToString(CultureInfo.InvariantCulture);

		public string Serialize() {
			var text = new StringBuilder();
			foreach (var pair in _tracks) {
				var track = pair.Value;
				text.Append("T|").Append(pair.Key).Append('|').Append(N(track.Xp)).Append('|').Append(N(track.LastSeen)).Append('|')
					.Append(N(track.SessionStart)).Append('|').Append(N(track.SessionStartXp)).Append('|').Append(N(track.LastGain)).Append('\n');
				foreach (var sample in track.Samples)
					text.Append("P|").Append(pair.Key).Append('|').Append(N(sample.Time)).Append('|').Append(N(sample.Xp)).Append('\n');
			}
			Dirty = false;
			return text.ToString();
		}

		public static XpHistory Parse(string text) {
			var history = new XpHistory();
			if (string.IsNullOrEmpty(text)) return history;
			foreach (var line in text.Split('\n')) {
				try {
					var parts = line.Trim().Split('|');
					if (parts.Length == 7 && parts[0] == "T") {
						history._tracks[int.Parse(parts[1], CultureInfo.InvariantCulture)] = new Track {
							Xp = double.Parse(parts[2], CultureInfo.InvariantCulture),
							LastSeen = Time(parts[3]),
							SessionStart = Time(parts[4]),
							SessionStartXp = double.Parse(parts[5], CultureInfo.InvariantCulture),
							LastGain = Time(parts[6]),
							SeenSinceLoad = false
						};
					} else if (parts.Length == 4 && parts[0] == "P") {
						if (!history._tracks.TryGetValue(int.Parse(parts[1], CultureInfo.InvariantCulture), out var track)) continue;
						track.Samples.Add(new Sample { Time = Time(parts[2]), Xp = double.Parse(parts[3], CultureInfo.InvariantCulture) });
					}
				} catch { /* a damaged line, skip it */ }
			}
			// A skill with no points is of no use.
			var empty = new List<int>();
			foreach (var pair in history._tracks) if (pair.Value.Samples.Count == 0) empty.Add(pair.Key);
			foreach (var key in empty) history._tracks.Remove(key);
			return history;
		}

		private static DateTime Time(string ticks) =>
			new DateTime(long.Parse(ticks, CultureInfo.InvariantCulture), DateTimeKind.Utc);

		#endregion
	}
}
