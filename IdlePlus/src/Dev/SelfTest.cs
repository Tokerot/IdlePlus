using System;
using System.Collections.Generic;
using System.IO;
using IdlePlus.Calculator;
using IdlePlus.Utilities;

namespace IdlePlus.Dev {

	/// <summary>
	/// Development check that runs only when the file
	/// <c>plugins/IdlePlus/dev/selftest.flag</c> exists. Exercises the parts of
	/// the calculator that don't need a logged in character.
	/// </summary>
	public static class SelfTest {

		public static void RunIfRequested() {
			var flag = Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev", "selftest.flag");
			if (!File.Exists(flag)) return;

			IdleTasks.Delay(6, () => {
				IdleLog.Info("[SelfTest] fetching market depth for items 605 and 323...");
				MarketDepth.Fetch(new List<int> { 605, 323 }, (levels, error) => {
					foreach (var entry in levels)
						IdleLog.Info($"[SelfTest] item {entry.Key}: fair value {(entry.Value == null ? -1 : MarketMath.FairValue(entry.Value))}");
					IdleLog.Info($"[SelfTest] fetch error: {error ?? "none"}");
				});

				try {
					CraftCalculatorPopup.SelfTestBuild();
					IdleLog.Info("[SelfTest] popup built OK");
				} catch (Exception e) {
					IdleLog.Error("[SelfTest] popup build failed", e);
				}
			});
		}
	}
}
