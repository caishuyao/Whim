using System.Collections.Immutable;
using Whim.SliceLayout;

namespace Whim.StackedLayout;

/// <summary>
/// A layout engine that arranges windows in a three-column layout (secondary/primary/overflow)
/// where each cell can hold multiple stacked windows, and columns can be resized by dragging.
/// </summary>
public partial record StackedLayoutEngine : ILayoutEngine
{
	private readonly IContext _context;
	private readonly IStackedLayoutPlugin _plugin;
	private readonly ImmutableList<IWindow> _windows;
	private readonly ImmutableList<IWindow> _minimizedWindows;
	private readonly Dictionary<int, double> _mutableWeights;
	private readonly BaseSliceArea[] _windowAreas;

	/// <inheritdoc />
	public string Name { get; init; }

	/// <inheritdoc />
	public LayoutEngineIdentity Identity { get; }

	/// <summary>
	/// The root area of the layout tree.
	/// </summary>
	public ParentArea RootArea { get; }

	/// <summary>
	/// The pruned root area, with empty areas removed.
	/// </summary>
	public ParentArea PrunedRootArea { get; }

	/// <inheritdoc />
	public int Count => _windows.Count;

	private StackedLayoutEngine(
		StackedLayoutEngine engine,
		ImmutableList<IWindow> windows,
		ImmutableList<IWindow> minimizedWindows
	)
	{
		_context = engine._context;
		_plugin = engine._plugin;
		Identity = engine.Identity;
		Name = engine.Name;
		_mutableWeights = engine._mutableWeights;
		_windows = windows;
		_minimizedWindows = minimizedWindows;

		RootArea = engine.RootArea;
		_windowAreas = SetStackedStartIndexes(RootArea);
		PrunedRootArea = PruneStackedAreas(RootArea, _windows.Count);
	}

	private StackedLayoutEngine(
		StackedLayoutEngine engine,
		ImmutableList<IWindow> windows,
		ImmutableList<IWindow> minimizedWindows,
		Dictionary<int, double> mutableWeights
	)
	{
		_context = engine._context;
		_plugin = engine._plugin;
		Identity = engine.Identity;
		Name = engine.Name;
		_mutableWeights = mutableWeights;
		_windows = windows;
		_minimizedWindows = minimizedWindows;

		RootArea = engine.RootArea;
		_windowAreas = SetStackedStartIndexes(RootArea);
		PrunedRootArea = PruneStackedAreas(RootArea, _windows.Count);
	}

	/// <summary>
	/// Create a new <see cref="StackedLayoutEngine"/>.
	/// </summary>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <param name="rootArea">
	/// The structure of the tree of areas. This must be a <see cref="ParentArea"/>.
	/// </param>
	public StackedLayoutEngine(
		IContext context,
		IStackedLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		ParentArea rootArea
	)
	{
		_context = context;
		_plugin = plugin;
		Identity = identity;
		Name = "Stacked";
		_windows = [];
		_minimizedWindows = [];
		_mutableWeights = [];

		RootArea = rootArea;
		_windowAreas = SetStackedStartIndexes(RootArea);
		PrunedRootArea = PruneStackedAreas(RootArea, _windows.Count);
	}

	/// <inheritdoc />
	public ILayoutEngine AddWindow(IWindow window)
	{
		if (_windows.Contains(window))
		{
			return this;
		}

		return new StackedLayoutEngine(this, _windows.Add(window), _minimizedWindows.Remove(window));
	}

	/// <inheritdoc />
	public ILayoutEngine RemoveWindow(IWindow window)
	{
		ImmutableList<IWindow> windows = _windows.Remove(window);
		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Remove(window);
		if (windows == _windows && minimizedWindows == _minimizedWindows)
		{
			return this;
		}

		return new StackedLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public bool ContainsWindow(IWindow window)
	{
		return _windows.Contains(window) || _minimizedWindows.Contains(window);
	}

	/// <inheritdoc />
	public IEnumerable<IWindowState> DoLayout(IRectangle<int> rectangle, IMonitor monitor)
	{
		if (_windows.Count == 0)
		{
			return [];
		}

		List<IWindowState> windowStates = new();

		// Collect visible windows from stacked areas
		DoStackedLayoutRecursive(PrunedRootArea, rectangle, windowStates);

		// Add minimized windows
		Rectangle<int> minimizedRectangle = new();
		foreach (IWindow window in _minimizedWindows)
		{
			windowStates.Add(
				new WindowState()
				{
					Rectangle = minimizedRectangle,
					Window = window,
					WindowSize = WindowSize.Minimized,
				}
			);
		}

		return windowStates;
	}

	/// <inheritdoc />
	public IWindow? GetFirstWindow()
	{
		return _windows.Count > 0 ? _windows[0] : null;
	}

	/// <inheritdoc />
	public ILayoutEngine FocusWindowInDirection(Direction direction, IWindow window)
	{
		GetWindowInDirection(direction, window)?.Focus();
		return this;
	}

	/// <inheritdoc />
	public ILayoutEngine MoveWindowEdgesInDirection(Direction edges, IPoint<double> deltas, IWindow window)
	{
		int windowIdx = _windows.IndexOf(window);
		if (windowIdx == -1)
		{
			return this;
		}

		// Find which area contains this window
		int areaIdx = GetAreaForWindowIndex(windowIdx);
		if (areaIdx == -1)
		{
			return this;
		}

		// Find the sibling area to adjust
		int siblingIdx = GetSiblingAreaIndex(areaIdx, edges);
		if (siblingIdx == -1)
		{
			return this;
		}

		return AdjustWeights(areaIdx, siblingIdx, deltas);
	}

	/// <inheritdoc />
	public ILayoutEngine MoveWindowToPoint(IWindow window, IPoint<double> point)
	{
		int windowIdx = _windows.IndexOf(window);
		StackedLayoutEngine engine = this;

		// If the window is not in the tree, add it.
		if (windowIdx == -1)
		{
			engine = (StackedLayoutEngine)engine.AddWindow(window);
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
		int windowIdx = _windows.IndexOf(window);
		if (windowIdx == -1)
		{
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
		if (_minimizedWindows.Contains(window))
		{
			return this;
		}

		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Add(window);
		ImmutableList<IWindow> windows = _windows.Remove(window);

		return new StackedLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public ILayoutEngine MinimizeWindowEnd(IWindow window)
	{
		if (_windows.Contains(window))
		{
			return this;
		}

		ImmutableList<IWindow> windows = _windows.Add(window);
		ImmutableList<IWindow> minimizedWindows = _minimizedWindows.Remove(window);

		return new StackedLayoutEngine(this, windows, minimizedWindows);
	}

	/// <inheritdoc />
	public ILayoutEngine PerformCustomAction<T>(LayoutEngineCustomAction<T> action) =>
		action switch
		{
			LayoutEngineCustomAction<IWindow> stackAction when stackAction.Name == _plugin.StackWindowActionName =>
				StackWindow(stackAction.Payload),
			LayoutEngineCustomAction<IWindow> unstackAction when unstackAction.Name == _plugin.UnstackWindowActionName =>
				UnstackWindow(unstackAction.Payload),
			_ => this,
		};
}
