using IdlePlus.Attributes;
using IdlePlus.Settings.Types;
using IdlePlus.Unity;
using IdlePlus.Utilities.Extensions;
using TMPro;
using UnityEngine;

namespace IdlePlus.Settings.Unity {
	
	[RegisterIl2Cpp]
	public class DropdownSettingsEntry : MonoBehaviour {
		// Needed so Unity can hand us instances it creates itself, such as clones.
		public DropdownSettingsEntry(System.IntPtr pointer) : base(pointer) { }


		public DropdownSetting Setting;
		private bool _initialized;
		
		private TextMeshProUGUI _description;
		private IdlePlusDropdown _dropdown;
		private Michsky.MUIP.CustomDropdown _custom;
		private GameObject _restart;

		public void Initialize() {
			if (_initialized) return;
			_initialized = true;

			_description = gameObject.FindAndUse<TextMeshProUGUI>(Types.Setting.DescriptionField);
			_dropdown = gameObject.Find(DropdownSetting.DropdownField).Use<IdlePlusDropdown>();
			_restart = gameObject.Find(Types.Setting.RestartField);

			_description.SetText(Setting.Description);
			_restart.SetActive(Setting.Dirty);
			
			_dropdown.Items = Setting.Options;
			_dropdown.SelectedIndex = Setting.State;
			_custom = _dropdown.GetComponent<Michsky.MUIP.CustomDropdown>();
			// The number the change event hands us arrives corrupted on the game's
			// current engine version, so only use the event as a signal and read
			// the chosen option from the dropdown itself.
			_dropdown.OnValueChanged.Listen(_ => OnDropdownChanged());
		}
		
		public void Setup() {
			_dropdown.SelectedIndex = Setting.State;
			Refresh();
		}

		public void Refresh() {
			_restart.SetActive(Setting.Dirty);
		}
		
		private void OnSelectedChanged(int index) {
			if (index == Setting.State) return;
			global::IdlePlus.Utilities.IdleLog.Info($"Setting {Setting.Id} changed to option {index}.");
			Setting.Set(index);
			Refresh();
			ModSettings.Save();
		}

		// Also watch what the dropdown shows, in case the event doesn't arrive at all.
		public void Update() => OnDropdownChanged();

		private void OnDropdownChanged() {
			if (!_initialized || _custom == null || Setting == null) return;
			var shown = _custom.selectedItemIndex;
			if (shown < 0 || shown >= Setting.Options.Length || shown == Setting.State) return;
			OnSelectedChanged(shown);
			_dropdown.SelectedIndex = shown;
		}
	}
}