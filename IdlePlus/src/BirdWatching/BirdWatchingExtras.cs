using System;
using System.Globalization;
using HarmonyLib;
using Assets.Scripts.UI.Profile;
using IdlePlus.API.Utility.Game;
using IdlePlus.Settings;
using IdlePlus.Utilities;
using Navigation;
using Popups;
using Profile;
using Scripts.Shared.Data.Content.Skills;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BirdWatching {

	/// <summary>
	/// The places besides its own page where Bird Watching shows up like a
	/// real skill: the "you are idle" line on the profile, the experience
	/// popups, and the profile's list of skills. All of it is drawn locally.
	/// </summary>
	public static class BirdWatchingExtras {

		private const string ProfileEntryName = "IdlePlusBirdWatchingSkill";
		private const string IdleSuffix = "watching birds";

		// The game's popup needs one of its own skills to draw; the picture is swapped for the bird.
		private const Skill PopupStandIn = Skill.Foraging;
		private const float PopupWatch = 12f;

		private static float _nextLook, _popupUntil = -1f;
		private static float _popupSeenAt = -10f;        // when one of our popups was last on screen
		private static bool _loggedError, _loggedPopupError;

		private static UIProfileUserInfo _userInfo;
		private static ProgressDrops _drops;

		private static GameObject _profileEntry;
		private static TextMeshProUGUI _profileLevel;
		private static Image _profileFill;
		private static Main.HoverableInformationText _profileHover;

		/// <summary>Called every frame.</summary>
		public static void Tick() {
			try {
				if (Time.unscaledTime < _popupUntil) PaintPopups();

				if (Time.unscaledTime < _nextLook) return;
				_nextLook = Time.unscaledTime + 0.5f;

				var nav = NavigationManager.Instance;
				if (nav == null) { _profileEntry = null; _userInfo = null; _drops = null; return; }
				if (!ModSettings.Features.BirdWatching.Value) {
					if (_profileEntry != null) { Object.Destroy(_profileEntry); _profileEntry = null; }
					return;
				}

				IdleLine(nav);
				ProfileEntry(nav);
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Bird watching extras failed.", e);
			}
		}

		#region "You are currently idle watching birds."

		private static void IdleLine(NavigationManager nav) {
			if (!BirdWatching.Idle) return;
			if (_userInfo == null) {
				var home = nav._pageCanvas != null ? nav._pageCanvas.Find("HomePage") : null;
				if (home == null) return;
				_userInfo = home.GetComponentInChildren<UIProfileUserInfo>(true);
				if (_userInfo == null) return;
			}
			// The game builds the line from this text plus the timer, so changing it here
			// keeps the "(35s)" counting. It sets the text again whenever the activity changes.
			var text = _userInfo._currentActivityBaseText;
			if (string.IsNullOrEmpty(text) || text.Contains(IdleSuffix)) return;
			var trimmed = text.TrimEnd();
			_userInfo._currentActivityBaseText = trimmed.EndsWith(".")
				? trimmed.Substring(0, trimmed.Length - 1) + " " + IdleSuffix + "."
				: trimmed + " (" + IdleSuffix + ")";
		}

		#endregion

		#region Experience popups

		/// <summary>
		/// Makes the popup's hover text name Bird Watching instead of the stand-in skill.
		/// Set up by hand so that, if the game ever changes, only this hover is lost.
		/// </summary>
		public static void Apply(Harmony harmony) {
			try {
				var target = AccessTools.Method(typeof(ItemChangeEntry), nameof(ItemChangeEntry.GetExperienceHoverText));
				if (target == null) { IdleLog.Warn("Bird watching: the popup's hover text can't be renamed in this game version."); return; }
				harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(BirdWatchingExtras), nameof(PostfixHoverText))));
			} catch (Exception e) {
				IdleLog.Error("Bird watching: couldn't rename the popup's hover text.", e);
			}
		}

		private static void PostfixHoverText(ReceivedExperience experience, ref string __result) {
			try {
				// Only while one of our popups is on screen, and only for the stand-in skill.
				if (experience == null || experience.Skill != PopupStandIn) return;
				if (Time.unscaledTime - _popupSeenAt > 1f || string.IsNullOrEmpty(__result)) return;
				var name = PopupStandIn.ToString();
				var at = __result.IndexOf(name, StringComparison.OrdinalIgnoreCase);
				__result = at >= 0
					? __result.Substring(0, at) + "Bird Watching" + __result.Substring(at + name.Length)
					: "Bird Watching: +" + experience.Experience.ToString("N0", CultureInfo.InvariantCulture) + " xp";
			} catch { /* the game's own text stays */ }
		}

		/// <summary>A bird was spotted: show the game's experience popup for it.</summary>
		public static void Spotted(int experience) {
			try {
				if (_drops == null) _drops = Object.FindObjectOfType<ProgressDrops>();
				if (_drops == null || !_drops.isActiveAndEnabled) return;
				_drops.SetupExpDrop(PopupStandIn, experience, true);
				_popupUntil = Time.unscaledTime + PopupWatch;
			} catch (Exception e) {
				if (_loggedPopupError) return;
				_loggedPopupError = true;
				IdleLog.Error("Bird watching: couldn't show the experience popup.", e);
			}
		}

		// While our popup is on screen, give it the bird's picture. The player is idle, so a
		// popup that holds nothing but the stand-in skill's experience can only be ours.
		private static void PaintPopups() {
			try {
				if (_drops == null) return;
				var sprite = BirdIcon.Sprite;

				var feed = _drops._itemChangeFeed;
				var lane = feed != null ? feed._gains : null;
				if (lane != null) {
					Paint(lane._visible, sprite);
					Paint(lane._exiting, sprite);
				}

				// The older style of popup, if the game is set to use it.
				var entries = _drops._expEntryObjects;
				if (entries != null && !_drops._useItemChangeFeed)
					foreach (var entry in entries)
						if (entry != null && entry.gameObject.activeInHierarchy && entry._itemImage != null)
							entry._itemImage.sprite = sprite;
			} catch (Exception e) {
				_popupUntil = -1f;
				if (_loggedPopupError) return;
				_loggedPopupError = true;
				IdleLog.Error("Bird watching: couldn't draw the experience popup.", e);
			}
		}

		private static void Paint(Il2CppSystem.Collections.Generic.List<ItemChangeEntry> entries, Sprite sprite) {
			if (entries == null) return;
			for (var i = 0; i < entries.Count; i++) {
				var entry = entries[i];
				if (entry == null) continue;
				var card = entry.Card;
				if (card.Pet != Skill.None || card.LineCount != 0) continue;
				var experience = card.Experience;
				if (experience == null || experience.Length != 1) continue;
				var first = experience[0];
				if (first == null || first.Skill != PopupStandIn) continue;
				var icons = entry._experienceIconViews;
				if (icons == null || icons.Count == 0 || icons[0] == null) continue;
				if (icons[0].sprite != sprite) icons[0].sprite = sprite;
				// Keep looking after it for as long as it stays up (a hovered popup doesn't leave).
				_popupSeenAt = Time.unscaledTime;
				if (_popupUntil < Time.unscaledTime + 2f) _popupUntil = Time.unscaledTime + 2f;
			}
		}

		#endregion

		#region The profile's list of skills

		private static void ProfileEntry(NavigationManager nav) {
			if (_profileEntry == null) {
				var home = nav._pageCanvas != null ? nav._pageCanvas.Find("HomePage") : null;
				var skills = home != null ? home.GetComponentInChildren<UIProfileSkills>(true) : null;
				var holder = skills != null ? skills._skillHolder : null;
				if (holder == null) return;

				var existing = holder.Find(ProfileEntryName);
				if (existing != null) Object.Destroy(existing.gameObject);

				var template = holder.GetComponentInChildren<UIProfileSkill>(true);
				if (template == null) return; // the game hasn't filled the list yet
				var levelColour = template._levelTextColourCaptured ? template._levelTextColour : Color.white;

				var clone = Object.Instantiate(template.gameObject, holder);
				clone.name = ProfileEntryName;
				clone.transform.SetAsLastSibling();
				var own = clone.GetComponent<UIProfileSkill>();
				if (own != null) Object.DestroyImmediate(own);

				var icon = clone.transform.Find("SkillIcon");
				if (icon != null) {
					var image = icon.GetComponent<Image>();
					if (image != null) { image.sprite = BirdIcon.Sprite; image.preserveAspect = true; }
				}
				var level = clone.transform.Find("LevelText");
				_profileLevel = level != null ? level.GetComponent<TextMeshProUGUI>() : null;
				if (_profileLevel != null) _profileLevel.color = levelColour;
				var fill = clone.transform.Find("ProgressBackground/ProgressImage");
				_profileFill = fill != null ? fill.GetComponent<Image>() : null;

				_profileHover = clone.GetComponent<Main.HoverableInformationText>();
				if (_profileHover != null) {
					try { _profileHover.TextProvider = null; } catch { /* keeps the custom text below */ }
				}

				var button = clone.GetComponent<Button>();
				if (button != null) {
					button.onClick = new Button.ButtonClickedEvent();
					button.onClick.AddListener((UnityAction)(() => {
						try { BirdWatchingPage.Show(); }
						catch (Exception e) { IdleLog.Error("Couldn't open the bird watching page.", e); }
					}));
				}
				_profileEntry = clone;
			}

			if (!_profileEntry.activeInHierarchy) return;
			var now = BirdWatching.Level;
			var experience = BirdWatching.Experience;
			var from = SkillUtils.GetExperienceForLevel(now);
			var to = SkillUtils.GetExperienceForLevel(now + 1);
			var done = to <= from ? 1f : Mathf.Clamp01((experience - from) / (float)(to - from));

			if (_profileLevel != null) _profileLevel.text = "Lv. " + now;
			if (_profileFill != null) {
				if (_profileFill.type == Image.Type.Filled) _profileFill.fillAmount = done;
				else {
					var rect = _profileFill.rectTransform;
					rect.anchorMax = new Vector2(done, rect.anchorMax.y);
				}
			}
			if (_profileHover != null) {
				// Laid out like the game's own skill hovers.
				var text = "<b>Bird Watching</b>\nExp: " + experience.ToString("N0", CultureInfo.InvariantCulture);
				if (to > from)
					text += "/" + to.ToString("N0", CultureInfo.InvariantCulture) +
					        "\nExp. to lvl: " + (to - experience).ToString("N0", CultureInfo.InvariantCulture);
				if (_profileHover.CustomText != text) _profileHover.SetCustomText(text);
			}
		}

		#endregion
	}
}
