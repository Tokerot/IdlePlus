using System;
using Databases;
using HarmonyLib;
using IdlePlus.Utilities;
using Navigation;
using PlayerMarket;
using UnityEngine;

namespace IdlePlus.Calculator {

	/// <summary>
	/// Opens the game's own "create buy offer" form with the item, amount and
	/// price already filled in. This only changes what is on screen: the offer
	/// is not created until the player presses the game's confirm button.
	/// </summary>
	public static class MarketActions {

		/// <summary>
		/// While <c>Time.unscaledTime</c> is below this, <see cref="MarketConfirmGuard"/>
		/// refuses every offer confirmation. See the guard for why.
		/// </summary>
		internal static float BlockConfirmUntil;

		private const float GuardSeconds = 1.0f;

		public static void OpenBuyOffer(Item item, long amount, long price) {
			if (item == null) return;
			var nav = NavigationManager.Instance;
			if (nav == null) { IdleLog.Warn("Can't open the market, the navigation isn't ready."); return; }

			var intAmount = (int)Math.Max(1, Math.Min(amount, int.MaxValue));
			var intPrice = (int)Math.Max(1, Math.Min(price, int.MaxValue));

			Arm();
			nav.NavigateTo(Content.PlayerMarket, 0);

			// Give the page a moment to become active before filling in the form.
			IdleTasks.Delay(0.15f, () => {
				var page = FindMarketPage();
				if (page == null) { IdleLog.Warn("Couldn't find the player market page."); return; }
				Arm();
				page.CreateBuyOfferWithPreselectedItem(item, intAmount, intPrice, null);
				IdleLog.Info($"Opened a prefilled buy offer: {intAmount} x {item.Name} at {intPrice}. Not submitted.");
			});
		}

		private static void Arm() => BlockConfirmUntil = Time.unscaledTime + GuardSeconds;

		private static PlayerMarketPage FindMarketPage() {
			foreach (var page in Resources.FindObjectsOfTypeAll<PlayerMarketPage>()) {
				if (page != null && page.gameObject.scene.IsValid()) return page;
			}
			return null;
		}
	}

	/// <summary>
	/// Safety net for the rule that this mod never performs a game action. For
	/// one second after we open a prefilled offer form, every path that would
	/// actually create an offer is blocked. A person can't press confirm that
	/// fast, so this only ever stops the mod itself (or a game change we didn't
	/// anticipate) from submitting something.
	/// </summary>
	[HarmonyPatch]
	public static class MarketConfirmGuard {

		private static bool Allow(string what) {
			if (Time.unscaledTime >= MarketActions.BlockConfirmUntil) return true;
			IdleLog.Error($"Blocked '{what}' right after prefilling an offer. Idle Plus never submits offers.");
			return false;
		}

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketOffer), nameof(PlayerMarketOffer.OnConfirmButtonPressed))]
		private static bool OfferConfirmButton() => Allow("OnConfirmButtonPressed");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketOffer), nameof(PlayerMarketOffer.ConfirmBuyOffer))]
		private static bool OfferConfirmBuy() => Allow("ConfirmBuyOffer");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketOffer), nameof(PlayerMarketOffer.ConfirmSellOffer))]
		private static bool OfferConfirmSell() => Allow("ConfirmSellOffer");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketPage), nameof(PlayerMarketPage.OnBuyOfferConfirmationPressed))]
		private static bool PageConfirmBuy() => Allow("OnBuyOfferConfirmationPressed");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketPage), nameof(PlayerMarketPage.OnSellOfferConfirmationPressed))]
		private static bool PageConfirmSell() => Allow("OnSellOfferConfirmationPressed");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketPage), nameof(PlayerMarketPage.OnBuyOfferConfirmedInternal))]
		private static bool PageConfirmBuyInternal() => Allow("OnBuyOfferConfirmedInternal");

		[HarmonyPrefix]
		[HarmonyPatch(typeof(PlayerMarketPage), nameof(PlayerMarketPage.OnSellOfferConfirmedInternal))]
		private static bool PageConfirmSellInternal() => Allow("OnSellOfferConfirmedInternal");
	}
}
