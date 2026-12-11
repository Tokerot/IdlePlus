using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using IdlePlus.Utilities;
using Microsoft.Web.WebView2.Core;
using UnityEngine;

namespace IdlePlus.Wiki {

	/// <summary>
	/// Shows the real wiki page inside the game's window, using the browser
	/// engine that comes with Windows (WebView2). Only the small loader for it
	/// is carried inside the mod; it is unpacked on first use. Pages outside
	/// the wiki are handed to the player's own web browser.
	/// </summary>
	public static class WikiBrowser {

		private static bool _tried, _loaded, _shown;
		private static string _failure, _folder;
		private static IntPtr _window;

		/// <summary>Why the page can't be shown in the game, or null.</summary>
		public static string Failure => _failure;
		/// <summary>Whether the browser engine can be used here.</summary>
		public static bool Usable => Prepare() && _failure == null;
		/// <summary>The address and title of the page showing.</summary>
		public static string Url { get; private set; }
		public static string Title { get; private set; }

		#region Running things on the game's own thread

		private static readonly Queue<KeyValuePair<SendOrPostCallback, object>> Posts = new Queue<KeyValuePair<SendOrPostCallback, object>>();

		private class Context : SynchronizationContext {
			public override void Post(SendOrPostCallback d, object state) { lock (Posts) Posts.Enqueue(new KeyValuePair<SendOrPostCallback, object>(d, state)); }
			public override void Send(SendOrPostCallback d, object state) => d(state);
			public override SynchronizationContext CreateCopy() => this;
		}

		private static readonly Context Ours = new Context();

		// Runs a piece of work so that whatever it waits for comes back to this thread.
		private static void Under(Action work) {
			var before = SynchronizationContext.Current;
			SynchronizationContext.SetSynchronizationContext(Ours);
			try { work(); }
			catch (Exception e) { Fail(e); }
			finally { SynchronizationContext.SetSynchronizationContext(before); }
		}

		private static void Fail(Exception e) {
			if (_failure != null) return;
			var inner = e;
			while (inner.InnerException != null) inner = inner.InnerException;
			_failure = inner.GetType().Name + ": " + inner.Message;
			IdleLog.Error("Wiki: the full page view could not be used; the text view is used instead.", e);
		}

		#endregion

		[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
		[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
		[DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr window);
		[DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint model);

		private static bool Prepare() {
			if (_tried) return _loaded;
			_tried = true;
			_folder = WikiLibrary.Folder;
			_loaded = WikiLibrary.Prepare();
			if (!_loaded && _failure == null) _failure = WikiLibrary.Failure ?? "the browser library could not be unpacked";
			return _loaded;
		}

		// The game's own window.
		private static IntPtr Window() {
			if (_window != IntPtr.Zero) return _window;
			var mine = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
			var found = IntPtr.Zero;
			while ((found = FindWindowEx(IntPtr.Zero, found, "UnityWndClass", null)) != IntPtr.Zero) {
				GetWindowThreadProcessId(found, out var owner);
				if (owner == mine) return _window = found;
			}
			return _window = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
		}

		/// <summary>Shows a page. The place on screen is given by <see cref="Tick"/>.</summary>
		public static void Show(string url) {
			if (!Usable) return;
			_shown = true;
			Url = url;
			Title = null;
			Under(() => Engine.Show(url));
		}

		/// <summary>Called every frame while the page is showing, with its place in the window in pixels.</summary>
		public static void Tick(int x, int y, int width, int height) {
			if (!_shown || !_loaded) return;
			while (true) {
				KeyValuePair<SendOrPostCallback, object> next;
				lock (Posts) { if (Posts.Count == 0) break; next = Posts.Dequeue(); }
				Under(() => next.Key(next.Value));
			}
			if (_failure == null) Under(() => Engine.Place(x, y, width, height));
		}

		public static void Hide() {
			if (!_shown) return;
			_shown = false;
			if (!_loaded) return;
			Under(Engine.Hide);
			try { if (_window != IntPtr.Zero) SetFocus(_window); } catch { /* the game takes it back on a click */ }
		}

		public static void Back() {
			if (_shown && _loaded) Under(Engine.Back);
		}

		// Everything that names the browser engine's own types lives here, so the rest of the
		// mod never needs them when they can't be loaded.
		private static class Engine {

			private static CoreWebView2Controller _controller;
			private static bool _starting, _visible;
			private static string _pending;
			private static Rectangle _bounds;

			public static void Show(string url) {
				_visible = true;
				if (_controller != null) {
					_controller.IsVisible = true;
					_controller.CoreWebView2.Navigate(url);
					return;
				}
				_pending = url;
				if (_starting) return;
				_starting = true;
				Start();
			}

			private static async void Start() {
				try {
					var window = Window();
					if (window == IntPtr.Zero) throw new InvalidOperationException("The game's window was not found.");
					var com = CoInitializeEx(IntPtr.Zero, 2);
					IdleLog.Info($"Wiki: starting the full page view (thread {Thread.CurrentThread.GetApartmentState()}, COM 0x{com:X8}).");
					CoreWebView2Environment.SetLoaderDllFolderPath(_folder);
					var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_folder, "data"), null);
					var controller = await environment.CreateCoreWebView2ControllerAsync(window);
					var core = controller.CoreWebView2;
					core.Settings.AreDevToolsEnabled = false;
					core.Settings.IsStatusBarEnabled = false;
					core.NavigationStarting += (sender, args) => {
						if (Wiki(args.Uri)) return;
						args.Cancel = true;
						Outside(args.Uri);
					};
					core.NewWindowRequested += (sender, args) => {
						args.Handled = true;
						if (Wiki(args.Uri)) core.Navigate(args.Uri); else Outside(args.Uri);
					};
					core.SourceChanged += (sender, args) => Url = core.Source;
					core.DocumentTitleChanged += (sender, args) => Title = core.DocumentTitle;
					_controller = controller;
					controller.Bounds = _bounds;
					controller.IsVisible = _visible;
					if (_pending != null) core.Navigate(_pending);
					_pending = null;
					IdleLog.Info($"Wiki: the full page view is running (engine {environment.BrowserVersionString}).");
				} catch (Exception e) {
					_starting = false;
					Fail(e);
				}
			}

			public static void Place(int x, int y, int width, int height) {
				var bounds = new Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
				if (bounds == _bounds) return;
				_bounds = bounds;
				if (_controller != null) _controller.Bounds = bounds;
			}

			public static void Hide() {
				_visible = false;
				if (_controller != null) _controller.IsVisible = false;
			}

			public static void Back() {
				if (_controller != null && _controller.CoreWebView2.CanGoBack) _controller.CoreWebView2.GoBack();
			}

			private static bool Wiki(string address) {
				if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return false;
				if (uri.Scheme == "about") return true;
				if (uri.Scheme != "https") return false;
				var host = uri.Host.ToLowerInvariant();
				return host == "idleclans.wiki" || host.EndsWith(".idleclans.wiki");
			}

			private static void Outside(string address) {
				if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
					Application.OpenURL(uri.AbsoluteUri);
			}
		}
	}
}
