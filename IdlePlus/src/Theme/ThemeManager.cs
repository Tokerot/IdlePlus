using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using IdlePlus.Attributes;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Theme {

	/// <summary>
	/// Recolours the game's interface. The game's look is built from flat
	/// colours in one family: teal buttons and panels on dark blue-green
	/// backgrounds. A theme rotates that whole family around the colour wheel
	/// to another hue (and can tone its saturation down), leaving everything
	/// outside the family alone: white text, item pictures, red and gold
	/// accents and so on.
	///
	/// Colours are changed as interface elements appear or get a new colour
	/// from the game, and the colour the game intended is remembered so the
	/// theme can be switched or turned off at any time.
	/// </summary>
	[HarmonyPatch]
	public static class ThemeManager {

		/// <summary>The hue (0-1) of the game's own teal, what a picked colour replaces.</summary>
		public const float BaseHue = 168f / 360f;

		// The colour family that gets recoloured.
		private const float MinHue = 140f / 360f;
		private const float MaxHue = 226f / 360f;
		private const float MinSaturation = 0.12f;
		private const float MinBrightness = 0.035f;

		public class Preset {
			public string Name;
			/// <summary>Target hue in degrees, or -1 for the game's own colours.</summary>
			public float Hue;
			public float Saturation;
		}

		public static readonly Preset[] Presets = {
			new Preset { Name = "Default", Hue = -1, Saturation = 1 },
			new Preset { Name = "Ocean blue", Hue = 212, Saturation = 1 },
			new Preset { Name = "Indigo", Hue = 245, Saturation = 0.9f },
			new Preset { Name = "Purple", Hue = 278, Saturation = 0.9f },
			new Preset { Name = "Pink", Hue = 325, Saturation = 0.85f },
			new Preset { Name = "Crimson", Hue = 355, Saturation = 0.85f },
			new Preset { Name = "Orange", Hue = 25, Saturation = 0.9f },
			new Preset { Name = "Gold", Hue = 45, Saturation = 0.85f },
			new Preset { Name = "Forest", Hue = 120, Saturation = 0.8f },
			new Preset { Name = "Slate", Hue = 212, Saturation = 0.3f },
			new Preset { Name = "Custom", Hue = -2, Saturation = 1 }
		};

		public static int CustomIndex => Presets.Length - 1;

		private class Tracked {
			public Graphic Graphic;
			public Color Intended;
		}

		private static readonly Dictionary<int, Tracked> Graphics = new Dictionary<int, Tracked>();
		private static readonly Dictionary<int, Graphic> GradientGraphics = new Dictionary<int, Graphic>();

		private static bool _active;
		private static float _hueShift;
		private static float _saturation = 1f;
		private static bool _applying;
		private static bool _started;
		private static bool _loggedError;

		public static bool Active => _active;
		public static float HueShift => _hueShift;
		public static float Saturation => _saturation;

		public static float CustomHue { get; private set; } = 275f / 360f;
		public static float CustomSaturation { get; private set; } = 1f;

		#region Setup

		[InitializeOnce(OnSceneLoad = "*")]
		private static void InitializeOnce() {
			if (_started) return;
			_started = true;
			LoadCustom();
			ModSettings.UI.ColorTheme.OnValueChanged += index => {
				UsePreset(index);
				if (index == CustomIndex) ThemePicker.Show();
			};
			UsePreset(ModSettings.UI.ColorTheme.Value);
		}

		/// <summary>On every login: pick up anything that appeared without us noticing.</summary>
		[Initialize]
		private static void Initialize() {
			if (_active) IdleTasks.Delay(2f, () => { Sweep(); Reapply(); });
		}

		public static void UsePreset(int index) {
			if (index < 0 || index >= Presets.Length) index = 0;
			var preset = Presets[index];
			if (preset.Hue == -1) SetTheme(false, 0, 1);
			else if (preset.Hue == -2) SetTheme(true, CustomHue, CustomSaturation);
			else SetTheme(true, preset.Hue / 360f, preset.Saturation);
		}

		public static void SetCustom(float hue, float saturation) {
			CustomHue = Mathf.Repeat(hue, 1f);
			CustomSaturation = Mathf.Clamp01(saturation);
			SaveCustom();
			if (ModSettings.UI.ColorTheme.Value == CustomIndex) SetTheme(true, CustomHue, CustomSaturation);
		}

		private static void SetTheme(bool active, float targetHue, float saturation) {
			_active = active;
			_hueShift = active ? Mathf.Repeat(targetHue - BaseHue, 1f) : 0;
			_saturation = active ? saturation : 1f;
			try {
				if (active) Sweep();
				Reapply();
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		#endregion

		#region Colour maths

		private static bool InFamily(Color color) {
			Color.RGBToHSV(color, out var h, out var s, out var v);
			return s >= MinSaturation && v >= MinBrightness && h >= MinHue && h <= MaxHue;
		}

		/// <summary>What a colour of the game's becomes under the given theme.</summary>
		public static Color Transform(Color color, float hueShift, float saturation) {
			Color.RGBToHSV(color, out var h, out var s, out var v);
			if (s < MinSaturation || v < MinBrightness || h < MinHue || h > MaxHue) return color;
			var result = Color.HSVToRGB(Mathf.Repeat(h + hueShift, 1f), Mathf.Clamp01(s * saturation), v);
			result.a = color.a;
			return result;
		}

		private static Color Themed(Color color) => _active ? Transform(color, _hueShift, _saturation) : color;

		private static bool SameRgb(Color a, Color b) =>
			Mathf.Abs(a.r - b.r) < 0.004f && Mathf.Abs(a.g - b.g) < 0.004f && Mathf.Abs(a.b - b.b) < 0.004f;

		#endregion

		#region Tracking

		// An element appears: recolour it if it's in the family.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(Graphic), nameof(Graphic.OnEnable))]
		private static void PostfixOnEnable(Graphic __instance) {
			try { Track(__instance); }
			catch (Exception e) { LogOnce(e); }
		}

		private static void Track(Graphic graphic) {
			if (graphic == null) return;
			var id = graphic.GetInstanceID();
			if (Graphics.ContainsKey(id)) return;
			var color = graphic.color;
			if (!InFamily(color)) return;
			Graphics[id] = new Tracked { Graphic = graphic, Intended = color };
			if (_active) SetDirect(graphic, Themed(color));
		}

		// The game gives an element a new colour: remember what it wanted, show the themed one.
		[HarmonyPrefix]
		[HarmonyPatch(typeof(Graphic), nameof(Graphic.color), MethodType.Setter)]
		private static bool PrefixSetColorGuard(Graphic __instance, ref Color value) {
			// The game sometimes colours an element it has already destroyed (seen when logging
			// out). Unity then throws; skipping the call keeps that out of the log.
			if (__instance == null) return false;
			PrefixSetColor(__instance, ref value);
			return true;
		}

		private static void PrefixSetColor(Graphic __instance, ref Color value) {
			if (_applying) return;
			try {
				var id = __instance.GetInstanceID();
				if (Graphics.TryGetValue(id, out var tracked)) {
					// Code that reads the colour, tweaks the alpha and writes it back hands
					// us our own themed colour. Keep what the game originally intended.
					var current = __instance.color;
					if (_active && SameRgb(value, current) && !SameRgb(current, tracked.Intended)) {
						tracked.Intended.a = value.a;
						return;
					}
					if (!InFamily(value)) {
						Graphics.Remove(id);
						return;
					}
					tracked.Intended = value;
					value = Themed(value);
					return;
				}

				if (!InFamily(value)) return;
				Graphics[id] = new Tracked { Graphic = __instance, Intended = value };
				value = Themed(value);
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		// Task cards and some panels get their colour from a two colour gradient
		// rather than a plain colour. Theme the gradient just while it's drawn.
		[HarmonyPrefix]
		[HarmonyPatch(typeof(UIGradient), nameof(UIGradient.ModifyMesh), typeof(VertexHelper))]
		private static void PrefixGradient(UIGradient __instance, out Color[] __state) {
			__state = null;
			try {
				var id = __instance.GetInstanceID();
				if (!GradientGraphics.ContainsKey(id)) GradientGraphics[id] = __instance.GetComponent<Graphic>();
				if (!_active) return;
				__state = new[] { __instance.m_color1, __instance.m_color2 };
				__instance.m_color1 = Themed(__state[0]);
				__instance.m_color2 = Themed(__state[1]);
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(UIGradient), nameof(UIGradient.ModifyMesh), typeof(VertexHelper))]
		private static void PostfixGradient(UIGradient __instance, Color[] __state) {
			if (__state == null) return;
			try {
				__instance.m_color1 = __state[0];
				__instance.m_color2 = __state[1];
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		/// <summary>Find elements already on screen that we haven't seen appear.</summary>
		private static void Sweep() {
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var before = Graphics.Count;
			foreach (var graphic in Resources.FindObjectsOfTypeAll<Graphic>()) {
				// Leave the game's stored templates alone, only touch what is in the scene.
				if (graphic == null || !graphic.gameObject.scene.IsValid()) continue;
				var id = graphic.GetInstanceID();
				if (Graphics.ContainsKey(id)) continue;
				var color = graphic.color;
				if (InFamily(color)) Graphics[id] = new Tracked { Graphic = graphic, Intended = color };
			}
			IdleLog.Info($"Theme: found {Graphics.Count - before} more interface elements in {watch.ElapsedMilliseconds}ms, {Graphics.Count} in total.");
		}

		/// <summary>Show every tracked element in the current theme.</summary>
		private static void Reapply() {
			List<int> gone = null;
			foreach (var entry in Graphics) {
				var graphic = entry.Value.Graphic;
				if (graphic == null) {
					if (gone == null) gone = new List<int>();
					gone.Add(entry.Key);
					continue;
				}
				SetDirect(graphic, Themed(entry.Value.Intended));
			}
			if (gone != null) foreach (var id in gone) Graphics.Remove(id);

			gone = null;
			foreach (var entry in GradientGraphics) {
				if (entry.Value == null) {
					if (gone == null) gone = new List<int>();
					gone.Add(entry.Key);
					continue;
				}
				entry.Value.SetVerticesDirty();
			}
			if (gone != null) foreach (var id in gone) GradientGraphics.Remove(id);
		}

		private static void SetDirect(Graphic graphic, Color color) {
			_applying = true;
			try { graphic.color = color; }
			finally { _applying = false; }
		}

		#endregion

		#region Custom colour storage

		private static string CustomFile => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "theme.txt");

		private static void LoadCustom() {
			try {
				var text = SharedFiles.ReadAllText(CustomFile);
				if (text == null) return;
				var parts = text.Trim().Split('|');
				if (parts.Length < 2) return;
				CustomHue = Mathf.Repeat(float.Parse(parts[0], CultureInfo.InvariantCulture), 1f);
				CustomSaturation = Mathf.Clamp01(float.Parse(parts[1], CultureInfo.InvariantCulture));
			} catch (Exception e) {
				IdleLog.Warn("Couldn't load the custom theme colour: " + e.Message);
			}
		}

		private static void SaveCustom() {
			try {
				SharedFiles.WriteAllText(CustomFile,
					CustomHue.ToString("R", CultureInfo.InvariantCulture) + "|" +
					CustomSaturation.ToString("R", CultureInfo.InvariantCulture));
			} catch (Exception e) {
				IdleLog.Warn("Couldn't save the custom theme colour: " + e.Message);
			}
		}

		#endregion

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Colour theme failed.", e);
		}
	}
}
