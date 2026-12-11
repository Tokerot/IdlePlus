using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using IdlePlus.BestInSlot;
using IdlePlus.Calculator;
using IdlePlus.Utilities;
using Player;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.Clan {

	/// <summary>
	/// A window with the experience each member of the player's clan gained over
	/// the last 24 hours and the last 7 days, and the skill each trained most.
	/// From the game's public service: the player's name is used to find the
	/// clan, and the clan's name to read its figures.
	/// </summary>
	public static class ClanExperience {

		private const string Api = "https://query.idleclans.com/api/";

		private class Member {
			public string Name;
			public double Day, Week;
			public string Skill;   // most trained over the week
		}

		private static readonly HttpClient Http = CreateClient();
		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("IdlePlus-mod");
			return client;
		}

		private static readonly Regex Guild = new Regex("\"guildName\":\"([^\"]+)\"", RegexOptions.Compiled);
		private static readonly Regex Row = new Regex("\"username\":\"([^\"]+)\",\"totalExperience\":([\\d.eE+]+)", RegexOptions.Compiled);
		private static readonly Regex Skill = new Regex("\"(\\w+)\":\\{\"experience\":([\\d.eE+]+)", RegexOptions.Compiled);

		private static GameObject _root;
		private static TextMeshProUGUI _title, _text, _sortLabel;
		private static bool _byDay, _told;
		private static int _request;

		private static readonly object Lock = new object();
		private static List<Member> _arrived, _shown;
		private static string _arrivedError, _arrivedClan, _clan;
		private static int _arrivedFor = -1;

		public static void Show() {
			try {
				var data = PlayerData.Instance;
				var name = data != null ? data.Username : null;
				if (string.IsNullOrEmpty(name)) return;
				if (_root == null) Build();
				_root.SetActive(true);
				Load(name);
			} catch (Exception e) { IdleLog.Error("Clan experience: could not open.", e); }
		}

		private static void Hide() { if (_root != null) _root.SetActive(false); }

		private static double Number(string text) =>
			double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

		private static void Load(string player) {
			_text.text = "Fetching the clan's figures...";
			var request = ++_request;
			var known = _clan;
			Task.Run(async () => {
				List<Member> members = null;
				string error = null, clan = known;
				try {
					if (clan == null) {
						var profile = await Http.GetStringAsync(Api + "Player/profile/" + Uri.EscapeDataString(player)).ConfigureAwait(false);
						var match = Guild.Match(profile);
						if (!match.Success) throw new InvalidOperationException("this character is not in a clan");
						clan = Regex.Unescape(match.Groups[1].Value);
					}
					var week = await Http.GetStringAsync(Api + "Clan/" + Uri.EscapeDataString(clan) + "/experience?hours=168").ConfigureAwait(false);
					var day = await Http.GetStringAsync(Api + "Clan/" + Uri.EscapeDataString(clan) + "/experience?hours=24").ConfigureAwait(false);
					var byName = new Dictionary<string, Member>();
					for (var pass = 0; pass < 2; pass++) {
						var json = pass == 0 ? week : day;
						var rows = Row.Matches(json);
						for (var i = 0; i < rows.Count; i++) {
							var name = Regex.Unescape(rows[i].Groups[1].Value);
							if (!byName.TryGetValue(name, out var member)) byName[name] = member = new Member { Name = name };
							var gained = Number(rows[i].Groups[2].Value);
							if (pass == 0) {
								member.Week = gained;
								// The member's skills run up to the next member's row.
								var from = rows[i].Index;
								var to = i + 1 < rows.Count ? rows[i + 1].Index : json.Length;
								double best = 0;
								foreach (Match skill in Skill.Matches(json.Substring(from, to - from))) {
									var amount = Number(skill.Groups[2].Value);
									if (amount > best) { best = amount; member.Skill = skill.Groups[1].Value; }
								}
							} else member.Day = gained;
						}
					}
					members = new List<Member>(byName.Values);
				} catch (Exception e) { error = "The clan's figures could not be fetched: " + e.Message; }
				lock (Lock) { _arrived = members; _arrivedError = error; _arrivedClan = clan; _arrivedFor = request; }
			});
		}

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				if (_root == null || !_root.activeSelf) return;
				if (PlayerData.Instance == null || Input.GetKeyDown(KeyCode.Escape)) { Hide(); return; }
				List<Member> members;
				string error, clan;
				lock (Lock) {
					if (_arrivedFor != _request) return;
					members = _arrived; error = _arrivedError; clan = _arrivedClan;
					_arrivedFor = -1;
				}
				if (error != null) { _text.text = error; return; }
				_clan = clan;
				_shown = members;
				Fill();
			} catch (Exception e) {
				if (_told) return;
				_told = true;
				IdleLog.Error("Clan experience failed.", e);
			}
		}

		private static string Amount(double value) {
			if (value >= 1e9) return (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B";
			if (value >= 1e6) return (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
			if (value >= 1e4) return (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K";
			return value <= 0 ? "-" : value.ToString("N0", CultureInfo.InvariantCulture);
		}

		private static void Fill() {
			_title.text = "Clan experience" + (_clan != null ? " - " + _clan : "");
			_sortLabel.text = _byDay ? "Sorted by: 24 hours" : "Sorted by: 7 days";
			if (_shown == null || _shown.Count == 0) { _text.text = "No experience was recorded for this clan in the last 7 days."; return; }
			_shown.Sort((a, b) => _byDay ? b.Day.CompareTo(a.Day) : b.Week.CompareTo(a.Week));
			double day = 0, week = 0;
			foreach (var member in _shown) { day += member.Day; week += member.Week; }
			var me = PlayerData.Instance != null ? PlayerData.Instance.Username : null;
			var text = new StringBuilder();
			text.Append("<color=#9AA3B2><pos=6%>Member<pos=40%>24 hours<pos=56%>7 days<pos=72%>Trained most (7 days)</color>\n");
			var place = 0;
			foreach (var member in _shown) {
				place++;
				if (place > 40) break;
				var mine = me != null && string.Equals(me, member.Name, StringComparison.OrdinalIgnoreCase);
				text.Append(mine ? "<color=#FFD060>" : "").Append(place).Append("<pos=6%>").Append(member.Name)
					.Append("<pos=40%>").Append(Amount(member.Day))
					.Append("<pos=56%>").Append(Amount(member.Week))
					.Append("<pos=72%>").Append(member.Skill ?? "-")
					.Append(mine ? "</color>" : "").Append('\n');
			}
			text.Append("<b><pos=6%>Whole clan<pos=40%>").Append(Amount(day)).Append("<pos=56%>").Append(Amount(week)).Append("</b>");
			_text.text = text.ToString();
		}

		private static void Build() {
			_root = new GameObject("IdlePlusClanExperience");
			global::IdlePlus.Unity.PopupStyle.Register(_root);
			_root.SetActive(false);
			Object.DontDestroyOnLoad(_root);
			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30010;
			var scaler = _root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920, 1080);
			scaler.matchWidthOrHeight = 0.5f;
			_root.AddComponent<GraphicRaycaster>();

			var dim = LoadoutWindow.NewRect("Dim", _root.transform);
			LoadoutWindow.Stretch(dim);
			dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
			var dimButton = dim.gameObject.AddComponent<Button>();
			dimButton.transition = Selectable.Transition.None;
			dimButton.onClick.AddListener((UnityAction)Hide);

			const float width = 980f, height = 960f;
			var panel = LoadoutWindow.NewRect("Panel", _root.transform);
			panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
			panel.sizeDelta = new Vector2(width, height);
			panel.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

			var header = LoadoutWindow.NewRect("Header", panel);
			header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
			header.sizeDelta = new Vector2(0, 56);
			header.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.19f, 0.25f, 1f);
			_title = CraftCalculatorPopup.Text("Title", header, "Clan experience", 26, TextAlignmentOptions.Left);
			LoadoutWindow.Stretch(_title.rectTransform, 20, 0, 330, 0);
			_title.fontStyle = FontStyles.Bold;
			_title.enableWordWrapping = false;
			_title.overflowMode = TextOverflowModes.Ellipsis;
			var close = LoadoutWindow.MakeButton("Close", header, "X", Hide);
			close.anchorMin = close.anchorMax = close.pivot = new Vector2(1, 0.5f);
			close.anchoredPosition = new Vector2(-10, 0);
			close.sizeDelta = new Vector2(40, 40);
			var sort = LoadoutWindow.MakeButton("Sort", header, "Sorted by: 7 days", () => { _byDay = !_byDay; Fill(); });
			sort.anchorMin = sort.anchorMax = sort.pivot = new Vector2(1, 0.5f);
			sort.anchoredPosition = new Vector2(-60, 0);
			sort.sizeDelta = new Vector2(250, 38);
			_sortLabel = sort.GetComponentInChildren<TextMeshProUGUI>(true);
			_sortLabel.fontSize = 17;

			_text = CraftCalculatorPopup.Text("Text", panel, "", 17, TextAlignmentOptions.TopLeft);
			LoadoutWindow.Stretch(_text.rectTransform, 24, 50, 24, 70);
			_text.richText = true;
			_text.enableWordWrapping = false;
			_text.overflowMode = TextOverflowModes.Truncate;

			var note = CraftCalculatorPopup.Text("Note", panel,
				"Experience gained by each member, from the game's public service. Your own row is in yellow.",
				14, TextAlignmentOptions.BottomLeft);
			note.rectTransform.anchorMin = new Vector2(0, 0); note.rectTransform.anchorMax = new Vector2(1, 0);
			note.rectTransform.pivot = new Vector2(0.5f, 0);
			note.rectTransform.anchoredPosition = new Vector2(0, 12);
			note.rectTransform.sizeDelta = new Vector2(-48, 30);
			note.color = new Color(0.63f, 0.66f, 0.72f, 1f);
		}
	}
}
