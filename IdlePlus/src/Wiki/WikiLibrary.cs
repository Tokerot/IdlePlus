using System;
using System.IO;
using System.Reflection;

namespace IdlePlus.Wiki {

	/// <summary>
	/// Unpacks the two small files of Microsoft's WebView2 loader that are carried
	/// inside the mod, and tells the runtime where to find them. This has to run
	/// before anything looks through the mod's own code, and must not name any
	/// of the library's types itself.
	/// </summary>
	public static class WikiLibrary {

		private static bool _tried, _ready;
		private static Assembly _core;

		public static string Folder { get; private set; }
		public static string Failure { get; private set; }

		public static bool Prepare() {
			if (_tried) return _ready;
			_tried = true;
			// Asked for by name whenever the mod's code that uses the library is looked at.
			AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => {
				if (args.Name == null || !args.Name.StartsWith("Microsoft.Web.WebView2.Core,", StringComparison.OrdinalIgnoreCase)) return null;
				return _core;
			};
			try {
				Folder = Path.Combine(BepInEx.Paths.CachePath, "IdlePlus-webview2");
				Directory.CreateDirectory(Folder);
				var wrapper = Unpack("IdlePlus.WebView2.Core.dll", "Microsoft.Web.WebView2.Core.dll");
				Unpack("IdlePlus.WebView2.Loader.dll", "WebView2Loader.dll");
				_core = Assembly.LoadFrom(wrapper);
				_ready = true;
			} catch (Exception e) {
				Failure = e.GetType().Name + ": " + e.Message;
			}
			return _ready;
		}

		private static string Unpack(string resource, string file) {
			var path = Path.Combine(Folder, file);
			using (var stream = typeof(WikiLibrary).Assembly.GetManifestResourceStream(resource)) {
				if (stream == null) throw new FileNotFoundException("The mod was built without " + file + ".");
				if (File.Exists(path) && new FileInfo(path).Length == stream.Length) return path;
				using (var target = new FileStream(path, FileMode.Create, FileAccess.Write)) stream.CopyTo(target);
			}
			return path;
		}
	}
}
