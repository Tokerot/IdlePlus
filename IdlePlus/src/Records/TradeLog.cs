using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Databases;
using HarmonyLib;
using IdlePlus.Utilities;
using IdlePlus.Webhooks;
using Player;
using Popups;
using UnityEngine;

namespace IdlePlus.Records {

	/// <summary>
	/// A record of items sent to other players and received from them, kept per
	/// character in a file on this computer. Sent items are noted when the
	/// player presses the game's own send button and the items then leave the
	/// inventory; received items when the game tells of them. The mod only
	/// listens; it sends nothing and claims nothing.
	/// </summary>
	[HarmonyPatch]
	public static class TradeLog {

		private class Sending { public string To; public int ItemId; public long Amount, Before; public float At; }

		private static readonly List<Sending> Pending = new List<Sending>();
		// What was last seen waiting in the box of received items: "sender|item" and how many.
		private static readonly Dictionary<string, long> Box = new Dictionary<string, long>();
		private static string _for;
		private static bool _told, _boxKnown;   // false until the box has been seen once for this character

		private static string Me() {
			var data = PlayerData.Instance;
			return data != null ? data.Username : null;
		}

		private static string Safe(string name) {
			var safe = new StringBuilder();
			foreach (var c in name) safe.Append(char.IsLetterOrDigit(c) ? c : '_');
			return safe.ToString();
		}

		private static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "IdlePlus");
		private static string LogFile(string name) => Path.Combine(Folder, "trades-" + Safe(name) + ".csv");
		private static string BoxFile(string name) => Path.Combine(Folder, "trades-box-" + Safe(name) + ".txt");

		private static void Once(string what, Exception e) {
			if (_told) return;
			_told = true;
			IdleLog.Error("Trade history: " + what, e);
		}

		private static bool Ready() {
			var name = Me();
			if (string.IsNullOrEmpty(name)) return false;
			if (name == _for) return true;
			_for = name;
			Box.Clear();
			Pending.Clear();
			try {
				var file = BoxFile(name);
				_boxKnown = File.Exists(file);
				if (_boxKnown)
					foreach (var line in File.ReadAllLines(file)) {
						var split = line.LastIndexOf('=');
						if (split > 0 && long.TryParse(line.Substring(split + 1), out var amount)) Box[line.Substring(0, split)] = amount;
					}
			} catch (Exception e) { Once("the saved box could not be read.", e); }
			return true;
		}

		private static void SaveBox() {
			try {
				var text = new StringBuilder();
				foreach (var pair in Box) text.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
				File.WriteAllText(BoxFile(_for), text.ToString());
			} catch (Exception e) { Once("the box could not be saved.", e); }
		}

		private static void Write(string direction, string player, int itemId, long amount) {
			try {
				var file = LogFile(_for);
				var line = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "," + direction + "," +
				           (player ?? "").Replace(',', ' ') + "," + itemId + "," + BossDrops.ItemName(itemId).Replace(',', ' ') + "," + amount + "\n";
				if (!File.Exists(file)) File.WriteAllText(file, "time_utc,direction,player,item_id,item,amount\n");
				File.AppendAllText(file, line);
			} catch (Exception e) { Once("a trade could not be written.", e); }
		}

		private static long Owned(int itemId) {
			var data = PlayerData.Instance;
			var inventory = data != null ? data.Inventory : null;
			return inventory != null && ItemDatabase.ItemList.TryGetValue(itemId, out var item) && item != null
				? inventory.GetItemAmount(item, false, false, false) : 0;
		}

		#region Sent

		// The player pressed the game's send button: note what was asked, to confirm once it has left.
		[HarmonyPrefix]
		[HarmonyPatch(typeof(SendItemToPlayerPopup), nameof(SendItemToPlayerPopup.OnSendButtonPressed))]
		private static void PrefixSend(SendItemToPlayerPopup __instance) {
			try {
				if (__instance == null || !Ready()) return;
				var to = __instance._targetUsernameInputField != null ? (__instance._targetUsernameInputField.text ?? "").Trim() : "";
				var items = __instance._itemsToSend;
				if (to.Length == 0 || items == null || items.Count == 0) return;
				var typed = items.Count == 1 ? __instance.ParseAmountField() : 0;
				foreach (var pair in items) {
					long amount = typed > 0 ? typed : pair.Value;
					if (amount <= 0) continue;
					Pending.Add(new Sending { To = to, ItemId = pair.Key, Amount = amount, Before = Owned(pair.Key), At = Time.unscaledTime });
				}
			} catch (Exception e) { Once("a send could not be noted.", e); }
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			if (Pending.Count == 0) return;
			try {
				for (var i = Pending.Count - 1; i >= 0; i--) {
					var sending = Pending[i];
					var gone = sending.Before - Owned(sending.ItemId);
					if (gone >= sending.Amount) { Write("sent", sending.To, sending.ItemId, sending.Amount); Pending.RemoveAt(i); }
					else if (Time.unscaledTime - sending.At > 8f) Pending.RemoveAt(i);   // it never left: not sent
				}
			} catch (Exception e) { Pending.Clear(); Once("a send could not be confirmed.", e); }
		}

		#endregion

		#region Received

		// The game's list of what is waiting from other players. Anything more than was there
		// the last time it was seen has newly arrived.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(PlayerData), nameof(PlayerData.OnReceivedWithdrawableItems))]
		private static void PostfixBox(global::Network.ReceiveWithdrawableItemsFromPlayersMessage __0) {
			try {
				if (__0 == null || __0.Items == null || !Ready()) return;
				var now = new Dictionary<string, long>();
				foreach (var bySender in __0.Items) {
					var list = bySender.Value;
					if (list == null) continue;
					for (var i = 0; i < list.Count; i++) {
						var entry = list[i];
						if (entry == null) continue;
						var key = bySender.Key + "|" + entry.ItemId;
						now.TryGetValue(key, out var have);
						now[key] = have + entry.ItemAmount;
					}
				}
				foreach (var pair in now) {
					Box.TryGetValue(pair.Key, out var before);
					// What was already waiting the first time the box is seen is not news.
					if (pair.Value <= before || !_boxKnown) continue;
					var split = pair.Key.LastIndexOf('|');
					var sender = pair.Key.Substring(0, split);
					string shown = null;
					try { if (__0.SenderDisplayNames != null && __0.SenderDisplayNames.ContainsKey(sender)) shown = __0.SenderDisplayNames[sender]; } catch { }
					Write("received", string.IsNullOrEmpty(shown) ? sender : shown, int.Parse(pair.Key.Substring(split + 1)), pair.Value - before);
				}
				Box.Clear();
				foreach (var pair in now) Box[pair.Key] = pair.Value;
				_boxKnown = true;
				SaveBox();
			} catch (Exception e) { Once("received items could not be noted.", e); }
		}

		// An item arriving while the box is open on screen.
		[HarmonyPostfix]
		[HarmonyPatch(typeof(ItemWithdrawalPlayerSection), nameof(ItemWithdrawalPlayerSection.OnItemReceivedFromPlayer))]
		private static void PostfixArrived(int __0, int __1, string __2, string __3) {
			try {
				if (__1 <= 0 || string.IsNullOrEmpty(__2) || !Ready()) return;
				Write("received", string.IsNullOrEmpty(__3) ? __2 : __3, __0, __1);
				var key = __2 + "|" + __0;
				Box.TryGetValue(key, out var have);
				Box[key] = have + __1;
				SaveBox();
			} catch (Exception e) { Once("an arriving item could not be noted.", e); }
		}

		#endregion

		/// <summary>The Planner's page: newest first. Returns the note under it.</summary>
		public static string Page(List<string> lines) {
			if (!Ready()) { lines.Add("Log in first."); return ""; }
			var file = LogFile(_for);
			var rows = File.Exists(file) ? File.ReadAllLines(file) : new string[0];
			if (rows.Length <= 1) {
				lines.Add("Nothing yet. Items you send to players, and items players send you, are listed here from now on.");
				return "Kept in a file on this computer, per character.";
			}
			lines.Add("<color=#9AA3B2>When<pos=16%>What<pos=32%>Player<pos=50%>Item<pos=84%>Amount</color>");
			var shown = 0;
			for (var i = rows.Length - 1; i >= 1 && shown < 280; i--) {
				var row = rows[i].Split(',');
				if (row.Length < 6) continue;
				var when = row[0];
				if (DateTime.TryParseExact(row[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
					    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time))
					when = time.ToLocalTime().ToString("MMM d  " + global::IdlePlus.Utilities.Clock.Hm, CultureInfo.InvariantCulture);
				var sent = row[1] == "sent";
				var kind = row[1] == "vault_in" ? "<color=#FFD060>Vault deposit by</color>" : row[1] == "vault_out" ? "<color=#FFD060>Vault withdrawal by</color>"
					: sent ? "<color=#FF8A7A>Sent to</color>" : "<color=#7CE08A>Received from</color>";
				long.TryParse(row[5], out var amount);
				lines.Add(when + "<pos=16%>" + kind +
				          "<pos=32%>" + row[2] + "<pos=50%>" + row[4] + "<pos=84%>" + amount.ToString("N0", CultureInfo.InvariantCulture));
				shown++;
			}
			return "Items sent to and received from other players, newest first. The full record is the file trades-" + Safe(_for) + ".csv in the mod's folder.";
		}
	}
}
