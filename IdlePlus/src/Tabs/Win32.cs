using System;
using System.Runtime.InteropServices;

namespace IdlePlus.Tabs {

	/// <summary>The few Windows calls needed to move, show and switch between game windows.</summary>
	public static class Win32 {

		[StructLayout(LayoutKind.Sequential)]
		public struct RECT {
			public int Left, Top, Right, Bottom;
			public int Width => Right - Left;
			public int Height => Bottom - Top;
			public bool Same(RECT other) =>
				Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct MONITORINFO {
			public int Size;
			public RECT Monitor, Work;
			public uint Flags;
		}

		public const int SW_SHOWNOACTIVATE = 4, SW_SHOW = 5, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9, SW_MAXIMIZE = 3;
		private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_ASYNC = 0x4000;

		[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
		[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
		[DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
		[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
		[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
		[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
		[DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
		[DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
		[DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
		[DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
		[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

		public static bool TryGetRect(IntPtr hwnd, out RECT rect) => GetWindowRect(hwnd, out rect);

		/// <summary>Move and size a window without bringing it to the front.</summary>
		public static void Place(IntPtr hwnd, RECT rect) {
			SetWindowPos(hwnd, IntPtr.Zero, rect.Left, rect.Top, rect.Width, rect.Height,
				SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNC);
		}

		/// <summary>The part of the screen a window is on that isn't taken by the taskbar.</summary>
		public static bool TryGetWorkArea(IntPtr hwnd, out RECT work) {
			work = default;
			var monitor = MonitorFromWindow(hwnd, 2 /* nearest */);
			if (monitor == IntPtr.Zero) return false;
			var info = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
			if (!GetMonitorInfo(monitor, ref info)) return false;
			work = info.Work;
			return true;
		}

		/// <summary>
		/// Windows have an invisible border for resizing. To make the visible part
		/// fill <paramref name="visible"/> exactly, the window has to be a little larger.
		/// </summary>
		public static RECT WithInvisibleBorder(IntPtr hwnd, RECT visible) {
			try {
				if (!GetWindowRect(hwnd, out var outer)) return visible;
				if (DwmGetWindowAttribute(hwnd, 9 /* extended frame bounds */, out var frame, Marshal.SizeOf(typeof(RECT))) != 0)
					return visible;
				int left = frame.Left - outer.Left, top = frame.Top - outer.Top;
				int right = outer.Right - frame.Right, bottom = outer.Bottom - frame.Bottom;
				// Sanity: borders are a few pixels, anything else means the numbers can't be trusted.
				if (left < 0 || left > 20 || right < 0 || right > 20 || top < 0 || top > 20 || bottom < 0 || bottom > 20) return visible;
				return new RECT {
					Left = visible.Left - left, Top = visible.Top - top,
					Right = visible.Right + right, Bottom = visible.Bottom + bottom
				};
			} catch {
				return visible;
			}
		}

		/// <summary>
		/// A program started from the game inherits the game's environment. The
		/// mod loader (Doorstop) leaves notes there saying it has already run, so
		/// a new game started that way would come up without any mods. Remove
		/// those notes so the new game starts like one started by hand.
		/// </summary>
		public static void ForFreshGame(System.Diagnostics.ProcessStartInfo start) {
			var remove = new System.Collections.Generic.List<string>();
			foreach (System.Collections.DictionaryEntry entry in start.EnvironmentVariables) {
				var name = entry.Key as string;
				if (name != null && name.StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase)) remove.Add(name);
			}
			foreach (var name in remove) start.EnvironmentVariables.Remove(name);
		}

		#region One taskbar button

		[ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface ITaskbarList {
			void HrInit();
			void AddTab(IntPtr hwnd);
			void DeleteTab(IntPtr hwnd);
			void ActivateTab(IntPtr hwnd);
			void SetActiveAlt(IntPtr hwnd);
		}

		private static ITaskbarList _taskbar;
		private static bool _taskbarFailed;

		/// <summary>Show or hide a window's button on the taskbar. The window itself is not affected.</summary>
		public static bool SetTaskbarButton(IntPtr hwnd, bool visible) {
			if (_taskbarFailed) return false;
			try {
				if (_taskbar == null) {
					var type = Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"));
					_taskbar = (ITaskbarList)Activator.CreateInstance(type);
					_taskbar.HrInit();
				}
				if (visible) _taskbar.AddTab(hwnd);
				else _taskbar.DeleteTab(hwnd);
				return true;
			} catch {
				_taskbarFailed = true;
				return false;
			}
		}

		#endregion
	}
}
