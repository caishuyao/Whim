namespace Whim.SliceLayout;

/// <summary>
/// The type of insertion to use when adding a window to a slice.
/// </summary>
public enum WindowInsertionType
{
	/// <summary>
	/// Swap the window with the existing window in the slice.
	/// </summary>
	Swap,

	/// <summary>
	/// Insert the window into the slice, pushing the existing window down the stack.
	/// </summary>
	Rotate,
}

/// <summary>
/// <see cref="SliceLayoutPlugin"/> provides commands and functionality for the <see cref="SliceLayoutEngine"/>.
/// <see cref="SliceLayoutPlugin"/> does not load the <see cref="SliceLayoutEngine"/> - that is done when creating
/// a workspace via dispatching <see cref="AddWorkspaceTransform"/>.
/// </summary>
public interface ISliceLayoutPlugin : IPlugin
{
	/// <summary>
	/// The name of the action that promotes a window in the stack to the next-higher slice.
	/// </summary>
	string PromoteWindowActionName { get; }

	/// <summary>
	/// The name of the action that demotes a window in the stack to the next-lower slice.
	/// </summary>
	string DemoteWindowActionName { get; }

	/// <summary>
	/// The name of the action that promotes the focus in the stack to the next-higher slice.
	/// </summary>
	string PromoteFocusActionName { get; }

	/// <summary>
	/// The name of the action that demotes the focus in the stack to the next-lower slice.
	/// </summary>
	string DemoteFocusActionName { get; }

	/// <summary>
	/// The name of the action that cycles to the next window in the focused cell's stack.
	/// </summary>
	string CycleWindowActionName { get; }

	/// <summary>
	/// The name of the action that cycles to the previous window in the focused cell's stack.
	/// </summary>
	string CycleWindowReverseActionName { get; }

	/// <summary>
	/// The name of the action that moves a window into a cell, given the cell's index as the
	/// payload.
	/// </summary>
	string MoveWindowToCellActionName { get; }

	/// <summary>
	/// The name of the action that swaps a cell's windows with another cell, given the other cell's
	/// index as the payload.
	/// </summary>
	string SwapWindowWithCellActionName { get; }

	/// <summary>
	/// The name of the action which turns the cell outlines on and off.
	/// </summary>
	string ToggleCellOutlinesActionName { get; }

	/// <summary>
	/// Whether the heap stack layout outlines its cells outside of a drag. Off by default: the
	/// outlines are a deliberate choice, not something every session wants on screen.
	/// </summary>
	bool ShowCellOutlines { get; set; }

	/// <summary>
	/// The number of cells the heap stack layout has. This decides how many
	/// <c>move_to_cell</c> and <c>swap_with_cell</c> commands get registered.
	/// </summary>
	int HeapStackCellCount { get; set; }

	/// <summary>
	/// Cycles to the next window in the given window's cell, and focuses it.
	/// </summary>
	/// <param name="window">
	/// The window whose cell to cycle. If <see langword="null"/>, then it defaults to the last
	/// active window.
	/// </param>
	void CycleWindowInStack(IWindow? window = null);

	/// <summary>
	/// Cycles to the previous window in the given window's cell, and focuses it.
	/// </summary>
	/// <param name="window">
	/// The window whose cell to cycle. If <see langword="null"/>, then it defaults to the last
	/// active window.
	/// </param>
	void CycleFocusInStackReverse(IWindow? window = null);

	/// <summary>
	/// Moves the given window to the top of the cell at <paramref name="cellIndex"/>.
	/// </summary>
	/// <param name="cellIndex">
	/// The cell to move the window into.
	/// </param>
	/// <param name="window">
	/// The window to move. If <see langword="null"/>, then it defaults to the last active window.
	/// </param>
	void MoveWindowToCell(int cellIndex, IWindow? window = null);

	/// <summary>
	/// Swaps the whole stack of the given window's cell with the cell at
	/// <paramref name="cellIndex"/>.
	/// </summary>
	/// <param name="cellIndex">
	/// The cell to swap with.
	/// </param>
	/// <param name="window">
	/// The window whose cell to swap. If <see langword="null"/>, then it defaults to the last
	/// active window.
	/// </param>
	void SwapWindowWithCell(int cellIndex, IWindow? window = null);

	/// <summary>
	/// The type of insertion to use when adding a window to a slice.
	/// </summary>
	WindowInsertionType WindowInsertionType { get; set; }

	/// <summary>
	/// Promotes the given window in the stack.
	/// </summary>
	/// <param name="window">
	/// The window to promote. If <see langword="null"/>, then it defaults to the last active window.
	/// is used.
	/// </param>
	void PromoteWindowInStack(IWindow? window = null);

	/// <summary>
	/// Demotes the given window in the stack.
	/// </summary>
	/// <param name="window">
	/// The window to demote. If <see langword="null"/>, then it defaults to the last active window.
	/// is used.
	/// </param>
	void DemoteWindowInStack(IWindow? window = null);

	/// <summary>
	/// Promotes the focus to the next slice with a lower order - see <see cref="SliceArea.Order"/>.
	/// </summary>
	/// <param name="window">
	/// The current window. If <see langword="null"/>, then it defaults to the last active window.
	/// is used.
	/// </param>
	void PromoteFocusInStack(IWindow? window = null);

	/// <summary>
	/// Demotes the focus to the next slice with a higher order - see <see cref="SliceArea.Order"/>.
	/// </summary>
	/// <param name="window">
	/// The current window. If <see langword="null"/>, then it defaults to the last active window.
	/// is used.
	/// </param>
	void DemoteFocusInStack(IWindow? window = null);
}
