using System;
using System.Collections.Generic;
using Databases;
using HarmonyLib;
using IdlePlus.Attributes;
using IdlePlus.IdleClansAPI;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Main;
using Player;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Patches.Profile {

	/// <summary>
	/// Shows the total value of the account (gold, inventory, storages and
	/// equipped items) when hovering the gold at the top of the inventory page.
	/// Uses the game's own hover text component. Display only.
	/// </summary>
	[HarmonyPatch]
	public static class TotalWealthHoverPatch {

		private static readonly HashSet<int> OurHovers = new HashSet<int>();
		private static bool _loggedError;
		private static bool _subscribed;

		/// <summary>Only default game mode accounts are saved and added together.</summary>
		private static bool IsDefaultMode =>
			PlayerData.Instance != null && PlayerData.Instance.GameMode == GameMode.Default;

		[InitializeOnce(OnSceneLoad = API.Utility.Scenes.Game)]
		private static void InitializeOnce() {
			if (_subscribed) return;
			_subscribed = true;
			// Prices refresh every minute. Saving then keeps the stored figure at
			// most a minute behind when the account logs out or the game closes.
			OldIdleAPI.OnMarketPricesFetched += _ => Calculator.MainThread.Post(SaveOwnWealth);
		}

		private static void SaveOwnWealth() {
			try {
				if (PlayerData.Instance == null || PlayerData.Instance.Inventory == null) return;
				if (!IsDefaultMode || !OldIdleAPI.IsInitialized()) return;
				if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != API.Utility.Scenes.Game) return;
				// Always the market based figure, so every account is saved the same way.
				AccountWealthStore.Save(PlayerData.Instance.Username, TotalWealth(false));
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		/// <summary>Runs every time a character logs in.</summary>
		[Initialize]
		private static void Initialize() {
			try {
				OurHovers.Clear();
				if (PlayerData.Instance == null || PlayerData.Instance.Inventory == null) return;
				var inventory = PlayerData.Instance.Inventory;

				// Borrow the hover popup from any hover text the game already has.
				global::Popups.ShortHoverInfoPopup popup = null;
				foreach (var existing in Resources.FindObjectsOfTypeAll<HoverableInformationText>()) {
					if (existing == null || existing._popup == null) continue;
					popup = existing._popup;
					break;
				}

				if (inventory._goldIconImage != null) Attach(inventory._goldIconImage.gameObject, popup);
				if (inventory._goldAmountText != null && inventory._goldAmountText.transform.parent != null)
					Attach(inventory._goldAmountText.transform.parent.gameObject, popup);
			} catch (Exception e) {
				LogOnce(e);
			}
		}

		private static void Attach(GameObject target, global::Popups.ShortHoverInfoPopup popup) {
			var hover = target.GetComponent<HoverableInformationText>();
			if (hover == null) hover = target.AddComponent<HoverableInformationText>();
			if (hover._popup == null) hover._popup = popup;
			hover.SetCustomText(WealthText());

			// The hover only triggers on something the mouse can hit.
			var graphic = target.GetComponent<Graphic>();
			if (graphic != null) graphic.raycastTarget = true;

			OurHovers.Add(hover.GetInstanceID());
		}

		// Work the number out fresh each time the mouse moves onto the gold.
		[HarmonyPrefix]
		[HarmonyPatch(typeof(HoverableInformationText), nameof(HoverableInformationText.OnPointerEnter))]
		private static bool PrefixOnPointerEnter(HoverableInformationText __instance) {
			try {
				if (!OurHovers.Contains(__instance.GetInstanceID())) return true;
				if (!ModSettings.Features.TotalWealth.Value) return false;
				__instance.SetCustomText(WealthText());
			} catch (Exception e) {
				LogOnce(e);
			}
			return true;
		}

		private static string WealthText() {
			var vendorValue = ModSettings.Features.TotalWealthVendorValue.Value;
			if (!vendorValue && !OldIdleAPI.IsInitialized()) return "Total wealth: loading prices...";

			var own = TotalWealth(vendorValue);
			var text = "Total wealth: " + Numbers.Format(own) +
			           "\n<size=80%>Gold, inventory, storages and equipped items</size>";

			// Ironman accounts stand alone.
			if (!IsDefaultMode) return text;

			var username = PlayerData.Instance.Username;
			if (!vendorValue) AccountWealthStore.Save(username, own);

			var others = AccountWealthStore.LoadAll();
			others.RemoveAll(a => string.Equals(a.Username, username, StringComparison.OrdinalIgnoreCase));
			if (others.Count == 0) return text;

			var combined = own;
			text += "\n\n<size=85%>" + username + ": " + Numbers.Format(own) + " (now)";
			foreach (var other in others) {
				combined += other.Wealth;
				text += "\n" + other.Username + ": " + Numbers.Format(other.Wealth) +
				        " (" + AccountWealthStore.Age(other.SavedUtc) + ")";
			}
			text += "</size>\nAll accounts: " + Numbers.Format(combined);
			return text;
		}

		private static long TotalWealth(bool vendorValue) {
			var inventory = PlayerData.Instance.Inventory;
			var equipment = PlayerData.Instance.Equipment;
			var wealth = 0L;

			// Gold
			wealth += (long)Il2CppSystem.Decimal.ToDouble(inventory.Gold);

			// Inventory
			var slots = inventory.InventoryItems;
			for (var i = 0; slots != null && i < slots.Length; i++) {
				var slot = slots[i];
				if (slot == null) continue;
				wealth += ValueOf(slot.Item, slot.ItemAmount, vendorValue);
			}

			// Storages
			try {
				var storages = PlayerData.Instance.Storages;
				if (storages != null) {
					var ids = new Il2CppSystem.Collections.Generic.List<int>(storages.GetAllStorageItemIds());
					for (var i = 0; i < ids.Count; i++) {
						if (!ItemDatabase.ItemList.TryGetValue(ids[i], out var item)) continue;
						wealth += ValueOf(item, storages.GetStoredAmount(ids[i]), vendorValue);
					}
				}
			} catch (Exception e) {
				LogOnce(e);
			}

			// Equipment
			var equipped = equipment != null ? equipment._equippedItems : null;
			if (equipped != null) {
				foreach (var entry in equipped) {
					var amount = entry.Key == EquipmentSlot.Ammunition ? equipment._equippedAmmunitionAmount : 1;
					wealth += ValueOf(entry.Value, amount, vendorValue);
				}
			}

			return wealth;
		}

		private static long ValueOf(Item item, long amount, bool vendorValue) {
			if (item == null || amount <= 0) return 0;

			if (!vendorValue && !item.CanNotBeTraded &&
			    OldIdleAPI.MarketPrices.TryGetValue(item.ItemId, out var price)) {
				var value = price.GetPriceDependingOnSetting();
				if (value > 0) return value * amount;
			}

			// No market price: fall back to what the game shop pays.
			return item.CanNotBeSoldToGameShop ? 0 : item.BaseValue * amount;
		}

		private static void LogOnce(Exception e) {
			if (_loggedError) return;
			_loggedError = true;
			IdleLog.Error("Total wealth display failed.", e);
		}
	}
}
