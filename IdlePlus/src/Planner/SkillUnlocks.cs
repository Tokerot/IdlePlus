using System;
using System.Collections.Generic;
using Databases;
using IdlePlus.BestInSlot;
using Player;
using Scripts.Shared.Data.Content.Skills;

namespace IdlePlus.Planner {

	/// <summary>
	/// A Planner page: for every skill, the player's level and the next things
	/// that level opens up, from the game's own task list.
	/// </summary>
	public static class SkillUnlocks {

		private class Unlock { public int Level; public string Name; }

		private static Dictionary<Skill, List<Unlock>> _bySkill;

		private static void Read() {
			_bySkill = new Dictionary<Skill, List<Unlock>>();
			var tasks = TaskDatabase.Tasks;
			if (tasks == null) return;
			foreach (var byType in tasks) {
				if (byType.Value == null || byType.Key == IdleMMOServer.Scripts.Shared.Tasks.TaskType.Combat) continue;
				foreach (var pair in byType.Value) {
					var task = pair.Value;
					if (task == null || task.Hidden || task.Skill == Skill.None) continue;
					var name = GearAdvisor.EnemyName(task);
					if (string.IsNullOrEmpty(name)) continue;
					if (!_bySkill.TryGetValue(task.Skill, out var list)) _bySkill[task.Skill] = list = new List<Unlock>();
					list.Add(new Unlock { Level = task.LevelRequirement, Name = name });
				}
			}
			foreach (var list in _bySkill.Values) list.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : string.CompareOrdinal(a.Name, b.Name));
		}

		public static string Page(List<string> lines) {
			var data = PlayerData.Instance;
			if (data == null || data.Skills == null) { lines.Add("Log in first."); return ""; }
			if (_bySkill == null || _bySkill.Count == 0) Read();
			var skills = new List<Skill>(_bySkill.Keys);
			skills.Sort((a, b) => string.CompareOrdinal(GearAdvisor.SkillName(a), GearAdvisor.SkillName(b)));
			lines.Add("<color=#9AA3B2>Skill<pos=14%>Level<pos=21%>Opens next<pos=56%>After that</color>");
			var open = 0;
			foreach (var skill in skills) {
				var level = data.Skills.GetLevel(skill);
				var list = _bySkill[skill];
				// Things that open at the same level go on one line.
				var coming = new List<KeyValuePair<int, string>>();
				foreach (var unlock in list) {
					if (unlock.Level <= level) continue;
					if (coming.Count > 0 && coming[coming.Count - 1].Key == unlock.Level)
						coming[coming.Count - 1] = new KeyValuePair<int, string>(unlock.Level, coming[coming.Count - 1].Value + ", " + unlock.Name);
					else coming.Add(new KeyValuePair<int, string>(unlock.Level, unlock.Name));
				}
				var line = GearAdvisor.SkillName(skill) + "<pos=14%>" + level + "<pos=21%>";
				if (coming.Count == 0) line += "<color=#7CE08A>Everything is open</color>";
				else {
					open++;
					line += "<color=#FFD060>" + coming[0].Key + "</color>  " + Short(coming[0].Value, 34) +
					        "  <color=#9AA3B2>(" + (coming[0].Key - level) + " to go)</color>";
					if (coming.Count > 1) {
						line += "<pos=56%><color=#B8BECC>" + coming[1].Key + "  " + Short(coming[1].Value, 26);
						if (coming.Count > 2) line += ";  " + coming[2].Key + "  " + Short(coming[2].Value, 22);
						line += "</color>";
					}
				}
				lines.Add(line);
			}
			return open == 0
				? "Every task in every skill is open to this character."
				: "The level in yellow is where the next task of that skill opens. Taken from the game's own task list; a few tasks also need a level in a second skill, which is not shown.";
		}

		private static string Short(string text, int most) => text.Length <= most ? text : text.Substring(0, most - 1).TrimEnd(' ', ',') + "...";
	}
}
