using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using IdlePlus.Utilities;

namespace IdlePlus.Calculator {

	/// <summary>
	/// Runs actions on Unity's main thread. Drained once per frame from
	/// <see cref="IdlePlusBehaviour"/>.
	/// </summary>
	public static class MainThread {
		private static readonly ConcurrentQueue<Action> Queue = new ConcurrentQueue<Action>();

		public static void Post(Action action) => Queue.Enqueue(action);

		public static void Drain() {
			while (Queue.TryDequeue(out var action)) {
				try { action(); }
				catch (Exception e) { IdleLog.Error("Error in main thread action.", e); }
			}
		}
	}

	/// <summary>
	/// Reads the offers and average prices of items from the public Idle
	/// Clans market API. Read-only, the same data the official API docs expose.
	/// </summary>
	public static class MarketDepth {

		private const string Url = "https://query.idleclans.com/api/PlayerMarket/items/prices/latest/comprehensive/";
		private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(60);

		private static readonly HttpClient Http = CreateClient();
		private static readonly Dictionary<int, KeyValuePair<DateTime, MarketInfo>> Cache =
			new Dictionary<int, KeyValuePair<DateTime, MarketInfo>>();

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-CraftCalculator");
			return client;
		}

		/// <summary>
		/// Fetch the sell offers for the given items. The callback runs on the
		/// main thread with the offers per item, plus an error message if any
		/// item couldn't be fetched (those items get an empty list).
		/// </summary>
		public static void Fetch(IEnumerable<int> itemIds, Action<Dictionary<int, MarketInfo>, string> callback) {
			var ids = new List<int>(new HashSet<int>(itemIds));
			Task.Run(async () => {
				var result = new Dictionary<int, MarketInfo>();
				string error = null;

				foreach (var id in ids) {
					lock (Cache) {
						if (Cache.TryGetValue(id, out var cached) && DateTime.UtcNow - cached.Key < CacheTime) {
							result[id] = cached.Value;
							continue;
						}
					}

					try {
						var json = await Http.GetStringAsync(Url + id).ConfigureAwait(false);
						var levels = MarketMath.Parse(json);
						result[id] = levels;
						lock (Cache) Cache[id] = new KeyValuePair<DateTime, MarketInfo>(DateTime.UtcNow, levels);
					} catch (Exception e) {
						result[id] = null;
						error = e.InnerException?.Message ?? e.Message;
					}
				}

				MainThread.Post(() => callback(result, error));
			});
		}
	}
}
