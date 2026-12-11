using IdlePlus.Settings;

namespace IdlePlus.Utilities {

	/// <summary>How the mod writes a time of day: 24-hour, or 12-hour with AM/PM, as the player set it.</summary>
	public static class Clock {
		private static bool Twelve { get { try { return ModSettings.Features.TwelveHourClock.Value; } catch { return false; } } }
		/// <summary>Hours and minutes.</summary>
		public static string Hm => Twelve ? "h:mm tt" : "HH:mm";
		/// <summary>Hours, minutes and seconds.</summary>
		public static string Hms => Twelve ? "h:mm:ss tt" : "HH:mm:ss";
	}
}
