using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace IdlePlus.TexturePack {

	/// <summary>A texture pack that can be downloaded.</summary>
	public class CatalogPack {
		public string Name, Author = "", Description = "", Url, Sha256;
		public int Version;
		public long Size;
	}

	/// <summary>
	/// The list of texture packs that can be downloaded from the mod's GitHub
	/// page, and downloading and installing one. Nothing here touches the
	/// game, so it can be tested on its own.
	///
	/// A pack is only ever downloaded from the mod's own GitHub releases, must
	/// match the fingerprint in the list, and only its pictures and text files
	/// are unpacked, inside the texture packs folder.
	/// </summary>
	public static class PackCatalog {

		public const string ListUrl = "https://raw.githubusercontent.com/Tokerot/IdlePlus/master/texture-packs.txt";
		private const string DownloadPrefix = "https://github.com/Tokerot/IdlePlus/releases/download/";
		private const long MaxZipBytes = 300L * 1024 * 1024;
		private const long MaxUnpackedBytes = 800L * 1024 * 1024;
		private const int MaxFiles = 20000;
		private const string VersionEntry = "version=";

		private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".txt" };
		private static readonly HttpClient Http = CreateClient();

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-TexturePacks");
			return client;
		}

		public static async Task<List<CatalogPack>> Fetch() {
			return Parse(await Http.GetStringAsync(ListUrl).ConfigureAwait(false));
		}

		/// <summary>
		/// The list is plain text: a [Pack name] line, then key=value lines
		/// (author, version, description, url, sha256, size).
		/// </summary>
		public static List<CatalogPack> Parse(string text) {
			var packs = new List<CatalogPack>();
			CatalogPack current = null;
			foreach (var raw in (text ?? "").Split('\n')) {
				var line = raw.Trim();
				if (line.Length == 0 || line.StartsWith("#")) continue;
				if (line.StartsWith("[") && line.EndsWith("]")) {
					current = new CatalogPack { Name = line.Substring(1, line.Length - 2).Trim() };
					packs.Add(current);
					continue;
				}
				var split = line.IndexOf('=');
				if (current == null || split <= 0) continue;
				string key = line.Substring(0, split).Trim().ToLowerInvariant(), value = line.Substring(split + 1).Trim();
				switch (key) {
					case "author": current.Author = value; break;
					case "description": current.Description = value; break;
					case "url": current.Url = value; break;
					case "sha256": current.Sha256 = value.ToLowerInvariant(); break;
					case "version": int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out current.Version); break;
					case "size": long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out current.Size); break;
				}
			}
			// Only keep packs that can actually be fetched and checked.
			packs.RemoveAll(pack => string.IsNullOrEmpty(pack.Name) || pack.Version <= 0 || pack.Sha256 == null ||
			                        pack.Sha256.Length != 64 || pack.Url == null ||
			                        !pack.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal));
			return packs;
		}

		/// <summary>The installed packs: name to version (0 for one that wasn't downloaded from the list).</summary>
		public static Dictionary<string, int> Installed(string packsFolder) {
			var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			if (!Directory.Exists(packsFolder)) return result;
			foreach (var folder in Directory.GetDirectories(packsFolder)) {
				if (Path.GetFileName(folder).StartsWith(".")) continue;
				var pack = FindPackFolder(folder);
				if (pack != null && ReadMeta(pack, out var name, out var version)) result[name] = version;
			}
			return result;
		}

		private static bool ReadMeta(string folder, out string name, out int version) {
			name = null;
			version = 0;
			var file = Path.Combine(folder, "texturepack.txt");
			if (!File.Exists(file)) return false;
			foreach (var raw in File.ReadAllLines(file)) {
				var line = raw.Trim();
				if (line.StartsWith("name=")) name = line.Substring(5).Trim();
				else if (line.StartsWith(VersionEntry))
					int.TryParse(line.Substring(VersionEntry.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out version);
			}
			return !string.IsNullOrEmpty(name);
		}

		/// <summary>Download a pack and check it against the fingerprint in the list.</summary>
		public static async Task<byte[]> Download(CatalogPack pack) {
			if (pack?.Url == null || !pack.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
				throw new InvalidOperationException("The download address isn't on the mod's GitHub page.");
			byte[] zip;
			using (var response = await Http.GetAsync(pack.Url).ConfigureAwait(false)) {
				response.EnsureSuccessStatusCode();
				var length = response.Content.Headers.ContentLength;
				if (length.HasValue && length.Value > MaxZipBytes) throw new InvalidOperationException("The download is too large.");
				zip = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
			}
			if (zip.Length > MaxZipBytes) throw new InvalidOperationException("The download is too large.");
			string actual;
			using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
			if (actual != pack.Sha256) throw new InvalidOperationException("The download doesn't match its fingerprint.");
			return zip;
		}

		/// <summary>
		/// Unpack a downloaded pack into the texture packs folder, replacing an
		/// older copy of the same pack. Returns the folder it ended up in.
		/// </summary>
		public static string Install(byte[] zip, string packsFolder, CatalogPack pack) {
			Directory.CreateDirectory(packsFolder);
			var temp = Path.Combine(packsFolder, ".installing-" + Guid.NewGuid().ToString("N").Substring(0, 8));
			Directory.CreateDirectory(temp);
			try {
				using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read)) Unpack(archive, temp);

				var metaFile = Path.Combine(temp, "texturepack.txt");
				if (!File.Exists(metaFile)) throw new InvalidOperationException("The download isn't a texture pack (no texturepack.txt).");

				// Note which version this is, so a newer one can be offered later.
				var lines = new List<string>();
				foreach (var line in File.ReadAllLines(metaFile))
					if (!line.Trim().StartsWith(VersionEntry)) lines.Add(line);
				lines.Add(VersionEntry + pack.Version.ToString(CultureInfo.InvariantCulture));
				File.WriteAllLines(metaFile, lines.ToArray());
				if (!ReadMeta(temp, out var name, out _)) throw new InvalidOperationException("The pack has no name.");

				// Replace the copy that is already there, wherever its folder is.
				foreach (var folder in Directory.GetDirectories(packsFolder)) {
					if (string.Equals(Path.GetFullPath(folder), Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase)) continue;
					if (Path.GetFileName(folder).StartsWith(".")) continue;
					if (ReadMeta(FindPackFolder(folder) ?? folder, out var existing, out _) &&
					    string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
						Directory.Delete(folder, true);
				}

				var final = Path.Combine(packsFolder, SafeFolderName(name));
				if (Directory.Exists(final)) Directory.Delete(final, true);
				Directory.Move(temp, final);
				return final;
			} catch {
				try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { /* leave it, it's ignored */ }
				throw;
			}
		}

		/// <summary>
		/// Unpack a pack's pictures and text files into <paramref name="temp"/>. The pack may sit at
		/// the top of the zip or inside a folder (or a folder in a folder): wherever its
		/// texturepack.txt is counts as the pack.
		/// </summary>
		private static void Unpack(ZipArchive archive, string temp) {
			string prefix = null;
			foreach (var entry in archive.Entries) {
				var path = entry.FullName.Replace('\\', '/');
				if (!string.Equals(Path.GetFileName(path), "texturepack.txt", StringComparison.OrdinalIgnoreCase)) continue;
				var folder = path.Substring(0, path.Length - "texturepack.txt".Length);
				if (prefix == null || folder.Split('/').Length < prefix.Split('/').Length) prefix = folder;
			}
			if (prefix == null) throw new InvalidOperationException("It isn't a texture pack (no texturepack.txt inside).");

			var tempFull = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
			long total = 0;
			var count = 0;
			foreach (var entry in archive.Entries) {
				var path = entry.FullName.Replace('\\', '/');
				if (path.EndsWith("/") || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
				var relative = path.Substring(prefix.Length);
				if (relative.Length == 0) continue;
				// Pictures and text only: a pack has no business bringing anything else.
				if (Array.IndexOf(AllowedExtensions, Path.GetExtension(relative).ToLowerInvariant()) < 0) continue;

				var target = Path.GetFullPath(Path.Combine(temp, relative.Replace('/', Path.DirectorySeparatorChar)));
				// Never write outside the folder being unpacked into.
				if (!target.StartsWith(tempFull, StringComparison.OrdinalIgnoreCase))
					throw new InvalidOperationException("The pack contains a file with an unsafe path.");
				total += entry.Length;
				if (++count > MaxFiles || total > MaxUnpackedBytes)
					throw new InvalidOperationException("The pack is too large to unpack.");

				Directory.CreateDirectory(Path.GetDirectoryName(target));
				using (var from = entry.Open())
				using (var to = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
					from.CopyTo(to);
			}
		}

		/// <summary>
		/// A pack can be dropped into the texture packs folder as a .zip: unpack each one into a
		/// folder of the same name. A zip is unpacked again when it changes. A folder that was put
		/// there by hand is never overwritten. Returns what happened, for the log.
		/// </summary>
		public static List<string> UnpackLocalZips(string packsFolder) {
			var notes = new List<string>();
			if (!Directory.Exists(packsFolder)) return notes;
			foreach (var zipPath in Directory.GetFiles(packsFolder, "*.zip")) {
				var zipName = Path.GetFileName(zipPath);
				try {
					var info = new FileInfo(zipPath);
					var stamp = info.Length.ToString(CultureInfo.InvariantCulture) + "|" +
					            info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
					var target = Path.Combine(packsFolder, Path.GetFileNameWithoutExtension(zipPath));
					var stampFile = Path.Combine(target, ".zip-stamp");
					if (Directory.Exists(target)) {
						if (!File.Exists(stampFile)) continue;                         // a folder you made yourself
						if (File.ReadAllText(stampFile).Trim() == stamp) continue;     // already unpacked
					}
					if (info.Length > MaxZipBytes) { notes.Add(zipName + " is too large to unpack."); continue; }

					using (var file = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
					using (var archive = new ZipArchive(file, ZipArchiveMode.Read)) {
						// Don't make a second copy of a pack that is already there under another folder name.
						var name = NameInZip(archive);
						if (name == null) { notes.Add(zipName + " isn't a texture pack (no texturepack.txt inside)."); continue; }
						var duplicate = false;
						foreach (var folder in Directory.GetDirectories(packsFolder)) {
							if (string.Equals(Path.GetFullPath(folder), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) continue;
							if (Path.GetFileName(folder).StartsWith(".")) continue;
							if (ReadMeta(FindPackFolder(folder) ?? folder, out var existing, out _) &&
							    string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)) duplicate = true;
						}
						if (duplicate) continue;

						var temp = Path.Combine(packsFolder, ".installing-" + Guid.NewGuid().ToString("N").Substring(0, 8));
						Directory.CreateDirectory(temp);
						try {
							Unpack(archive, temp);
							File.WriteAllText(Path.Combine(temp, ".zip-stamp"), stamp);
							if (Directory.Exists(target)) Directory.Delete(target, true);
							Directory.Move(temp, target);
							notes.Add("Unpacked " + zipName + ".");
						} catch {
							try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { /* ignored later */ }
							throw;
						}
					}
				} catch (Exception e) {
					notes.Add("Couldn't unpack " + zipName + ": " + e.Message);
				}
			}
			return notes;
		}

		private static string NameInZip(ZipArchive archive) {
			ZipArchiveEntry best = null;
			foreach (var entry in archive.Entries) {
				var path = entry.FullName.Replace('\\', '/');
				if (!string.Equals(Path.GetFileName(path), "texturepack.txt", StringComparison.OrdinalIgnoreCase)) continue;
				if (best == null || path.Split('/').Length < best.FullName.Replace('\\', '/').Split('/').Length) best = entry;
			}
			if (best == null || best.Length > 64 * 1024) return null;
			using (var reader = new StreamReader(best.Open())) {
				string line;
				while ((line = reader.ReadLine()) != null)
					if (line.Trim().StartsWith("name=")) return line.Trim().Substring(5).Trim();
			}
			return null;
		}

		/// <summary>
		/// The folder that holds a pack's texturepack.txt: the folder itself, or a folder inside
		/// it (people often unzip a pack into a folder of the same name). Null if there is none.
		/// </summary>
		public static string FindPackFolder(string folder, int depth = 2) {
			if (File.Exists(Path.Combine(folder, "texturepack.txt"))) return folder;
			if (depth <= 0) return null;
			try {
				foreach (var inner in Directory.GetDirectories(folder)) {
					var found = FindPackFolder(inner, depth - 1);
					if (found != null) return found;
				}
			} catch { /* can't read it, not a pack */ }
			return null;
		}

		private static string SafeFolderName(string name) {
			var result = new StringBuilder();
			foreach (var c in name) result.Append(char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.' ? c : '_');
			var text = result.ToString().Trim().TrimEnd('.');
			return text.Length == 0 ? "pack" : text;
		}
	}
}
