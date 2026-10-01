using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Whim.SliceLayout;

public partial record SliceLayoutEngine
{
	/// <summary>
	/// The index of the first cell which holds no windows, or <see langword="null"/> when every cell
	/// is occupied.
	/// </summary>
	internal int? FirstEmptyCellIndex()
	{
		for (int idx = 0; idx < _stackedCells.Count; idx++)
		{
			if (_stackedCells[idx].Count == 0)
			{
				return idx;
			}
		}

		return null;
	}

	/// <summary>
	/// The index of the deepest cell which holds a window, or -1 when the layout is empty.
	/// </summary>
	/// <remarks>
	/// This is the cell a split extends. Trailing empty cells don't count: <see cref="AreaHelpers.Prune"/>
	/// collapses them, so they have no rectangle on screen and the user can't drop onto them. Going
	/// by the last occupied cell instead means the deepest cell you can actually see is always the
	/// one that can be split.
	/// </remarks>
	internal int LastOccupiedCellIndex()
	{
		for (int idx = _stackedCells.Count - 1; idx >= 0; idx--)
		{
			if (_stackedCells[idx].Count > 0)
			{
				return idx;
			}
		}

		return -1;
	}

	/// <summary>
	/// The index of the first non-empty cell, or -1 when there are none.
	/// <br />
	/// <see cref="GetCellOutlines"/> starts from here, so this is what turns a position in that
	/// list back into the cell number the user thinks in (C0, C4).
	/// </summary>
	internal int FirstOccupiedCellIndex()
	{
		for (int idx = 0; idx < _stackedCells.Count; idx++)
		{
			if (_stackedCells[idx].Count > 0)
			{
				return idx;
			}
		}

		return -1;
	}

	/// <param name="window"></param>
	internal int FindCellIndex(IWindow window)
	{
		for (int idx = 0; idx < _stackedCells.Count; idx++)
		{
			if (_stackedCells[idx].Contains(window))
			{
				return idx;
			}
		}

		return -1;
	}

	/// <summary>
	/// The cell each window belongs to, in <see cref="_windows"/> order. This is the test hook for
	/// asserting cell membership.
	/// </summary>
	/// <returns></returns>
	/// <summary>
	/// The windows, in the flattened cell order. This is the test hook for asserting which window is
	/// where.
	/// </summary>
	internal ImmutableList<IWindow> Windows => _windows;

	/// <summary>
	/// How many cells the layout currently has. This grows when the user splits a cell, and stops at
	/// <see cref="SliceLayouts.HeapStackMaxCells"/>.
	/// </summary>
	internal int StackedCellCount => _stackedCells.Count;

	internal int[] GetWindowCellIndices()
	{
		int[] indices = new int[_windows.Count];
		int windowIdx = 0;
		for (int cellIdx = 0; cellIdx < _stackedCells.Count; cellIdx++)
		{
			foreach (IWindow _ in _stackedCells[cellIdx])
			{
				indices[windowIdx] = cellIdx;
				windowIdx++;
			}
		}

		return indices;
	}

	/// <summary>
	/// Moves the non-empty cells' contents forward, so that the cells hold no gaps. The cells keep
	/// their geometry - only their contents move.
	/// </summary>
	/// <param name="cells"></param>
	/// <remarks>
	/// A drag leaves a hole behind in the window's old cell. Filling it means taking every non-empty
	/// cell's stack, in cell order, and writing them back into the cells from the front. This matches
	/// the placement rule - a new window goes into the first empty cell - so cells stay packed.
	/// </remarks>
	internal static ImmutableList<ImmutableList<IWindow>> CompactCells(ImmutableList<ImmutableList<IWindow>> cells)
	{
		List<ImmutableList<IWindow>> packed = [.. cells.Where(cell => cell.Count > 0)];

		ImmutableList<ImmutableList<IWindow>>.Builder builder = ImmutableList.CreateBuilder<ImmutableList<IWindow>>();
		for (int idx = 0; idx < cells.Count; idx++)
		{
			builder.Add(idx < packed.Count ? packed[idx] : ImmutableList<IWindow>.Empty);
		}

		return builder.ToImmutable();
	}

	/// <summary>
	/// Handles a window drag which was dropped on <paramref name="point"/>. A plain drag moves the
	/// window onto the target cell's stack; holding Ctrl exchanges the two cells' whole stacks;
	/// holding Shift cuts the target cell in half and gives the dragged window the new half. The
	/// first two compact the cells afterwards so no cell is left with a hole.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="point"></param>
	internal SliceLayoutEngine DragWindowToPoint(IWindow window, IPoint<double> point)
	{
		if (!HasExplicitCells)
		{
			return this;
		}

		int sourceIndex = FindCellIndex(window);
		if (sourceIndex < 0)
		{
			Logger.Debug($"{window} isn't in a cell, so there's nothing to drag");
			return this;
		}

		int targetIndex = GetCellIndexAtPoint(point);
		if (targetIndex < 0)
		{
			Logger.Debug($"Dropped {window} on nothing, so the layout stays as it is");
			return this;
		}

		// Read the modifiers here rather than at the start of the drag: this runs when the mouse
		// button comes up, which is the first moment we know where the window is going.
		bool isShiftDown = _context.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_SHIFT);
		bool isCtrlDown = _context.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_CONTROL);

		// Only the deepest cell can be split, so that a split always extends the spine rather than
		// chopping a hole in the middle of the layout. Splitting is checked before the "dropped on
		// itself" bail out, because cutting the deepest cell in half and leaving the window in the
		// lower half is a meaningful thing to do even when the window never left its own cell.
		//
		// Anywhere else - over a shallower cell, or once there are as many cells as there can be -
		// the drag falls through to the ordinary stacked drag.
		int deepestCell = LastOccupiedCellIndex();
		if (isShiftDown && !isCtrlDown && targetIndex == deepestCell)
		{
			if (_stackedCells.Count >= SliceLayouts.HeapStackMaxCells)
			{
				Logger.Debug(
					$"The layout already has {SliceLayouts.HeapStackMaxCells} cells, "
						+ $"so cell {targetIndex} can't be split"
				);
			}
			else
			{
				return SplitCell(sourceIndex, targetIndex, window);
			}
		}
		else if (isShiftDown && !isCtrlDown)
		{
			Logger.Debug(
				$"Shift was held, but only the deepest cell ({deepestCell}) can be split, "
					+ $"and the window landed on cell {targetIndex}"
			);
		}

		if (sourceIndex == targetIndex)
		{
			Logger.Debug($"Dropped {window} back onto its own cell");
			return this;
		}

		// A plain drag moves the window onto the target cell's stack, which is the everyday action.
		// Holding Ctrl instead exchanges the two cells' whole stacks, which is the rarer one and so
		// sits behind a modifier.
		ImmutableList<ImmutableList<IWindow>> cells = isCtrlDown
			? SwapCells(sourceIndex, targetIndex)
			: MoveWindowIntoCell(window, sourceIndex, targetIndex);

		cells = CompactCells(cells);

		Logger.Debug(
			$"Dragged {window} from cell {sourceIndex} to cell {targetIndex} "
				+ $"({(isCtrlDown ? "swapped" : "stacked")})"
		);

		ImmutableList<(IWindow Window, int CellIndex)> origins = _minimizedCellOrigins;
		return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows, cells, origins);
	}

	/// <summary>
	/// Cuts the target cell in half and gives the dragged window the new half, leaving the target's
	/// own stack in the other half.
	/// <br />
	/// Unlike the other drags this doesn't compact the cells. A split is positional - the whole
	/// point is that the new cell sits where the tree says it does - so packing the cells forward
	/// would immediately undo it.
	/// </summary>
	/// <param name="sourceIndex">The cell the window is being dragged out of.</param>
	/// <param name="targetIndex">The cell to cut in half.</param>
	/// <param name="window"></param>
	/// <returns></returns>
	private SliceLayoutEngine SplitCell(int sourceIndex, int targetIndex, IWindow window)
	{
		ImmutableList<ImmutableList<IWindow>> cells = _stackedCells
			.SetItem(sourceIndex, _stackedCells[sourceIndex].Remove(window))
			.Insert(targetIndex + 1, [window]);

		ParentArea newRootArea = SliceLayouts.SplitCellArea(RootArea, targetIndex);

		// Every cell below the new one has moved down a place, so the cells we remembered minimized
		// windows from have to move with them.
		ImmutableList<(IWindow Window, int CellIndex)> origins =
		[
			.. _minimizedCellOrigins.Select(origin =>
				origin.CellIndex > targetIndex
					? (origin.Window, origin.CellIndex + 1)
					: (origin.Window, origin.CellIndex)
			),
		];

		Logger.Debug($"Split cell {targetIndex} to give {window} a cell of its own at {targetIndex + 1}");

		return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows, cells, origins, newRootArea);
	}

	/// <summary>
	/// Whether a Shift drag which dropped on <paramref name="targetIndex"/> would split the layout.
	/// <br />
	/// Note that this doesn't ask whether splitting would be *visible*. When the deepest cell holds
	/// nothing but the dragged window, the half it leaves behind is empty, pruning collapses it
	/// into the new cell, and the layout looks exactly as it did before - the split still happens,
	/// it just costs a cell rather than showing the user a new rectangle.
	/// </summary>
	/// <param name="targetIndex">The cell the window was dropped on.</param>
	/// <returns></returns>
	private bool CanSplitCell(int targetIndex) =>
		HasExplicitCells
		&& _stackedCells.Count < SliceLayouts.HeapStackMaxCells
		&& targetIndex >= 0
		&& targetIndex == LastOccupiedCellIndex();

	/// <summary>
	/// The rectangles of the cells which are currently on screen, in cell order.
	/// <br />
	/// The deepest cell - the only one a Shift drag can split - is the last entry. This is what the
	/// split preview outlines the layout with, so that the user can see which cell they are over
	/// without having to remember how deep the layout goes.
	/// </summary>
	/// <param name="rectangle">The rectangle to lay the cells out in.</param>
	/// <param name="monitor">The monitor being laid out.</param>
	/// <returns></returns>
	internal ImmutableList<IRectangle<int>> GetCellOutlines(IRectangle<int> rectangle, IMonitor monitor)
	{
		if (!HasExplicitCells || _windows.Count == 0)
		{
			return [];
		}

		// Lay the windows out and read each cell's rectangle off the head of its stack, rather than
		// going through DoLayout: that appends the minimized windows, which live in their own strip
		// and have nothing to do with the cells.
		SliceRectangleItem[] items = new SliceRectangleItem[_windows.Count];
		PrunedRootArea.DoParentLayout(rectangle, items);

		ImmutableList<IRectangle<int>>.Builder outlines = ImmutableList.CreateBuilder<IRectangle<int>>();

		int windowIndex = 0;
		foreach (ImmutableList<IWindow> cell in _stackedCells)
		{
			// Pruning drops the empty cells, so they're the ones without a rectangle to point at.
			if (cell.Count == 0)
			{
				continue;
			}

			IRectangle<int> cellRectangle = items[windowIndex].Rectangle;
			windowIndex += cell.Count;

			if (outlines.Count == 0 || outlines[^1] != cellRectangle)
			{
				outlines.Add(cellRectangle);
			}
		}

		return outlines.ToImmutable();
	}

	/// <summary>
	/// Where the cell holding <paramref name="window"/> sits in the list
	/// <see cref="GetCellOutlines"/> returns, or -1 when it isn't in any of them.
	/// <br />
	/// This is not the cell's index: pruning drops the empty cells, so the two drift apart as soon
	/// as anything is missing from the middle of the layout. An empty cell is skipped without
	/// contributing an outline, exactly as <see cref="GetCellOutlines"/> skips it.
	/// </summary>
	/// <param name="window">The window to look for, or null for the focused window's absence.</param>
	/// <returns></returns>
	internal int GetOutlineIndexForWindow(IWindow? window)
	{
		if (window is null || !HasExplicitCells)
		{
			return -1;
		}

		int outlineIndex = 0;
		foreach (ImmutableList<IWindow> cell in _stackedCells)
		{
			if (cell.Count == 0)
			{
				continue;
			}

			if (cell.Contains(window))
			{
				return outlineIndex;
			}

			outlineIndex++;
		}

		return -1;
	}

	/// <summary>
	/// Where the dragged window would end up if the user split the deepest cell right now, or
	/// <see langword="null"/> when the drag wouldn't split anything.
	/// <br />
	/// This is what the split preview's border is drawn around. It doesn't change the layout - it
	/// builds the split layout, asks it where the window would be, and throws it away.
	/// </summary>
	/// <param name="window">The window being dragged.</param>
	/// <param name="point">The cursor position, relative to the monitor's working area.</param>
	/// <param name="rectangle">The rectangle to lay the windows out in.</param>
	/// <param name="monitor">The monitor being laid out.</param>
	/// <returns></returns>
	internal IRectangle<int>? GetSplitPreviewRectangle(
		IWindow window,
		IPoint<double> point,
		IRectangle<int> rectangle,
		IMonitor monitor
	)
	{
		if (!HasExplicitCells)
		{
			return null;
		}

		int sourceIndex = FindCellIndex(window);
		if (sourceIndex < 0)
		{
			return null;
		}

		// Only the deepest cell splits, so a border over anything else would be a lie.
		int targetIndex = GetCellIndexAtPoint(point);
		if (!CanSplitCell(targetIndex))
		{
			return null;
		}

		SliceLayoutEngine splitEngine = SplitCell(sourceIndex, targetIndex, window);

		foreach (IWindowState windowState in splitEngine.DoLayout(rectangle, monitor))
		{
			if (windowState.Window == window)
			{
				return windowState.Rectangle;
			}
		}

		return null;
	}

	/// <summary>
	/// Takes the window out of its cell and puts it on top of the target cell's stack. The top of a
	/// stack is its last window, which is the one the user can see.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="sourceIndex"></param>
	/// <param name="targetIndex"></param>
	private ImmutableList<ImmutableList<IWindow>> MoveWindowIntoCell(IWindow window, int sourceIndex, int targetIndex)
	{
		return _stackedCells
			.SetItem(sourceIndex, _stackedCells[sourceIndex].Remove(window))
			.SetItem(targetIndex, _stackedCells[targetIndex].Add(window));
	}

	/// <summary>
	/// Exchanges the two cells' whole stacks.
	/// </summary>
	/// <param name="sourceIndex"></param>
	/// <param name="targetIndex"></param>
	private ImmutableList<ImmutableList<IWindow>> SwapCells(int sourceIndex, int targetIndex) =>
		_stackedCells.SetItem(sourceIndex, _stackedCells[targetIndex]).SetItem(targetIndex, _stackedCells[sourceIndex]);

	/// <summary>
	/// The cell under the given point, or -1 when the point isn't on any cell. Empty cells have been
	/// pruned away by now, so only cells which are on screen can be dropped onto.
	/// </summary>
	/// <param name="point"></param>
	internal int GetCellIndexAtPoint(IPoint<double> point)
	{
		if (GetWindowAtPoint(point) is not (int, IWindow windowAtPoint))
		{
			return -1;
		}

		return FindCellIndex(windowAtPoint);
	}

	/// <summary>
	/// Moves the window to the top of another cell's stack, and focuses it.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="cellIndex"></param>
	internal SliceLayoutEngine MoveWindowToCell(IWindow window, int cellIndex)
	{
		if (!HasExplicitCells || cellIndex < 0 || cellIndex >= _stackedCells.Count)
		{
			Logger.Debug($"Can't move {window} to cell {cellIndex}");
			return this;
		}

		int sourceIndex = FindCellIndex(window);
		if (sourceIndex == cellIndex)
		{
			Logger.Debug($"{window} is already in cell {cellIndex}");
			return this;
		}

		ImmutableList<ImmutableList<IWindow>> cells =
			sourceIndex < 0
				? _stackedCells
				: _stackedCells.SetItem(sourceIndex, _stackedCells[sourceIndex].Remove(window));
		cells = cells.SetItem(cellIndex, cells[cellIndex].Add(window));

		Logger.Debug($"Moved {window} from cell {sourceIndex} to cell {cellIndex}");

		return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows, cells, _minimizedCellOrigins);
	}

	/// <summary>
	/// Swaps the whole stack of the window's cell with another cell. This swaps every window in both
	/// cells, not just the ones which happen to be visible.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="cellIndex"></param>
	internal SliceLayoutEngine SwapWindowWithCell(IWindow window, int cellIndex)
	{
		if (!HasExplicitCells || cellIndex < 0 || cellIndex >= _stackedCells.Count)
		{
			Logger.Debug($"Can't swap {window} with cell {cellIndex}");
			return this;
		}

		int sourceIndex = FindCellIndex(window);
		if (sourceIndex < 0)
		{
			Logger.Debug($"{window} isn't in a cell, so there's nothing to swap");
			return this;
		}

		if (sourceIndex == cellIndex)
		{
			Logger.Debug($"{window}'s cell is already cell {cellIndex}");
			return this;
		}

		ImmutableList<ImmutableList<IWindow>> cells = _stackedCells
			.SetItem(sourceIndex, _stackedCells[cellIndex])
			.SetItem(cellIndex, _stackedCells[sourceIndex]);

		Logger.Debug($"Swapped cell {sourceIndex} with cell {cellIndex}");

		ImmutableList<(IWindow Window, int CellIndex)> origins = _minimizedCellOrigins;
		return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows, cells, origins);
	}

	/// <summary>
	/// Rotates the cell's stack so that the next window along is on top, and focuses it. The cell's
	/// space doesn't change, so this is how the user reaches the windows a stacked cell hides.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="reverse"></param>
	internal SliceLayoutEngine CycleWindowInStack(IWindow window, bool reverse)
	{
		if (!HasExplicitCells)
		{
			Logger.Debug("Can't cycle: this layout doesn't manage its cells");
			return this;
		}

		int cellIndex = FindCellIndex(window);
		if (cellIndex < 0)
		{
			Logger.Debug($"{window} isn't in a cell, so there's nothing to cycle");
			return this;
		}

		ImmutableList<IWindow> cell = _stackedCells[cellIndex];
		if (cell.Count < 2)
		{
			Logger.Debug($"Cell {cellIndex} only holds one window, so there's nothing to cycle");
			return this;
		}

		int currentIndex = cell.IndexOf(window);
		int targetIndex = reverse ? (currentIndex - 1 + cell.Count) % cell.Count : (currentIndex + 1) % cell.Count;

		// The window the user wants to see goes on top, and the rest keep their relative order. Taking
		// the target out and putting it back on top also handles wrapping onto the last index, which
		// rotating the window into place would not.
		IWindow nextWindow = cell[targetIndex];
		ImmutableList<ImmutableList<IWindow>> cells = _stackedCells.SetItem(
			cellIndex,
			cell.RemoveAt(targetIndex).Add(nextWindow)
		);

		Logger.Debug($"Cycled cell {cellIndex} to {nextWindow}");

		// Focusing the window which is now on top brings the layout's selection and the OS focus
		// back into sync - without this, the layout would show a window which isn't focused.
		nextWindow.Focus();

		ImmutableList<(IWindow Window, int CellIndex)> origins = _minimizedCellOrigins;
		return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows, cells, origins);
	}

	/// <summary>
	/// Adds the window to the first empty cell, or pushes it onto the top of
	/// <see cref="SliceLayouts.HeapStackOverflowCell"/>'s stack when every cell is occupied.
	/// </summary>
	/// <param name="window"></param>
	private SliceLayoutEngine AddWindowToCell(IWindow window)
	{
		int cellIndex = FirstEmptyCellIndex() ?? SliceLayouts.HeapStackOverflowCell;

		ImmutableList<ImmutableList<IWindow>> cells = _stackedCells.SetItem(
			cellIndex,
			_stackedCells[cellIndex].Add(window)
		);

		Logger.Debug($"Adding {window} to cell {cellIndex}");

		return new SliceLayoutEngine(
			this,
			FlattenCells(cells),
			_minimizedWindows.Remove(window),
			cells,
			_minimizedCellOrigins.RemoveAll(o => o.Window == window)
		);
	}

	/// <summary>
	/// Removes the window from whichever cell holds it. The cell's space is given back to its
	/// siblings by <see cref="AreaHelpers.Prune"/>, so an emptied cell disappears from the layout.
	/// </summary>
	/// <param name="window"></param>
	private SliceLayoutEngine RemoveWindowFromCell(IWindow window)
	{
		int cellIndex = FindCellIndex(window);
		if (cellIndex < 0)
		{
			// Not in a cell - it may only be minimized, in which case just forget where it came from.
			if (!_minimizedWindows.Contains(window))
			{
				return this;
			}

			return new SliceLayoutEngine(
				this,
				_windows,
				_minimizedWindows.Remove(window),
				stackedCells: _stackedCells,
				minimizedCellOrigins: _minimizedCellOrigins.RemoveAll(o => o.Window == window)
			);
		}

		ImmutableList<ImmutableList<IWindow>> cells = _stackedCells.SetItem(
			cellIndex,
			_stackedCells[cellIndex].Remove(window)
		);

		Logger.Debug($"Removing {window} from cell {cellIndex}");

		return new SliceLayoutEngine(
			this,
			FlattenCells(cells),
			_minimizedWindows.Remove(window),
			cells,
			_minimizedCellOrigins.RemoveAll(o => o.Window == window)
		);
	}

	private IWindowState[] GetLazyWindowStates()
	{
		if (_cachedWindowStates is not null)
		{
			return _cachedWindowStates;
		}

		IWindowState[] cachedWindowStates = new IWindowState[_windows.Count + _minimizedWindows.Count];

		Rectangle<int> rectangle = new(0, 0, _cachedWindowStatesScale, _cachedWindowStatesScale);
		int idx = 0;
		IMonitor primaryMonitor = _context.Store.Pick(Pickers.PickPrimaryMonitor());
		foreach (IWindowState windowState in DoLayout(rectangle, primaryMonitor))
		{
			cachedWindowStates[idx] = windowState;
			idx++;
		}

		_cachedWindowStates = cachedWindowStates;
		return cachedWindowStates;
	}

	private IWindow? GetWindowInDirection(Direction direction, IWindow window)
	{
		int index = _windows.IndexOf(window);
		if (index == -1)
		{
			return null;
		}

		// Figure out the adjacent point of the window
		IWindowState[] windowStates = GetLazyWindowStates();
		IRectangle<int> rect = windowStates[index].Rectangle;
		int x = rect.X;
		int y = rect.Y;

		int delta = 1;
		if (direction.HasFlag(Direction.Left))
		{
			x -= delta;
		}
		else if (direction.HasFlag(Direction.Right))
		{
			x += rect.Width + delta;
		}

		if (direction.HasFlag(Direction.Up))
		{
			y -= delta;
		}
		else if (direction.HasFlag(Direction.Down))
		{
			y += rect.Height + delta;
		}

		// Get the window at that point
		Point<int> point = new(x, y);
		foreach (IWindowState windowState in windowStates)
		{
			if (windowState.Rectangle.ContainsPoint(point))
			{
				return windowState.Window;
			}
		}

		Logger.Debug($"No window found at {x}, {y}");
		return null;
	}

	private SliceLayoutEngine MoveWindowToIndex(int currentIndex, int targetIndex)
	{
		if (_plugin.WindowInsertionType == WindowInsertionType.Swap)
		{
			return SwapWindowIndices(currentIndex, targetIndex);
		}

		return RotateWindowIndices(currentIndex, targetIndex);
	}

	private SliceLayoutEngine SwapWindowIndices(int currentIndex, int targetIndex)
	{
		Logger.Debug($"Swapping {currentIndex} and {targetIndex}");

		if (currentIndex == targetIndex)
		{
			return this;
		}

		IWindow currentWindow = _windows[currentIndex];
		IWindow targetWindow = _windows[targetIndex];

		ImmutableList<IWindow> newWindows = _windows
			.SetItem(currentIndex, targetWindow)
			.SetItem(targetIndex, currentWindow);

		return new SliceLayoutEngine(this, newWindows, _minimizedWindows);
	}

	private SliceLayoutEngine RotateWindowIndices(int currentIndex, int targetIndex)
	{
		Logger.Debug($"Rotating {currentIndex} and {targetIndex}");

		if (currentIndex == targetIndex)
		{
			return this;
		}

		IWindow currentWindow = _windows[currentIndex];
		ImmutableList<IWindow> newWindows = _windows.RemoveAt(currentIndex).Insert(targetIndex, currentWindow);
		return new SliceLayoutEngine(this, newWindows, _minimizedWindows);
	}

	/// <summary>
	/// Does a linear search through the window states to find the window at the given point.
	/// If the point is not in any window, then <see langword="null"/> is returned.
	///
	/// We do a linear search here, because we need to get the window index, and the position inside
	/// the tree doesn't correspond to the window index.
	/// </summary>
	/// <param name="point"></param>
	/// <returns></returns>
	private (int Index, IWindow Window)? GetWindowAtPoint(IPoint<double> point)
	{
		Logger.Debug($"Getting window at {point}");

		Point<int> scaledPoint = new(
			(int)(point.X * _cachedWindowStatesScale),
			(int)(point.Y * _cachedWindowStatesScale)
		);
		IWindowState[] windowStates = GetLazyWindowStates();

		for (int idx = 0; idx < windowStates.Length; idx++)
		{
			if (windowStates[idx].Rectangle.ContainsPoint(scaledPoint))
			{
				return (idx, windowStates[idx].Window);
			}
		}

		return null;
	}

	private SliceLayoutEngine PromoteWindowInStack(IWindow window, bool promote)
	{
		Logger.Debug($"Promoting {window} in stack");
		if (GetPromoteTargetIndex(window, promote) is not (int windowIndex, int targetIndex))
		{
			return this;
		}

		return MoveWindowToIndex(windowIndex, targetIndex);
	}

	private SliceLayoutEngine PromoteFocusInStack(IWindow window, bool promote)
	{
		Logger.Debug($"Promoting focus in stack");
		if (GetPromoteTargetIndex(window, promote) is not (int, int targetIndex))
		{
			return this;
		}

		_windows[targetIndex].Focus();
		return this;
	}

	private (int WindowIndex, int TargetIndex)? GetPromoteTargetIndex(IWindow window, bool promote)
	{
		int windowIndex = _windows.IndexOf(window);
		if (windowIndex == -1)
		{
			Logger.Error($"Could not find {window} in stack");
			return null;
		}

		// Find the area which contains the window.
		int areaIndex = GetAreaStackForWindowIndex(windowIndex);

		if (promote)
		{
			if (areaIndex <= 0)
			{
				return (windowIndex, 0);
			}

			SliceArea targetArea = (SliceArea)_windowAreas[areaIndex - 1];
			return (windowIndex, targetArea.StartIndex + targetArea.MaxChildren - 1);
		}
		else
		{
			if (areaIndex >= _windowAreas.Length - 1)
			{
				return (windowIndex, _windows.Count - 1);
			}

			BaseSliceArea targetArea = _windowAreas[areaIndex + 1];
			return (windowIndex, targetArea.StartIndex);
		}
	}

	private int GetAreaStackForWindowIndex(int windowIndex)
	{
		for (int idx = 0; idx < _windowAreas.Length; idx++)
		{
			IArea area = _windowAreas[idx];
			if (area is SliceArea sliceArea)
			{
				int areaEndIndex = sliceArea.StartIndex + sliceArea.MaxChildren;
				if (windowIndex >= sliceArea.StartIndex && windowIndex < areaEndIndex)
				{
					return idx;
				}
			}

			if (area is OverflowArea)
			{
				return idx;
			}
		}

		return -1;
	}
}
