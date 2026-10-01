using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Whim.SliceLayout;

/// <summary>
/// A rectangle, and the index of the windows to use.
/// </summary>
/// <param name="Index"></param>
/// <param name="Rectangle"></param>
internal record SliceRectangleItem(int Index, Rectangle<int> Rectangle);

/// <summary>
/// A layout engine that divides the screen into "areas", which correspond to "slices" of a list
/// of windows. This can be used to accomplish a variety of layouts, including master-stack layouts.
/// </summary>
/// <remarks>
/// The layout engine is a tree of <see cref="IArea"/>s. Each <see cref="IArea"/> is either a
/// <see cref="ParentArea"/>, <see cref="SliceArea"/>, or <see cref="OverflowArea"/>.
///
/// Windows are assigned to <see cref="SliceArea"/>s according to the <see cref="SliceArea.Order"/>.
/// </remarks>
public partial record SliceLayoutEngine : ILayoutEngine
{
	private readonly IContext _context;
	private readonly ImmutableList<IWindow> _windows;
	private readonly ImmutableList<IWindow> _minimizedWindows;
	private readonly ISliceLayoutPlugin _plugin;

	/// <summary>
	/// The windows in each explicitly managed cell, in <see cref="SliceArea.Order"/> sequence. This is
	/// the source of truth for layouts which manage their cells themselves, such as the heap stack
	/// layout - <see cref="_windows"/> is the flattened view of these cells.
	/// </summary>
	private readonly ImmutableList<ImmutableList<IWindow>> _stackedCells;

	/// <summary>
	/// Which cell each minimized window came from, so that <see cref="MinimizeWindowEnd"/> can put it
	/// back into the same cell. Empty for layouts which don't manage cells explicitly.
	/// </summary>
	private readonly ImmutableList<(IWindow Window, int CellIndex)> _minimizedCellOrigins;

	/// <inheritdoc />
	public string Name { get; init; } = "Slice";

	/// <inheritdoc />
	public int Count => _windows.Count + _minimizedWindows.Count;

	/// <inheritdoc />
	public LayoutEngineIdentity Identity { get; }

	private const int _cachedWindowStatesScale = 10000;

	/// <summary>
	/// The areas in the tree which contain windows, in order of the <see cref="SliceArea.Order"/>.
	/// The last area is an <see cref="OverflowArea"/>.
	/// </summary>
	private readonly BaseSliceArea[] _windowAreas;

	/// <summary>
	/// Cheekily cache the window states with fake coordinates, to facilitate linear searching.
	///
	/// NOTE: Do not access this directly - instead use <see cref="GetLazyWindowStates"/>
	/// </summary>
	private IWindowState[]? _cachedWindowStates;

	// The following two parent areas are important for equality comparisons. The record will automatically use
	// these in its auto-generated equality method.

	/// <summary>
	/// The raw root area, with no pruning - see <see cref="PrunedRootArea"/>.
	/// </summary>
	public ParentArea RootArea { get; }

	/// <summary>
	/// The root area, with any empty areas pruned.
	/// </summary>
	public ParentArea PrunedRootArea { get; }

	private SliceLayoutEngine(
		SliceLayoutEngine engine,
		ImmutableList<IWindow> windows,
		ImmutableList<IWindow> minimizedWindows,
		ImmutableList<ImmutableList<IWindow>>? stackedCells = null,
		ImmutableList<(IWindow Window, int CellIndex)>? minimizedCellOrigins = null,
		ParentArea? rootArea = null
	)
	{
		_context = engine._context;
		_plugin = engine._plugin;
		Identity = engine.Identity;
		Name = engine.Name;

		_windows = windows;
		_minimizedWindows = minimizedWindows;
		_stackedCells = stackedCells ?? engine._stackedCells;
		_minimizedCellOrigins = minimizedCellOrigins ?? engine._minimizedCellOrigins;

		// Splitting a cell changes the shape of the tree, so a split passes the new tree in. Every
		// other change reuses the tree it already has.
		(RootArea, _windowAreas) = (rootArea ?? engine.RootArea).SetStartIndexes(GetStackedCellSizes());
		PrunedRootArea = RootArea.Prune(_windows.Count);
	}

	/// <summary>
	/// Create a new <see cref="SliceLayoutEngine"/>.
	/// </summary>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <param name="rootArea">
	/// The structure of the tree of areas. This must be a <see cref="ParentArea"/>, and should
	/// contain at least one <see cref="SliceArea"/>.
	/// </param>
	/// <param name="stackedCellCount">
	/// When greater than 0, the layout manages <paramref name="stackedCellCount"/> cells explicitly, and
	/// the tree's leaves are <see cref="StackedArea"/>s rather than an <see cref="OverflowArea"/>.
	/// </param>
	public SliceLayoutEngine(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		ParentArea rootArea,
		int stackedCellCount = 0
	)
	{
		_context = context;
		_plugin = plugin;
		Identity = identity;
		_windows = [];
		_minimizedWindows = [];
		_stackedCells =
			stackedCellCount > 0 ? [.. Enumerable.Repeat(ImmutableList<IWindow>.Empty, stackedCellCount)] : [];
		_minimizedCellOrigins = [];

		(RootArea, _windowAreas) = rootArea.SetStartIndexes(GetStackedCellSizes());
		PrunedRootArea = RootArea.Prune(_windows.Count);
	}

	/// <summary>
	/// The number of windows in each explicitly managed cell, or <see langword="null"/> when the layout
	/// doesn't manage its cells explicitly.
	/// </summary>
	/// <returns></returns>
	private ImmutableList<int>? GetStackedCellSizes() =>
		_stackedCells.Count == 0 ? null : [.. _stackedCells.Select(cell => cell.Count)];

	/// <summary>
	/// <see langword="true"/> when the layout manages its cells explicitly, which is how the heap stack
	/// layout works. The other slice layouts keep a single window list and are handled by index.
	/// </summary>
	private bool HasExplicitCells => _stackedCells.Count > 0;

	/// <summary>
	/// The flattened view of <see cref="_stackedCells"/>, in cell order.
	/// </summary>
	private static ImmutableList<IWindow> FlattenCells(ImmutableList<ImmutableList<IWindow>> cells) =>
		[.. cells.SelectMany(cell => cell)];

	/// <inheritdoc />
	public ILayoutEngine AddWindow(IWindow window)
	{
		Logger.Debug($"Adding {window}");

		if (_windows.Contains(window))
		{
			return this;
		}

		if (HasExplicitCells)
		{
			return AddWindowToCell(window);
		}

		return new SliceLayoutEngine(this, _windows.Add(window), _minimizedWindows.Remove(window));
	}

	/// <inheritdoc />
	public ILayoutEngine RemoveWindow(IWindow window)
	{
		Logger.Debug($"Removing {window}");

		if (HasExplicitCells)
		{
			return RemoveWindowFromCell(window);
		}

		ImmutableList<IWindow> windows = _windows.Remove(window);
		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Remove(window);
		if (windows == _windows && minimizedWindows == _minimizedWindows)
		{
			return this;
		}

		return new SliceLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public bool ContainsWindow(IWindow window)
	{
		Logger.Debug($"Checking if {window} is contained");
		return _windows.Contains(window) || _minimizedWindows.Contains(window);
	}

	/// <inheritdoc />
	public IEnumerable<IWindowState> DoLayout(IRectangle<int> rectangle, IMonitor monitor)
	{
		Logger.Debug(
			$"Doing layout on {rectangle} on {monitor}, with {_windows.Count} windows and {_minimizedWindows.Count} minimized windows"
		);

		IWindowState[] windowStates = DoNormalLayout(rectangle);
		IWindowState[] minimizedWindowStates = DoMinimizedLayout();

		return windowStates.Concat(minimizedWindowStates);
	}

	private IWindowState[] DoNormalLayout(IRectangle<int> rectangle)
	{
		if (_windows.Count == 0)
		{
			return [];
		}

		// Get the rectangles for each window.
		SliceRectangleItem[] items = new SliceRectangleItem[_windows.Count];
		PrunedRootArea.DoParentLayout(rectangle, items);

		// Layouts which manage their cells explicitly (e.g. the heap stack layout) need no special
		// case here: DoSliceLayout gives every window in a cell the cell's full rectangle, so the
		// windows of a cell cover one another. They are covered, not minimized away - Windows keeps
		// them open and decides which one is on top by z-order, which follows focus.
		IWindowState[] states = new IWindowState[_windows.Count];
		for (int idx = 0; idx < items.Length; idx++)
		{
			states[idx] = new WindowState()
			{
				Rectangle = items[idx].Rectangle,
				Window = _windows[items[idx].Index],
				WindowSize = WindowSize.Normal,
			};
		}

		return states;
	}

	private IWindowState[] DoMinimizedLayout()
	{
		if (_minimizedWindows.Count == 0)
		{
			return [];
		}

		IWindowState[] minimizedWindowStates = new IWindowState[_minimizedWindows.Count];
		Rectangle<int> minimizedRectangle = new();
		for (int idx = 0; idx < minimizedWindowStates.Length; idx++)
		{
			minimizedWindowStates[idx] = new WindowState()
			{
				Rectangle = minimizedRectangle,
				Window = _minimizedWindows[idx],
				WindowSize = WindowSize.Minimized,
			};
		}

		return minimizedWindowStates;
	}

	/// <inheritdoc />
	public ILayoutEngine FocusWindowInDirection(Direction direction, IWindow window)
	{
		Logger.Debug($"Focusing window in direction {direction} from {window}");
		GetWindowInDirection(direction, window)?.Focus();
		return this;
	}

	/// <inheritdoc />
	public IWindow? GetFirstWindow()
	{
		Logger.Debug($"Getting first window");
		return _windows.Count > 0 ? _windows[0] : null;
	}

	/// <inheritdoc />
	public ILayoutEngine MoveWindowEdgesInDirection(Direction edges, IPoint<double> deltas, IWindow window)
	{
		// See #738
		return this;
	}

	/// <inheritdoc />
	public ILayoutEngine MoveWindowToPoint(IWindow window, IPoint<double> point)
	{
		Logger.Debug($"Moving {window} to {point}");

		// A layout which manages its cells has its own drag semantics, rather than moving the window
		// a number of places along the window list.
		if (HasExplicitCells)
		{
			return DragWindowToPoint(window, point);
		}

		int windowIdx = _windows.IndexOf(window);
		SliceLayoutEngine engine = this;

		// If the window is not in the tree, add it.
		if (windowIdx == -1)
		{
			engine = (SliceLayoutEngine)engine.AddWindow(window);
			windowIdx = engine._windows.IndexOf(window);
		}

		if (engine.GetWindowAtPoint(point) is not (int, IWindow) windowAtPoint)
		{
			return this;
		}

		return engine.MoveWindowToIndex(windowIdx, windowAtPoint.Index);
	}

	/// <inheritdoc />
	public ILayoutEngine SwapWindowInDirection(Direction direction, IWindow window)
	{
		Logger.Debug($"Swapping {window} in direction {direction}");

		int windowIdx = _windows.IndexOf(window);
		if (windowIdx == -1)
		{
			Logger.Error($"Window not found");
			return this;
		}

		IWindow? windowInDirection = GetWindowInDirection(direction, window);
		if (windowInDirection == null)
		{
			return this;
		}

		return MoveWindowToIndex(windowIdx, _windows.IndexOf(windowInDirection));
	}

	/// <inheritdoc />
	public ILayoutEngine MinimizeWindowStart(IWindow window)
	{
		Logger.Debug($"Minimizing {window}");

		if (_minimizedWindows.Contains(window))
		{
			return this;
		}

		if (HasExplicitCells)
		{
			// Remember which cell the window came out of, so MinimizeWindowEnd can put it back.
			int cellIndex = FindCellIndex(window);
			if (cellIndex < 0)
			{
				Logger.Debug($"Minimized {window} isn't in a cell; it will return to the first one");
				cellIndex = 0;
			}

			ImmutableList<ImmutableList<IWindow>> cells = _stackedCells.SetItem(
				cellIndex,
				_stackedCells[cellIndex].Remove(window)
			);
			ImmutableList<(IWindow Window, int CellIndex)> origins = _minimizedCellOrigins.Add((window, cellIndex));

			return new SliceLayoutEngine(this, FlattenCells(cells), _minimizedWindows.Add(window), cells, origins);
		}

		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Add(window);
		ImmutableList<IWindow> windows = _windows.Remove(window);

		return new SliceLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public ILayoutEngine MinimizeWindowEnd(IWindow window)
	{
		Logger.Debug($"Minimizing {window}");

		if (_windows.Contains(window))
		{
			return this;
		}

		if (HasExplicitCells)
		{
			int originIdx = _minimizedCellOrigins.FindIndex(o => o.Window == window);
			if (originIdx < 0)
			{
				// We never recorded where this window came from; send it back to the first empty cell.
				ImmutableList<ImmutableList<IWindow>> cells = _stackedCells;
				int target = FirstEmptyCellIndex() ?? SliceLayouts.HeapStackOverflowCell;
				cells = cells.SetItem(target, cells[target].Add(window));

				return new SliceLayoutEngine(
					this,
					FlattenCells(cells),
					_minimizedWindows.Remove(window),
					cells,
					_minimizedCellOrigins
				);
			}

			(IWindow _, int cellIndex) = _minimizedCellOrigins[originIdx];
			ImmutableList<IWindow> cell = _stackedCells[cellIndex];

			// Restore onto the top of the cell rather than the depth it was minimized from. The user
			// asked for this window back, and anything above its old depth would cover it again.
			ImmutableList<ImmutableList<IWindow>> restoredCells = _stackedCells.SetItem(cellIndex, cell.Add(window));

			return new SliceLayoutEngine(
				this,
				FlattenCells(restoredCells),
				_minimizedWindows.Remove(window),
				restoredCells,
				_minimizedCellOrigins.RemoveAt(originIdx)
			);
		}

		ImmutableList<IWindow> windows = _windows.Add(window);
		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Remove(window);

		return new SliceLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public ILayoutEngine PerformCustomAction<T>(LayoutEngineCustomAction<T> action) =>
		action switch
		{
			// In a layout which manages its cells explicitly, promoting a window means bringing the
			// next one in the same cell to the front - the old index based behaviour would jump
			// across cells.
			LayoutEngineCustomAction<IWindow> promoteAction
				when promoteAction.Name == _plugin.PromoteWindowActionName && HasExplicitCells => CycleWindowInStack(
				promoteAction.Payload,
				reverse: false
			),
			LayoutEngineCustomAction<IWindow> promoteAction
				when promoteAction.Name == _plugin.PromoteWindowActionName => PromoteWindowInStack(
				promoteAction.Payload,
				promote: true
			),
			LayoutEngineCustomAction<IWindow> demoteAction
				when demoteAction.Name == _plugin.DemoteWindowActionName && HasExplicitCells => CycleWindowInStack(
				demoteAction.Payload,
				reverse: true
			),
			LayoutEngineCustomAction<IWindow> demoteAction when demoteAction.Name == _plugin.DemoteWindowActionName =>
				PromoteWindowInStack(demoteAction.Payload, promote: false),
			LayoutEngineCustomAction<IWindow> promoteFocusAction
				when promoteFocusAction.Name == _plugin.PromoteFocusActionName => PromoteFocusInStack(
				promoteFocusAction.Payload,
				promote: true
			),
			LayoutEngineCustomAction<IWindow> demoteFocusAction
				when demoteFocusAction.Name == _plugin.DemoteFocusActionName => PromoteFocusInStack(
				demoteFocusAction.Payload,
				promote: false
			),
			LayoutEngineCustomAction<IWindow> cycleAction when cycleAction.Name == _plugin.CycleWindowActionName =>
				CycleWindowInStack(cycleAction.Payload, reverse: false),
			LayoutEngineCustomAction<IWindow> cycleReverseAction
				when cycleReverseAction.Name == _plugin.CycleWindowReverseActionName => CycleWindowInStack(
				cycleReverseAction.Payload,
				reverse: true
			),
			LayoutEngineCustomAction<int> moveToCellAction
				when moveToCellAction.Name == _plugin.MoveWindowToCellActionName
					&& moveToCellAction.Window is not null => MoveWindowToCell(
				moveToCellAction.Window,
				moveToCellAction.Payload
			),
			LayoutEngineCustomAction<int> swapWithCellAction
				when swapWithCellAction.Name == _plugin.SwapWindowWithCellActionName
					&& swapWithCellAction.Window is not null => SwapWindowWithCell(
				swapWithCellAction.Window,
				swapWithCellAction.Payload
			),
			_ => this,
		};
}
