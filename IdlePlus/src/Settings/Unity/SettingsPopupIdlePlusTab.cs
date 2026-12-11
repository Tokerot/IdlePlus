using System;
using IdlePlus.Attributes;
using IdlePlus.Utilities;
using IdlePlus.Utilities.Extensions;
using Popups;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UI.ProceduralImage;

namespace IdlePlus.Settings.Unity {
	
	[RegisterIl2Cpp(typeof(ISettingsPopupTab))]
	public class SettingsPopupIdlePlusTab : MonoBehaviour {
		// Needed so Unity can hand us instances it creates itself, such as clones.
		public SettingsPopupIdlePlusTab(System.IntPtr pointer) : base(pointer) { }


		public static SettingsPopupIdlePlusTab Instance { get; private set; }
		private static readonly Color BackgroundColor = new Color(0, 0, 0, 0.25f);
		
		private GameObject _scroll;
		private GameObject _container;
		
		private bool _initialized;
		
		public SettingsTab Tab => SettingsTab.Chat;
		public bool RequireConnection => false;

		public void Initialize() {
			if (_initialized) return;
			_initialized = true;

			try {
				// Copy the scroll view from the chat tab.
				_scroll = Instantiate(transform.parent.Find("ChatSection/ContentScrollView"), transform, false).gameObject;
				_scroll.name = "ScrollView";
			
				// Set up the size and position of the scroll.
				// Our panel takes the same area as the game's own chat panel, and the
				// list fills it, leaving room at the top for the build text and close button.
				var ownRect = GetComponent<RectTransform>();
				var chatRect = transform.parent.Find("ChatSection").GetComponent<RectTransform>();
				ownRect.anchorMin = chatRect.anchorMin;
				ownRect.anchorMax = chatRect.anchorMax;
				ownRect.pivot = chatRect.pivot;
				ownRect.offsetMin = chatRect.offsetMin;
				ownRect.offsetMax = chatRect.offsetMax;
				ownRect.localScale = chatRect.localScale;
				IdleLog.Info($"Settings tab area: anchors {chatRect.anchorMin} - {chatRect.anchorMax}, size {chatRect.rect.size}");

				var scrollRect = _scroll.GetComponent<RectTransform>();
				scrollRect.anchorMin = Vec2.Vec(0, 0);
				scrollRect.anchorMax = Vec2.Vec(1, 1);
				scrollRect.pivot = Vec2.Vec(0.5f, 0.5f);
				scrollRect.offsetMin = Vec2.Vec(20, 20);
				scrollRect.offsetMax = Vec2.Vec(-20, -75);
			
				// Add a background to the scroll.
				_scroll.DestroyComponent<Image>(true);
				_scroll.With<ProceduralImage>().color = BackgroundColor;
				_scroll.With<UniformModifier>().radius = 5;
			
				// Fix the scroll wheel.
				var wheelObj = _scroll.FindNonNull("Scrollbar Vertical");
				wheelObj.Use<RectTransform>().sizeDelta = Vec2.Vec(10, 0);
				wheelObj.Use<UniformModifier>().radius = 0;
				wheelObj.FindAndUse<UniformModifier>("Sliding Area/Handle").radius = 2;

				// Remove the entries from the scroll.
				_container = _scroll.FindAndUse("Viewport/ChatChannelConfigurationContainer", o => o.name = "Container");
				_container.DestroyComponent<ProceduralImage, UniformModifier>();
				_container.DestroyChildren();
				_container.Use<VerticalLayoutGroup>(group => {
					group.padding.left = 0;
					group.childAlignment = TextAnchor.UpperCenter;
				});
			
				// Create the sections.
				foreach (var category in ModSettings.Categories) {
					var section = SettingsSection.GetPrefab();
					section.SetParent(_container, false, 1000);
					section.Use<SettingsSection>().Initialize(category);
				}
			} catch (Exception e) {
				IdleLog.Error("Failed to initialize Idle Plus settings tab.", e);
			}

			try {
				// Use the game's own font for our windows if no task card has supplied it yet.
				if (global::IdlePlus.Calculator.CraftCalculatorPopup.Font == null) {
					var anyText = transform.parent.parent.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
					if (anyText != null) global::IdlePlus.Calculator.CraftCalculatorPopup.Font = anyText.font;
				}
				global::IdlePlus.Theme.ThemePicker.AddOpenButton(transform);
				global::IdlePlus.TexturePack.TexturePackWindow.AddOpenButton(transform);
				global::IdlePlus.Planner.PlannerWindow.AddOpenButton(transform);
				global::IdlePlus.Wiki.WikiWindow.AddOpenButton(transform);
			} catch (Exception e) {
				IdleLog.Error("Failed to add the colour wheel button.", e);
			}
		}

		public void Awake() {
			Instance = this;
		}

		public void Setup() {
			Initialize();
		}
	}
}