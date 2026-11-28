using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using IdlePlus.Utilities;

namespace IdlePlus.Patches.Profile {

	public class AccountWealth {
		public string Username;
		public long Wealth;
		public DateTime SavedUtc;
	}

	/// <summary>
	/// Remembers the last known total wealth of each default game mode account,
	/// so any of them can show the others and a combined total. Every account
	/// has its own small file in <c>plugins/IdlePlus/wealth</c>, so several game
	/// windows never write to the same file.
	/// </summary>
	public static class AccountWealthStore {

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "wealth");

		private static string FileFor(string username) {
			var safe = new System.Text.StringBuilder();
			foreach (var c in username.ToLowerInvariant())
				safe.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
			return Path.Combine(Folder, safe + ".txt");
		}

		public static void Save(string username, long wealth) {
			if (string.IsNullOrEmpty(username)) return;
			try {
				var text = string.Join("\n", username, wealth.ToString(CultureInfo.InvariantCulture),
					DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
				SharedFiles.WriteAllText(FileFor(username), text);
			} catch (Exception e) {
				IdleLog.Warn($"Couldn't save the wealth of {username}: {e.Message}");
			}
		}

		/// <summary>Every saved account, read fresh from disk.</summary>
		public static List<AccountWealth> LoadAll() {
			var result = new List<AccountWealth>();
			try {
				if (!Directory.Exists(Folder)) return result;
				foreach (var file in Directory.GetFiles(Folder, "*.txt")) {
					var text = SharedFiles.ReadAllText(file);
					if (text == null) continue;
					var lines = text.Split('\n');
					if (lines.Length < 3) continue;
					if (!long.TryParse(lines[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var wealth)) continue;
					if (!long.TryParse(lines[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)) continue;
					result.Add(new AccountWealth {
						Username = lines[0].Trim(), Wealth = wealth, SavedUtc = new DateTime(ticks, DateTimeKind.Utc)
					});
				}
			} catch (Exception e) {
				IdleLog.Warn($"Couldn't read the saved account wealth: {e.Message}");
			}
			result.Sort((a, b) => string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase));
			return result;
		}

		public static string Age(DateTime savedUtc) {
			var age = DateTime.UtcNow - savedUtc;
			if (age.TotalMinutes < 3) return "just now";
			if (age.TotalHours < 1) return (int)age.TotalMinutes + "m ago";
			if (age.TotalDays < 1) return (int)age.TotalHours + "h ago";
			return (int)age.TotalDays + "d ago";
		}
	}
}
