using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace IdlePlus.Update {

	/// <summary>A release of the mod found on GitHub.</summary>
	public class UpdateInfo {
		public string Version;     // "2.5.0"
		public string Notes;       // the release's description, plain text
		public string DownloadUrl; // the IdlePlus-x.y.z.zip of that release
		public string Sha256;      // of that zip, when GitHub provides it
	}

	/// <summary>
	/// Finding, downloading and installing a newer version of the mod. Nothing
	/// here touches the game or its interface, so it can be tested on its own.
	///
	/// Only ever talks to this mod's own releases on GitHub, over https, and
	/// only installs a file that matches the fingerprint GitHub lists for it.
	/// </summary>
	public static class UpdateCore {

		public const string Repository = "Tokerot/IdlePlus";
		private const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
		private const string DownloadPrefix = "https://github.com/" + Repository + "/releases/download/";
		private const int MaxDownloadBytes = 20 * 1024 * 1024;

		private static readonly HttpClient Http = CreateClient();

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-Updater");
			client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
			return client;
		}

		/// <summary>The latest release if it is newer than <paramref name="currentVersion"/>, otherwise null.</summary>
		public static async Task<UpdateInfo> FindNewer(string currentVersion) {
			var json = await Http.GetStringAsync(LatestUrl).ConfigureAwait(false);
			var info = Parse(json);
			if (info == null) return null;
			return IsNewer(info.Version, currentVersion) ? info : null;
		}

		public static UpdateInfo Parse(string json) {
			var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})\"");
			if (!tag.Success) return null;
			var info = new UpdateInfo { Version = tag.Groups[1].Value };

			// The asset named IdlePlus-<version>.zip, then its fingerprint and address.
			var asset = Regex.Match(json, "\"name\"\\s*:\\s*\"IdlePlus-[0-9.]+\\.zip\"");
			if (!asset.Success) return null;
			var rest = json.Substring(asset.Index);
			var url = Regex.Match(rest, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"");
			if (!url.Success || !url.Groups[1].Value.StartsWith(DownloadPrefix, StringComparison.Ordinal)) return null;
			info.DownloadUrl = url.Groups[1].Value;
			var digest = Regex.Match(rest.Substring(0, url.Index), "\"digest\"\\s*:\\s*\"sha256:([0-9a-fA-F]{64})\"");
			if (digest.Success) info.Sha256 = digest.Groups[1].Value.ToLowerInvariant();

			var body = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
			info.Notes = body.Success ? PlainText(body.Groups[1].Value) : "";
			return info;
		}

		public static bool IsNewer(string candidate, string current) {
			// A debug build is called "2.5.0-DEBUG".
			var dash = (current ?? "").IndexOf('-');
			if (dash > 0) current = current.Substring(0, dash);
			return Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && a > b;
		}

		// JSON text to something readable: undo the escapes, drop the markdown marks.
		private static string PlainText(string escaped) {
			var text = new StringBuilder();
			for (var i = 0; i < escaped.Length; i++) {
				var c = escaped[i];
				if (c != '\\' || i + 1 >= escaped.Length) { text.Append(c); continue; }
				var next = escaped[++i];
				if (next == 'n') text.Append('\n');
				else if (next == 'r' || next == 't') text.Append(' ');
				else if (next == 'u' && i + 4 < escaped.Length) {
					if (int.TryParse(escaped.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out var code))
						text.Append((char)code);
					i += 4;
				} else text.Append(next);
			}
			var result = text.ToString();
			result = Regex.Replace(result, "\\[([^\\]]+)\\]\\([^)]*\\)", "$1"); // [text](link)
			result = Regex.Replace(result, "(?m)^#+\\s*", "");                // ## heading
			result = result.Replace("**", "").Replace("`", "").Replace("<", "").Replace(">", "");
			result = Regex.Replace(result, "\n{3,}", "\n\n").Trim();
			// The install instructions don't apply when the mod installs it itself.
			var install = result.IndexOf("\nInstall\n", StringComparison.Ordinal);
			if (install > 0) result = result.Substring(0, install).Trim();
			return result;
		}

		/// <summary>Download the release and return the new IdlePlus.dll from it.</summary>
		public static async Task<byte[]> Download(UpdateInfo info) {
			if (info == null || info.DownloadUrl == null || !info.DownloadUrl.StartsWith(DownloadPrefix, StringComparison.Ordinal))
				throw new InvalidOperationException("The download address isn't one of this mod's releases.");
			if (string.IsNullOrEmpty(info.Sha256))
				throw new InvalidOperationException("GitHub gave no fingerprint for the download, so it can't be checked.");

			byte[] zip;
			using (var response = await Http.GetAsync(info.DownloadUrl).ConfigureAwait(false)) {
				response.EnsureSuccessStatusCode();
				var length = response.Content.Headers.ContentLength;
				if (length.HasValue && length.Value > MaxDownloadBytes) throw new InvalidOperationException("The download is too large.");
				zip = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
			}
			if (zip.Length > MaxDownloadBytes) throw new InvalidOperationException("The download is too large.");

			string actual;
			using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
			if (actual != info.Sha256) throw new InvalidOperationException("The download doesn't match its fingerprint.");

			using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read)) {
				foreach (var entry in archive.Entries) {
					if (!string.Equals(entry.FullName, "IdlePlus.dll", StringComparison.OrdinalIgnoreCase)) continue;
					if (entry.Length < 50 * 1024 || entry.Length > MaxDownloadBytes)
						throw new InvalidOperationException("The file in the download has an unexpected size.");
					using (var stream = entry.Open())
					using (var memory = new MemoryStream()) {
						stream.CopyTo(memory);
						var dll = memory.ToArray();
						if (dll.Length < 2 || dll[0] != 'M' || dll[1] != 'Z')
							throw new InvalidOperationException("The file in the download isn't a program file.");
						return dll;
					}
				}
			}
			throw new InvalidOperationException("The download doesn't contain IdlePlus.dll.");
		}

		/// <summary>
		/// Put the new file in place. The running game keeps using the old one,
		/// which is moved aside (Windows allows that while it is in use) and
		/// removed the next time the game starts.
		/// </summary>
		public static void Install(byte[] dll, string dllPath) {
			if (!File.Exists(dllPath)) throw new FileNotFoundException("Couldn't find the installed mod.", dllPath);
			var temp = dllPath + ".new";
			var old = dllPath + ".old";
			File.WriteAllBytes(temp, dll);

			try { if (File.Exists(old)) File.Delete(old); }
			catch { old = dllPath + "." + DateTime.UtcNow.Ticks + ".old"; }

			File.Move(dllPath, old);
			try {
				File.Move(temp, dllPath);
			} catch {
				// Put the old one back so the mod is never left missing.
				try { File.Move(old, dllPath); } catch { /* nothing more we can do */ }
				throw;
			}
		}

		/// <summary>Remove what earlier updates moved aside.</summary>
		public static void CleanUp(string dllPath) {
			try {
				var folder = Path.GetDirectoryName(dllPath);
				var name = Path.GetFileName(dllPath);
				if (folder == null || !Directory.Exists(folder)) return;
				foreach (var file in Directory.GetFiles(folder, name + "*.old")) {
					try { File.Delete(file); } catch { /* still used by another game window */ }
				}
				var temp = dllPath + ".new";
				if (File.Exists(temp)) try { File.Delete(temp); } catch { /* ignore */ }
			} catch { /* cleaning up is optional */ }
		}
	}
}
