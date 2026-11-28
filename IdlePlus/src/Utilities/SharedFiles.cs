using System;
using System.IO;
using System.Threading;

namespace IdlePlus.Utilities {

	/// <summary>
	/// File helpers for data shared between several game windows running the
	/// mod at the same time.
	/// </summary>
	public static class SharedFiles {

		/// <summary>
		/// Put <c>tempPath</c> in place of <c>targetPath</c> in one step, so
		/// readers see either the old file or the new one, never a partial one.
		/// Retries briefly if another window has the target open.
		/// </summary>
		public static void ReplaceFile(string tempPath, string targetPath) {
			for (var attempt = 0; ; attempt++) {
				try {
					if (File.Exists(targetPath)) File.Replace(tempPath, targetPath, null);
					else File.Move(tempPath, targetPath);
					return;
				} catch (IOException) when (attempt < 5) {
					Thread.Sleep(40 * (attempt + 1));
				} catch (UnauthorizedAccessException) when (attempt < 5) {
					Thread.Sleep(40 * (attempt + 1));
				}
			}
		}

		/// <summary>Write text to a file safely, see <see cref="ReplaceFile"/>.</summary>
		public static void WriteAllText(string path, string text) {
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			var temp = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
			File.WriteAllText(temp, text);
			ReplaceFile(temp, path);
		}

		/// <summary>Read a file another window may be replacing, or null if it can't be read.</summary>
		public static string ReadAllText(string path) {
			for (var attempt = 0; attempt < 3; attempt++) {
				try {
					using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
					using (var reader = new StreamReader(file))
						return reader.ReadToEnd();
				} catch (FileNotFoundException) {
					return null;
				} catch (IOException) {
					Thread.Sleep(30);
				}
			}
			return null;
		}
	}
}
