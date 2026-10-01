using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Whim.SliceLayout;

/// <summary>
/// Commands for the <see cref="SliceLayoutPlugin"/>.
/// </summary>
public class SliceLayoutCommands : PluginCommands
{
	private readonly ISliceLayoutPlugin _sliceLayoutPlugin;

	/// <summary>
	/// Creates a new instance of the slice layout commands.
	/// </summary>
	/// <param name="sliceLayoutPlugin"></param>
	public SliceLayoutCommands(ISliceLayoutPlugin sliceLayoutPlugin)
		: base(sliceLayoutPlugin.Name)
	{
		_sliceLayoutPlugin = sliceLayoutPlugin;

		_ = Add(
				identifier: "set_insertion_type.swap",
				title: "Set slice insertion type to swap",
				callback: () => _sliceLayoutPlugin.WindowInsertionType = WindowInsertionType.Swap
			)
			.Add(
				identifier: "set_insertion_type.rotate",
				title: "Set slice insertion type to rotate",
				callback: () => _sliceLayoutPlugin.WindowInsertionType = WindowInsertionType.Rotate
			)
			.Add(
				identifier: "window.promote",
				title: "Promote window in stack",
				callback: () => _sliceLayoutPlugin.PromoteWindowInStack()
			)
			.Add(
				identifier: "window.demote",
				title: "Demote window in stack",
				callback: () => _sliceLayoutPlugin.DemoteWindowInStack()
			)
			.Add(
				identifier: "focus.promote",
				title: "Promote focus in stack",
				callback: () => _sliceLayoutPlugin.PromoteFocusInStack()
			)
			.Add(
				identifier: "focus.demote",
				title: "Demote focus in stack",
				callback: () => _sliceLayoutPlugin.DemoteFocusInStack()
			)
			// Ctrl+W and Ctrl+Shift+W are the only two commands with a default keybind. They carry a
			// modifier so they don't swallow the letter "w" while the user is typing, and unlike the
			// per-cell commands below they aren't specific to any one cell, so binding them by default
			// is a reasonable default rather than a preference.
			.Add(
				identifier: "window.cycle",
				title: "Cycle to the next window in the cell",
				callback: () => _sliceLayoutPlugin.CycleWindowInStack(),
				keybind: new Keybind(IKeybind.Ctrl, VIRTUAL_KEY.VK_W)
			)
			.Add(
				identifier: "window.cycle.reverse",
				title: "Cycle to the previous window in the cell",
				callback: () => _sliceLayoutPlugin.CycleFocusInStackReverse(),
				keybind: new Keybind(IKeybind.CtrlShift, VIRTUAL_KEY.VK_W)
			)
			// No default keybind: like the per-cell commands, this one is a preference rather than
			// something every session wants, and the letter would be better left to the application.
			.Add(
				identifier: "window.toggle_cell_outlines",
				title: "Toggle the cell outlines",
				callback: () => _sliceLayoutPlugin.ShowCellOutlines = !_sliceLayoutPlugin.ShowCellOutlines
			);

		// One command per cell, so that each cell can be bound to its own keybind. The cell's index
		// travels as the action's payload, because a command's callback takes no arguments.
		for (int cellIndex = 0; cellIndex < _sliceLayoutPlugin.HeapStackCellCount; cellIndex++)
		{
			int cell = cellIndex;
			_ = Add(
					identifier: $"window.move_to_cell.{cell}",
					title: $"Move window to cell {cell}",
					callback: () => _sliceLayoutPlugin.MoveWindowToCell(cell)
				)
				.Add(
					identifier: $"window.swap_with_cell.{cell}",
					title: $"Swap window with cell {cell}",
					callback: () => _sliceLayoutPlugin.SwapWindowWithCell(cell)
				);
		}
	}
}
