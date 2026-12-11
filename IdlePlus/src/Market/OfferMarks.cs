using System;
using System.Globalization;
using IdlePlus.IdleClansAPI;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using PlayerMarket;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IdlePlus.Market {

	/// <summary>
	/// On the player's own offers on the market page: a small line saying
	/// whether the offer is still the best price, or what price now beats it.
	/// Compares the offer the game already shows with the public prices the mod
	/// refreshes every minute. Information only.
	/// </summary>
	public static class OfferMarks {

		private const string MarkName = "IdlePlusOfferMark";
		private static float _next;
		private static bool _told;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (Time.unscaledTime < _next) return;
			_next = Time.unscaledTime + 1f;
			try {
				var on = ModSettings.Features.OfferMarks.Value;
				var entries = UnityEngine.Object.FindObjectsOfType<OfferEntry>();
				if (entries == null) return;
				foreach (var entry in entries) {
					if (entry == null) continue;
					var text = on ? TextFor(entry) : null;
					var found = entry.transform.Find(MarkName);
					if (text == null) { if (found != null && found.gameObject.activeSelf) found.gameObject.SetActive(false); continue; }
					var mark = found != null ? found.GetComponent<TextMeshProUGUI>() : Make(entry);
					if (mark == null) continue;
					if (!mark.gameObject.activeSelf) mark.gameObject.SetActive(true);
					if (mark.text != text) mark.text = text;
				}
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Offer marks failed.", e);
			}
		}

		private static string TextFor(OfferEntry entry) {
			if (entry.IsEmpty) return null;
			var offer = entry.MarketOffer;
			if (offer == null || offer.AmountLeft <= 0 || offer.Price <= 0) return null;
			if (!OldIdleAPI.MarketPrices.TryGetValue(offer.ItemId, out var price) || price == null) return null;
			if (entry.IsBuyOffer) {
				if (price.HighestBuyPrice <= 0) return null;
				return price.HighestBuyPrice > offer.Price
					? "<color=#FF8A7A>Outbid: " + price.HighestBuyPrice.ToString("N0", CultureInfo.InvariantCulture) + "</color>"
					: "<color=#7CE08A>Best buy offer</color>";
			}
			if (price.LowestSellPrice <= 0) return null;
			return price.LowestSellPrice < offer.Price
				? "<color=#FF8A7A>Undercut: " + price.LowestSellPrice.ToString("N0", CultureInfo.InvariantCulture) + "</color>"
				: "<color=#7CE08A>Lowest price</color>";
		}

		private static TextMeshProUGUI Make(OfferEntry entry) {
			var like = entry._priceText;
			if (like == null) return null;
			var holder = new GameObject(MarkName);
			var rect = holder.AddComponent<RectTransform>();
			rect.SetParent(entry.transform, false);
			holder.AddComponent<LayoutElement>().ignoreLayout = true;
			var text = holder.AddComponent<TextMeshProUGUI>();
			text.font = like.font;
			text.fontSharedMaterial = like.fontSharedMaterial;
			text.enableAutoSizing = false;
			text.fontSize = Mathf.Max(12f, like.fontSize * 0.62f);
			text.alignment = TextAlignmentOptions.TopRight;
			text.enableWordWrapping = false;
			text.overflowMode = TextOverflowModes.Overflow;
			text.raycastTarget = false;
			text.richText = true;
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
			rect.sizeDelta = new Vector2(240, 24);
			rect.anchoredPosition = new Vector2(-12, -6);
			var size = entry.GetComponent<RectTransform>();
			IdleLog.Info("Offer marks: an offer card is " + (size != null ? size.rect.size.ToString() : "?") + ", price text size " + like.fontSize + ".");
			return text;
		}
	}
}
