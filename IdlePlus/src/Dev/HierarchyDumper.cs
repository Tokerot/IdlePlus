using System.IO;
using System.Text;
using IdlePlus.Utilities;
using UnityEngine;

namespace IdlePlus.Dev {

	/// <summary>
	/// Development helper that writes the whole Unity object hierarchy
	/// (including inactive objects) to a text file. Read-only inspection,
	/// used to find where UI lives after game updates.
	/// </summary>
	public static class HierarchyDumper {

		public static string Dump(string label) {
			var dir = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev");
			Directory.CreateDirectory(dir);
			var file = Path.Combine(dir, $"hierarchy-{label}-{System.Diagnostics.Process.GetCurrentProcess().Id}.txt");

			var sb = new StringBuilder();
			var count = 0;
			foreach (var t in Resources.FindObjectsOfTypeAll<Transform>()) {
				if (t.parent != null) continue;
				Write(sb, t, 0, ref count);
			}

			File.WriteAllText(file, sb.ToString());
			IdleLog.Info($"Dumped {count} objects to {file}");
			return file;
		}

		private static void Write(StringBuilder sb, Transform t, int depth, ref int count) {
			count++;
			sb.Append(' ', depth * 2);
			sb.Append(t.gameObject.activeSelf ? "+ " : "- ");
			sb.Append(t.name);
			sb.Append("  [");
			var comps = t.gameObject.GetComponents<Component>();
			var first = true;
			foreach (var c in comps) {
				if (c == null) continue;
				var name = c.GetIl2CppType().Name;
				if (name == "Transform" || name == "RectTransform" || name == "CanvasRenderer") continue;
				if (!first) sb.Append(", ");
				sb.Append(name);
				first = false;
			}
			sb.Append("]");
			if (t.gameObject.scene.IsValid()) { if (depth == 0) sb.Append("  scene=").Append(t.gameObject.scene.name); }
			else if (depth == 0) sb.Append("  (prefab/asset)");
			sb.Append('\n');
			for (var i = 0; i < t.childCount; i++) Write(sb, t.GetChild(i), depth + 1, ref count);
		}
	}
}
