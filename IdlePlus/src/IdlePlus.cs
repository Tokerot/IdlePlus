using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Client;
using HarmonyLib;
using IdlePlus.API.Event;
using IdlePlus.API.Event.Contexts;
using IdlePlus.API.Popup;
using IdlePlus.Attributes;
using IdlePlus.IdleClansAPI;
using IdlePlus.Patches;
using IdlePlus.Settings;
using IdlePlus.TexturePack;
using IdlePlus.Utilities;
using PlayerMarket;
using Object = UnityEngine.Object;

namespace IdlePlus {
	
	[BepInPlugin(ModGuid, ModName, ModVersion)]
	public class IdlePlus : BasePlugin {
		
		internal const string
			ModName = "Idle Plus",
			ModAuthor = "Uraxys",
			ModID = "idleplus",
			ModGuid = "dev.uraxys.idleplus",
			ModVersion = "3.0.1"
#if DEBUG
			             + "-DEBUG";
#else
			             ;
#endif

		internal const bool PerformanceTest = false;
		internal static IntPtr WindowHandle = IntPtr.Zero;
		
		public override void Load() {
			IdleLog.Logger = Log;
			if (!global::IdlePlus.Wiki.WikiLibrary.Prepare()) Log.LogWarning("Wiki: the full page view is unavailable: " + global::IdlePlus.Wiki.WikiLibrary.Failure);
			IdleLog.Info($"Loading Idle Plus v{ModVersion}...");
			
			TexturePackManager.Load();
			ModSettings.Load();

			// Attributes
			RegisterIl2CppAttributeHandler.Register();
			InitializeAttributeHandler.Load();
			InitializeOnceAttributeHandler.Load();
			
			// Create the IdlePlus game object with our custom behaviour.
			IdlePlusBehaviour.Create();
			
			// Load harmony patches.
			var harmony = new Harmony(ModGuid);
			harmony.PatchAll();
			global::IdlePlus.Webhooks.WebhookPatches.Apply(harmony);
			global::IdlePlus.Records.DropLog.Apply(harmony);
			global::IdlePlus.Wiki.WikiWindow.Apply(harmony);
			global::IdlePlus.BirdWatching.BirdWatchingExtras.Apply(harmony);
			
			// Events
			Events.Scene.OnLobby.Register(OnSceneLobby);
			Events.Player.OnLogin.Register(OnLogin);
			
			
			// Create the market prices update task.
			IdleTasks.Repeat(0, 60, task => {
				if (!NetworkClient.IsConnected()) return;
				OldIdleAPI.UpdateMarketPrices();
			});
			
			Dev.SelfTest.RunIfRequested();

			// Dev: periodic hierarchy dump, only when plugins/IdlePlus/dev/dump.flag exists.
			if (System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus", "dev", "dump.flag"))) {
				IdleTasks.Repeat(20, 120, task => Dev.HierarchyDumper.Dump("auto"));
			}

			IdleLog.Info($"Idle Plus v{ModVersion} loaded!");
		}
		
		private static void OnLogin(PlayerLoginEventContext ctx) {
			global::IdlePlus.Webhooks.OwnSession.Started();
			// Do one time initialization for objects that are only created once.
			InitializeOnceAttributeHandler.InitializeOnce();
			// Do initialization for objects that are recreated on login.
			InitializeAttributeHandler.Initialize();
				
			IdleLog.Info($"Login: scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
			// Update market prices.
			OldIdleAPI.UpdateMarketPrices();
			
			// Update the window title to display the current player name.
			// NOTE: Only works on windows.
			if (WindowHandle != IntPtr.Zero) {
				WindowUtils.SetWindowText(WindowHandle, $"Idle Clans - {ctx.PlayerData.Username ?? "Null/Name"}");
			}
		}

		private static void OnSceneLobby() {
			global::IdlePlus.Xp.XpHover.LoggedOut();
			global::IdlePlus.BirdWatching.BirdWatching.LoggedOut();
			global::IdlePlus.Webhooks.OwnSession.Ended(false);
			global::IdlePlus.Update.Updater.CheckOnce();
			// Update the window title to display "Idle Clans".
			// NOTE: Only works on windows.
			if (WindowHandle != IntPtr.Zero) {
				WindowUtils.SetWindowText(WindowHandle, "Idle Clans");
			}
		}
	}
}