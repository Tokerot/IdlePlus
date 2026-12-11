using System;
using System.Collections.Generic;

namespace IdlePlus.Tabs {

	/// <summary>
	/// The ways several game windows can be arranged on the screen. "Tabs" puts
	/// them all in the same place so only one shows; the others split the
	/// screen, like dragging a window to the top of the screen in Windows.
	/// </summary>
	public static class TabLayouts {

		public const string Tabs = "tabs";
		/// <summary>Ordinary separate windows that the mod never moves. What a new install starts with.</summary>
		public const string Free = "free";
		public static readonly string[] Ids = { Free, Tabs, "columns", "rows", "grid", "main" };
		public static readonly string[] Names = { "Normal windows", "Tabs (one at a time)", "Side by side", "Stacked", "Grid", "One large + rest" };

		public static string NameOf(string id) {
			var index = Array.IndexOf(Ids, id);
			return index >= 0 ? Names[index] : Names[0];
		}

		/// <summary>Where each of <paramref name="count"/> windows goes inside <paramref name="area"/>.</summary>
		public static List<Win32.RECT> Cells(string layout, int count, Win32.RECT area) {
			var cells = new List<Win32.RECT>();
			if (count <= 0) return cells;
			switch (layout) {
				case "columns":
					for (var i = 0; i < count; i++) cells.Add(Cell(area, i, count, 0, 1));
					break;
				case "rows":
					for (var i = 0; i < count; i++) cells.Add(Cell(area, 0, 1, i, count));
					break;
				case "grid": {
					var columns = (int)Math.Ceiling(Math.Sqrt(count));
					var rows = (int)Math.Ceiling(count / (double)columns);
					for (var i = 0; i < count; i++) {
						int row = i / columns, column = i % columns;
						// The last row may have fewer windows: let them share its full width.
						var inRow = row == rows - 1 ? count - row * columns : columns;
						cells.Add(Cell(area, column, inRow, row, rows));
					}
					break;
				}
				case "main": {
					if (count == 1) { cells.Add(area); break; }
					// The first window takes the left 60%, the rest are stacked on the right.
					var split = area.Left + (int)Math.Round(area.Width * 0.6);
					cells.Add(new Win32.RECT { Left = area.Left, Top = area.Top, Right = split, Bottom = area.Bottom });
					var side = new Win32.RECT { Left = split, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
					for (var i = 0; i < count - 1; i++) cells.Add(Cell(side, 0, 1, i, count - 1));
					break;
				}
				default:
					for (var i = 0; i < count; i++) cells.Add(area);
					break;
			}
			return cells;
		}

		// Cell (column, row) of a columns x rows split, without gaps or overlaps from rounding.
		private static Win32.RECT Cell(Win32.RECT area, int column, int columns, int row, int rows) {
			return new Win32.RECT {
				Left = area.Left + area.Width * column / columns,
				Right = area.Left + area.Width * (column + 1) / columns,
				Top = area.Top + area.Height * row / rows,
				Bottom = area.Top + area.Height * (row + 1) / rows
			};
		}
	}
}
