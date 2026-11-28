using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IdlePlus.Settings.Types;
using Path = System.IO.Path;
using IdlePlus.Utilities;
using System.Collections.Generic;

namespace IdlePlus.Settings {
	
	[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
	public static class ModSettings {

		#region Settings

		#region Features

		public static readonly SettingCategory FeaturesCategory = SettingCategory.Create("Features",
			Features.CraftCalculator, Features.MarketOpportunities, Features.QueueTimeEstimate, Features.TotalWealth,
			Features.TotalWealthVendorValue);

		public static class Features {
			public static readonly ToggleSetting CraftCalculator = ToggleSetting.Create(
				"feature_craftCalculator",
				"Craft calculator button ($) on crafting task cards.",
				true
			);

			public static readonly ToggleSetting MarketOpportunities = ToggleSetting.Create(
				"feature_marketOpportunities",
				"Market opportunities button on the player market.",
				true
			);

			public static readonly ToggleSetting QueueTimeEstimate = ToggleSetting.Create(
				"feature_queueTimeEstimate",
				"Estimated total time on the task queue.",
				true
			);

			public static readonly ToggleSetting TotalWealth = ToggleSetting.Create(
				"feature_totalWealth",
				"Total wealth shown when hovering the gold in the inventory.",
				true
			);

			public static readonly ToggleSetting TotalWealthVendorValue = ToggleSetting.Create(
				"feature_totalWealthVendorValue",
				"If total wealth should use vendor value instead of the market value.",
				false
			);
		}
		#endregion

		#region UI

		public static readonly SettingCategory UICategory = SettingCategory.Create("UI",
			UI.EnhancedInventoryStats, UI.TaskCardBackground, UI.ColorTheme);

		public static class UI {
			public static readonly ToggleSetting EnhancedInventoryStats = ToggleSetting.Create(
				"ui_enhancedInventoryStats", true,
				"Enhanced inventory equipment stats.",
				true
			);

			public static readonly DropdownSetting TaskCardBackground = DropdownSetting.Create(
				"ui_taskCardBackground",
				"How solid the box behind each task card is. Lower shows more wallpaper.",
				0,
				"100%", "75%", "50%", "25%", "10%", "0%"
			);

			public static readonly DropdownSetting ColorTheme = DropdownSetting.Create(
				"ui_colorTheme",
				"Colour theme for the interface. Custom uses the colour wheel.",
				0,
				System.Array.ConvertAll(global::IdlePlus.Theme.ThemeManager.Presets, preset => preset.Name)
			);
		}
		#endregion

		#region MarketValue

		public static readonly SettingCategory MarketValueCategory = SettingCategory.Create("Item Value",
			MarketValue.DisplayType, MarketValue.DisplayFormat);

		public static class MarketValue {
			public static readonly DropdownSetting DisplayType = DropdownSetting.Create(
				"marketvalue_display",
				"Which market price total wealth uses.",
				0,
				"Sell then buy", "Buy then sell", "Sell only", "Buy only", "Average"
			);

			public static readonly DropdownSetting DisplayFormat = DropdownSetting.Create(
				"marketvalue_format",
				"Which format to display gold values in.",
				0,
				"Default", "Full", "Thousands", "Millions"
			);
		}
		#endregion

		#endregion

		// Category registration, each category must be registered here, if not
		// it won't be loaded or saved.
		public static readonly SettingCategory[] Categories = { FeaturesCategory, UICategory, MarketValueCategory };

		#region Save/Load

		// Several game windows share this file. Reads allow other windows to
		// read and write at the same time, writes go to a private temp file
		// that then replaces the real one in a single step, so a window can
		// never see a half written file. The last window to change a setting
		// wins; other windows pick it up the next time they start.
		private static readonly object SaveLock = new object();

		public static void Load() {
			try {
				var filePath = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "settings.dat");
				if (!File.Exists(filePath)) return;

				using (var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
				using (var data = new BinaryReader(file)) {
					var entries = data.ReadInt32();
					for (var i = 0; i < entries; i++) {
						var id = data.ReadString();
						var length = data.ReadByte();
						var bytes = data.ReadBytes(length);

						var setting = Categories.SelectMany(category => category.Settings)
							.FirstOrDefault(s => s.Id == id);
						setting?.Deserialize(bytes);
					}
				}
			} catch (Exception e) {
				IdleLog.Error("Couldn't load the Idle Plus settings, using defaults.", e);
			}
		}

		public static async void Save() {
			await Task.Run(() => {
				try {
					lock (SaveLock) {
						var path = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus");
						Directory.CreateDirectory(path);
						var filePath = Path.Combine(path, "settings.dat");
						var tempPath = filePath + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";

						using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
						using (var data = new BinaryWriter(file)) {
							data.Write(Categories.Sum(category => category.Settings.Length));
							foreach (var category in Categories) {
								foreach (var setting in category.Settings) {
									var bytes = setting.Serialize();
									data.Write(setting.Id);
									data.Write((byte)bytes.Length);
									data.Write(bytes);
								}
							}
						}

						SharedFiles.ReplaceFile(tempPath, filePath);
					}
				} catch (Exception e) {
					IdleLog.Error("Couldn't save the Idle Plus settings.", e);
				}
			});
		}

		#endregion		
	}
}