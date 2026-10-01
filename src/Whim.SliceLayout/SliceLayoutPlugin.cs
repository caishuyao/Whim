using System;
using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Whim.SliceLayout;

/// <inheritdoc />
/// <summary>
/// Create a new <see cref="SliceLayoutPlugin"/>.
/// </summary>
/// <param name="context"></param>
public class SliceLayoutPlugin(IContext context) : ISliceLayoutPlugin, IDisposable
{
	private readonly IContext _context = context;

	/// <summary>
	/// The poll behind the FancyZones-style zones.
	/// <br />
	/// Created in <see cref="PreInitialize"/> rather than in the field, because
	/// <c>DispatcherQueue.GetForCurrentThread</c> only works on Whim's UI thread and constructing
	/// a plugin off that thread is legitimate - the tests do it.
	/// </summary>
	private DispatcherQueueTimer? _shiftTimer;

	/// <summary>
	/// The border drawn over the cell a split would create, and - when the user asks for it - the
	/// outlines of the cells themselves. Created lazily, because building a window is expensive and
	/// most sessions never hold Shift while dragging.
	/// </summary>
	private SliceLayoutSplitPreviewWindow? _splitPreviewWindow;

	/// <summary>
	/// Whether the cells are outlined outside of a drag. Off by default: the outlines are a
	/// deliberate choice, not something every session wants on screen.
	/// </summary>
	private bool _showCellOutlines;

	private bool _isDragging;

	/// <summary>
	/// Whether Shift is currently held down. Whim's low level keyboard hook only reports presses,
	/// never releases, and it isn't reachable from a plugin - so the zones are driven by polling
	/// <see cref="INativeManager.IsKeyDown"/> instead. One GetKeyState every 50ms is nothing; the
	/// hook would be the right answer but it needs core changes.
	/// </summary>
	private bool _zonesVisible;

	private bool _disposedValue;

	/// <summary>
	/// <c>whim.slice_layout</c>
	/// </summary>
	public string Name => "whim.slice_layout";

	/// <inheritdoc />
	public string PromoteWindowActionName => $"{Name}.window.promote";

	/// <inheritdoc />
	public string DemoteWindowActionName => $"{Name}.window.demote";

	/// <inheritdoc />
	public string PromoteFocusActionName => $"{Name}.focus.promote";

	/// <inheritdoc />
	public string DemoteFocusActionName => $"{Name}.focus.demote";

	/// <inheritdoc />
	public string CycleWindowActionName => $"{Name}.window.cycle";

	/// <inheritdoc />
	public string CycleWindowReverseActionName => $"{Name}.window.cycle.reverse";

	/// <inheritdoc />
	public string MoveWindowToCellActionName => $"{Name}.window.move_to_cell";

	/// <inheritdoc />
	public string SwapWindowWithCellActionName => $"{Name}.window.swap_with_cell";

	/// <inheritdoc />
	public string ToggleCellOutlinesActionName => $"{Name}.window.toggle_cell_outlines";

	/// <inheritdoc />
	public int HeapStackCellCount { get; set; } =
		SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth);

	/// <inheritdoc />
	public IPluginCommands PluginCommands => new SliceLayoutCommands(this);

	/// <inheritdoc />
	public WindowInsertionType WindowInsertionType { get; set; }

	/// <inheritdoc />
	public void PreInitialize()
	{
		// Whim manages every window it can see, and the overlay is a window: without this it would
		// be tiled into the layout like any other, which both moves it out from under the cells it
		// is drawing and puts a phantom window in the user's cell stack.
		_context.FilterManager.AddTitleMatchFilter(SliceLayoutSplitPreviewWindow.WindowTitle);

		_context.Store.WindowEvents.WindowMoved += WindowEvents_WindowMoved;
		_context.Store.WindowEvents.WindowMoveEnded += WindowEvents_WindowMoveEnded;
		_context.Store.WindowEvents.WindowFocused += WindowEvents_WindowFocused;
		_context.Store.WorkspaceEvents.WorkspaceLayoutCompleted += WorkspaceEvents_WorkspaceLayoutCompleted;
		// There is no dispatcher queue off Whim's UI thread, and a plugin can legitimately be
		// constructed there - the tests do. Even where there is one, CreateTimer is a WinRT call
		// which can fail on a thread that isn't set up for it. Neither is worth taking the plugin
		// down over: without the poll only the zones are missing, while the drag preview and the
		// persistent outlines both work without a timer.
		try
		{
			DispatcherQueue? queue = DispatcherQueue.GetForCurrentThread();
			if (queue is null)
			{
				Logger.Debug("No dispatcher queue, so holding Shift will not bring up the cells");
				return;
			}

			// 50ms: long enough that the overlay appears promptly, short enough that holding
			// Shift for a second doesn't feel laggy, and cheap enough to run all session - it is
			// one GetKeyState.
			_shiftTimer = queue.CreateTimer();
			_shiftTimer.Interval = TimeSpan.FromMilliseconds(50);
			_shiftTimer.IsRepeating = true;
			_shiftTimer.Tick += ShiftTimer_Tick;
			_shiftTimer.Start();
		}
		catch (Exception e)
		{
			_shiftTimer = null;
			Logger.Debug($"Could not start the Shift poll: {e.Message}");
		}
	}

	/// <inheritdoc />
	public bool ShowCellOutlines
	{
		get => _showCellOutlines;
		set
		{
			if (_showCellOutlines == value)
			{
				return;
			}

			_showCellOutlines = value;
			Logger.Information($"Cell outlines are now {(value ? "on" : "off")}");

			if (value)
			{
				RefreshCellOutlines();
			}
			else
			{
				_splitPreviewWindow?.Hide();
			}
		}
	}

	/// <inheritdoc />
	public void PostInitialize() { }

	/// <inheritdoc />
	public void LoadState(JsonElement state) { }

	/// <inheritdoc />
	public JsonElement? SaveState() => null;

	/// <inheritdoc />
	public void PromoteWindowInStack(IWindow? window = null) => ChangeWindowRank(window, promote: true);

	/// <inheritdoc />
	public void DemoteWindowInStack(IWindow? window = null) => ChangeWindowRank(window, promote: false);

	private void ChangeWindowRank(IWindow? window, bool promote)
	{
		if (GetWindowWithRankDelta(window, promote) is not (IWindow definedWindow, IWorkspace workspace))
		{
			return;
		}

		LayoutEngineCustomAction action = new()
		{
			Name = promote ? PromoteWindowActionName : DemoteWindowActionName,
			Window = definedWindow,
		};
		_context.Store.Dispatch(new LayoutEngineCustomActionTransform(workspace.Id, action));
	}

	private (IWindow, IWorkspace)? GetWindowWithRankDelta(IWindow? window, bool promote)
	{
		if (window is null && !_context.Store.Pick(Pickers.PickLastFocusedWindow()).TryGet(out window))
		{
			Logger.Debug("No window to change rank for");
			return null;
		}

		Result<IWorkspace> workspaceResult = _context.Store.Pick(Pickers.PickWorkspaceByWindow(window.Handle));
		if (!workspaceResult.TryGet(out IWorkspace? workspace))
		{
			Logger.Debug($"Window {window} is not in a workspace");
			return null;
		}

		return (window, workspace);
	}

	/// <inheritdoc />
	public void PromoteFocusInStack(IWindow? window = null) => FocusWindowRank(window, promote: true);

	/// <inheritdoc />
	public void DemoteFocusInStack(IWindow? window = null) => FocusWindowRank(window, promote: false);

	private void FocusWindowRank(IWindow? window, bool promote)
	{
		if (GetWindowWithRankDelta(window, promote) is not (IWindow definedWindow, IWorkspace workspace))
		{
			return;
		}

		LayoutEngineCustomAction action = new()
		{
			Name = promote ? PromoteFocusActionName : DemoteFocusActionName,
			Window = definedWindow,
		};
		_context.Store.Dispatch(new LayoutEngineCustomActionTransform(workspace.Id, action));
	}

	/// <inheritdoc />
	public void CycleWindowInStack(IWindow? window = null) => CycleInStack(window, reverse: false);

	/// <inheritdoc />
	public void CycleFocusInStackReverse(IWindow? window = null) => CycleInStack(window, reverse: true);

	/// <summary>
	/// Cycles the focused window within its own cell. This is how the user reaches the windows which
	/// a stacked cell is hiding - the layout engine has no way of knowing that the user focused one of
	/// them by some other means, such as alt-tab.
	/// </summary>
	/// <param name="window"></param>
	/// <param name="reverse"></param>
	private void CycleInStack(IWindow? window, bool reverse)
	{
		if (GetWindowWithRankDelta(window, promote: true) is not (IWindow definedWindow, IWorkspace workspace))
		{
			return;
		}

		LayoutEngineCustomAction action = new()
		{
			Name = reverse ? CycleWindowReverseActionName : CycleWindowActionName,
			Window = definedWindow,
		};
		_context.Store.Dispatch(new LayoutEngineCustomActionTransform(workspace.Id, action));
	}

	/// <inheritdoc />
	public void MoveWindowToCell(int cellIndex, IWindow? window = null)
	{
		DispatchCellAction(MoveWindowToCellActionName, cellIndex, window);
	}

	/// <inheritdoc />
	public void SwapWindowWithCell(int cellIndex, IWindow? window = null)
	{
		DispatchCellAction(SwapWindowWithCellActionName, cellIndex, window);
	}

	/// <summary>
	/// Dispatches a cell action, using the cell's index as the payload so the layout engine knows
	/// which cell to act on.
	/// </summary>
	/// <param name="actionName"></param>
	/// <param name="cellIndex"></param>
	/// <param name="window"></param>
	private void DispatchCellAction(string actionName, int cellIndex, IWindow? window)
	{
		if (GetWindowWithRankDelta(window, promote: true) is not (IWindow definedWindow, IWorkspace workspace))
		{
			return;
		}

		LayoutEngineCustomAction<int> action = new()
		{
			Name = actionName,
			Window = definedWindow,
			Payload = cellIndex,
		};
		_context.Store.Dispatch(new LayoutEngineCustomActionTransform(workspace.Id, action));
	}

	/// <summary>
	/// The workspace's heap stack engine, looking through any proxy engines wrapping it.
	/// <br />
	/// The floating and gaps plugins both wrap the workspace's engine in a
	/// <see cref="BaseProxyLayoutEngine"/>, so the active engine is almost never the
	/// <see cref="SliceLayoutEngine"/> itself. <see cref="BaseProxyLayoutEngine.GetLayoutEngine{T}"/>
	/// is the supported way through the chain - casting the active engine directly fails whenever
	/// either plugin is loaded, which is to say always.
	/// </summary>
	/// <param name="workspace"></param>
	private static SliceLayoutEngine? GetSliceLayoutEngine(IWorkspace workspace) =>
		workspace.GetActiveLayoutEngine().GetLayoutEngine<SliceLayoutEngine>();

	/// <summary>
	/// Draws a border around the cell a split would create, while the user drags with Shift held.
	/// </summary>
	/// <param name="sender"></param>
	/// <param name="e"></param>
	private void WindowEvents_WindowMoved(object? sender, WindowMovedEventArgs e)
	{
		// Only a Shift drag can split, so the overlay never appears otherwise. Resizing isn't a drag,
		// and without a cursor position there's nothing to drop on.
		if (
			!_context.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_SHIFT)
			|| e.MovedEdges is not null
			|| e.CursorDraggedPoint is not IPoint<int> cursorDraggedPoint
		)
		{
			_isDragging = false;
			RestoreCellOutlines();
			return;
		}

		if (
			!_context.Store.Pick(Pickers.PickMonitorAtPoint(cursorDraggedPoint)).TryGet(out IMonitor monitor)
			|| !_context.Store.Pick(Pickers.PickWorkspaceByMonitor(monitor.Handle)).TryGet(out IWorkspace workspace)
			|| GetSliceLayoutEngine(workspace) is not SliceLayoutEngine layoutEngine
		)
		{
			_isDragging = false;
			RestoreCellOutlines();
			return;
		}

		IPoint<double> normalizedPoint = monitor.WorkingArea.NormalizeAbsolutePoint(cursorDraggedPoint);
		IRectangle<int>? splitRectangle = layoutEngine.GetSplitPreviewRectangle(
			e.Window,
			normalizedPoint,
			monitor.WorkingArea,
			monitor
		);

		// The cells are outlined whether or not the drop would split anything: the user needs to see
		// which cell they are over either way, and which of them is the one that splits.
		ImmutableList<IRectangle<int>> cellOutlines = layoutEngine.GetCellOutlines(monitor.WorkingArea, monitor);

		if (splitRectangle is null && cellOutlines.Count == 0)
		{
			_isDragging = false;
			RestoreCellOutlines();
			return;
		}

		// The drag owns the overlay while it lasts, so the persistent outlines don't fight it for
		// the window.
		_isDragging = true;
		_splitPreviewWindow ??= new(_context);
		_splitPreviewWindow.Update(cellOutlines, splitRectangle, e.Window, monitor);
	}

	private void WindowEvents_WindowMoveEnded(object? sender, WindowEventArgs e)
	{
		_isDragging = false;
		RestoreCellOutlines();
	}

	private void WindowEvents_WindowFocused(object? sender, WindowFocusedEventArgs e)
	{
		// Focusing a window doesn't move any border, but it does move which cell is emphasised, and
		// a drag which ends by focusing would otherwise leave the overlay hidden.
		if (!_isDragging)
		{
			RestoreCellOutlines();
		}
	}

	private void WorkspaceEvents_WorkspaceLayoutCompleted(object? sender, WorkspaceLayoutCompletedEventArgs e)
	{
		if (_isDragging)
		{
			return;
		}

		// A new layout can add, remove or resize cells, so both looks have to be redrawn.
		if (_zonesVisible)
		{
			ShowZones();
		}
		else
		{
			RefreshCellOutlines();
		}
	}

	/// <summary>
	/// Puts the overlay back into whatever state it should be in, which is one of three: nothing,
	/// the persistent cell outlines, or the FancyZones-style blocks Shift brings up.
	/// </summary>
	private void RestoreCellOutlines()
	{
		// A Shift drag owns the overlay while it lasts - it has the split preview in it, which the
		// zones would otherwise paint over.
		if (_isDragging)
		{
			return;
		}

		if (_zonesVisible)
		{
			ShowZones();
			return;
		}

		if (_showCellOutlines)
		{
			RefreshCellOutlines();
			return;
		}

		_splitPreviewWindow?.Hide();
	}

	/// <summary>
	/// Polls for Shift, and shows or hides the zones when it changes state.
	/// </summary>
	private void ShiftTimer_Tick(DispatcherQueueTimer sender, object args)
	{
		bool shiftDown = _context.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_SHIFT);

		// Only react to the edges. Re-reading the layout on every tick would repaint the overlay 20
		// times a second for as long as the key is held.
		if (shiftDown == _zonesVisible)
		{
			return;
		}

		_zonesVisible = shiftDown;
		Logger.Debug(shiftDown ? "Shift is down, showing the cells" : "Shift is up, hiding the cells");
		RestoreCellOutlines();
	}

	/// <summary>
	/// Fills every cell with a labelled block, in the style of PowerToys FancyZones.
	/// </summary>
	private void ShowZones()
	{
		if (
			// PickActiveWorkspace yields the workspace itself, while PickMonitorByWorkspace yields a
			// Result, so the two can't be chained in one condition.
			_context.Store.Pick(Pickers.PickActiveWorkspace())
				is not IWorkspace workspace
			|| !_context.Store.Pick(Pickers.PickMonitorByWorkspace(workspace.Id)).TryGet(out IMonitor monitor)
			|| GetSliceLayoutEngine(workspace) is not SliceLayoutEngine layoutEngine
		)
		{
			return;
		}

		ImmutableList<IRectangle<int>> cells = layoutEngine.GetCellOutlines(monitor.WorkingArea, monitor);

		int firstCellIndex = layoutEngine.FirstOccupiedCellIndex();
		if (cells.Count == 0 || firstCellIndex < 0)
		{
			_splitPreviewWindow?.Hide();
			return;
		}

		_splitPreviewWindow ??= new(_context);
		_splitPreviewWindow.ShowZones(cells, firstCellIndex, monitor);
	}

	private void RefreshCellOutlines()
	{
		if (
			!_showCellOutlines
			|| _isDragging
			// PickActiveWorkspace yields the workspace itself, while PickMonitorByWorkspace yields a
			// Result, so the two can't be chained in one condition.
			|| _context.Store.Pick(Pickers.PickActiveWorkspace()) is not IWorkspace workspace
			|| !_context.Store.Pick(Pickers.PickMonitorByWorkspace(workspace.Id)).TryGet(out IMonitor monitor)
			|| GetSliceLayoutEngine(workspace) is not SliceLayoutEngine layoutEngine
		)
		{
			return;
		}

		ImmutableList<IRectangle<int>> cellOutlines = layoutEngine.GetCellOutlines(monitor.WorkingArea, monitor);

		if (cellOutlines.Count == 0)
		{
			_splitPreviewWindow?.Hide();
			return;
		}

		_context.Store.Pick(Pickers.PickLastFocusedWindow(workspace.Id)).TryGet(out IWindow? focused);

		_splitPreviewWindow ??= new(_context);
		_splitPreviewWindow.ShowCellOutlines(
			cellOutlines,
			layoutEngine.GetOutlineIndexForWindow(focused),
			focused,
			monitor
		);
	}

	/// <inheritdoc />
	protected virtual void Dispose(bool disposing)
	{
		if (!_disposedValue)
		{
			if (disposing)
			{
				// dispose managed objects
				_context.Store.WindowEvents.WindowMoved -= WindowEvents_WindowMoved;
				_context.Store.WindowEvents.WindowMoveEnded -= WindowEvents_WindowMoveEnded;
				_context.Store.WindowEvents.WindowFocused -= WindowEvents_WindowFocused;
				_context.Store.WorkspaceEvents.WorkspaceLayoutCompleted -= WorkspaceEvents_WorkspaceLayoutCompleted;
				_shiftTimer?.Stop();
				if (_shiftTimer is not null)
				{
					_shiftTimer.Tick -= ShiftTimer_Tick;
				}
				_splitPreviewWindow?.Dispose();
			}

			// free unmanaged resources (unmanaged objects) and override finalizer
			// set large fields to null
			_disposedValue = true;
		}
	}

	/// <inheritdoc />
	public void Dispose()
	{
		// Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
		Dispose(disposing: true);
		GC.SuppressFinalize(this);
	}
}
