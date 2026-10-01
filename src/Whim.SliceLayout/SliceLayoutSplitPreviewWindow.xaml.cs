using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whim.SliceLayout;

/// <summary>
/// A transparent overlay which draws the cells of a heap stack layout, highlighting the one a split
/// would create.
/// </summary>
/// <remarks>
/// The overlay has two looks, and they share every mechanism below. The outline look draws a border
/// around each cell, which is what a Shift drag wants: the windows are still visible underneath and
/// the user is aiming at one of them. The zone look fills each cell instead and labels it, in the
/// spirit of PowerToys FancyZones - it is what holding Shift without dragging wants, because there
/// are no windows to aim at and the point is to read the layout, not to pick a target.
/// <br />
/// The window spans the monitor's working area and positions everything inside itself, rather than
/// resizing itself to the cells, so that a monitor scale factor only has to be applied once.
/// </remarks>
internal sealed partial class SliceLayoutSplitPreviewWindow : Microsoft.UI.Xaml.Window, IDisposable
{
	/// <summary>
	/// The title of the window.
	/// </summary>
	public static string WindowTitle { get; } = "Whim Slice Layout Split Preview";

	private readonly IContext _context;
	private readonly IWindow _window;
	private readonly TransparentWindowController _transparentWindowController;
	private bool _disposedValue;

	/// <summary>
	/// Initializes a new instance of the <see cref="SliceLayoutSplitPreviewWindow"/> class.
	/// </summary>
	/// <param name="context"></param>
	public SliceLayoutSplitPreviewWindow(IContext context)
	{
		_context = context;
		_window = this.InitializeBorderlessWindow(context, "Whim.SliceLayout", "SliceLayoutSplitPreviewWindow");
		this.SetIsShownInSwitchers(false);

		Title = WindowTitle;
		_transparentWindowController = _context.NativeManager.CreateTransparentWindowController(this);

		// The overlay sits on top of the window being dragged. It must never take the click, or the
		// drag would end against the overlay instead of the window underneath it.
		context.NativeManager.SetWindowExTransparent(_window.Handle);
	}

	/// <summary>
	/// The brushes the overlay draws with.
	/// <br />
	/// They live in a nested class on purpose: a static field of the window itself would run the
	/// window's static constructor - and with it activate the WinRT colour APIs - as soon as
	/// anything read <see cref="WindowTitle"/>, which the plugin does before WinUI is usable.
	/// </summary>
	private static class Palette
	{
		/// <summary>
		/// The colour of the zone labels, which sit on top of the fill.
		/// </summary>
		internal static readonly SolidColorBrush White = new(Microsoft.UI.Colors.White);

		/// <summary>
		/// The colour of an ordinary cell's outline.
		/// </summary>
		internal static readonly SolidColorBrush Cell = new(Color.FromArgb(160, 255, 255, 255));

		/// <summary>
		/// The colour of the deepest cell's outline - the one Shift would split.
		/// </summary>
		internal static readonly SolidColorBrush DeepestCell = new(Color.FromArgb(255, 120, 220, 255));

		/// <summary>
		/// The colour of the cell which currently holds the focused window.
		/// </summary>
		internal static readonly SolidColorBrush FocusedCell = new(Color.FromArgb(255, 255, 255, 255));

		/// <summary>
		/// The colour of the cell the split would create.
		/// </summary>
		internal static readonly SolidColorBrush Split = new(Color.FromArgb(255, 59, 158, 255));

		/// <summary>
		/// The fill of an ordinary zone. Kept well under the outline's opacity so that the windows
		/// underneath stay readable - the point is to see the layout, not to block it.
		/// </summary>
		internal static readonly SolidColorBrush ZoneFill = new(Color.FromArgb(64, 0, 120, 255));

		/// <summary>
		/// The fill of the deepest zone, which has to read as "the one you can split".
		/// </summary>
		internal static readonly SolidColorBrush DeepestZoneFill = new(Color.FromArgb(72, 0, 200, 180));
	}

	/// <summary>
	/// Draws an outline around every cell in <paramref name="cellRectangles"/>, picking out the
	/// deepest one, and - when the drop would split the layout - a border around
	/// <paramref name="splitRectangle"/>. All rectangles are relative to the monitor's working area.
	/// </summary>
	/// <param name="cellRectangles">The on-screen cells, in cell order, deepest last.</param>
	/// <param name="splitRectangle">The cell the split would create, or null when it wouldn't.</param>
	/// <param name="movingWindow">The window being dragged, which the borders draw on top of.</param>
	/// <param name="monitor">The monitor the rectangles are on.</param>
	public void Update(
		IReadOnlyList<IRectangle<int>> cellRectangles,
		IRectangle<int>? splitRectangle,
		IWindow movingWindow,
		IMonitor monitor
	) => Render(cellRectangles, splitRectangle, focusedOutlineIndex: null, anchorWindow: movingWindow, monitor);

	/// <summary>
	/// Draws the outlines without a split preview, and keeps them up outside of a drag.
	/// </summary>
	/// <param name="cellRectangles">The on-screen cells, in cell order, deepest last.</param>
	/// <param name="focusedOutlineIndex">
	/// Which entry of <paramref name="cellRectangles"/> holds the focused window, or null when
	/// nothing is focused. This is an offset into the list rather than the cell's index in the tree,
	/// because pruning drops the empty cells and the two don't line up.
	/// </param>
	/// <param name="anchorWindow">The window to draw over, or null to go above everything.</param>
	/// <param name="monitor">The monitor the rectangles are on.</param>
	public void ShowCellOutlines(
		IReadOnlyList<IRectangle<int>> cellRectangles,
		int? focusedOutlineIndex,
		IWindow? anchorWindow,
		IMonitor monitor
	) => Render(cellRectangles, splitRectangle: null, focusedOutlineIndex, anchorWindow, monitor);

	/// <summary>
	/// Fills every cell with a labelled block, in the style of PowerToys FancyZones: the cell's
	/// number in the corner and its size in the middle, with the deepest cell picked out as the one
	/// a Shift drag would split.
	/// </summary>
	/// <param name="cellRectangles">The on-screen cells, in cell order, deepest last.</param>
	/// <param name="firstCellIndex">
	/// The tree index of <paramref name="cellRectangles"/>[0], so that the labels name the cells the
	/// user refers to (C0, C4) rather than positions in the pruned list.
	/// </param>
	/// <param name="monitor">The monitor the rectangles are on.</param>
	public void ShowZones(IReadOnlyList<IRectangle<int>> cellRectangles, int firstCellIndex, IMonitor monitor)
	{
		Show(monitor, anchorWindow: null);

		SplitPreviewCanvas.Children.Clear();

		for (int idx = 0; idx < cellRectangles.Count; idx++)
		{
			// The engine orders the cells so that the deepest - the only one which splits - comes
			// last, so highlighting that one is what tells the user where a split would land.
			bool isDeepest = idx == cellRectangles.Count - 1;
			AddZone(
				cellRectangles[idx],
				monitor,
				isDeepest ? Palette.DeepestZoneFill : Palette.ZoneFill,
				isDeepest ? Palette.DeepestCell : Palette.Cell,
				isDeepest ? 2 : 1,
				cellIndex: firstCellIndex + idx,
				isDeepest
			);
		}
	}

	private void Render(
		IReadOnlyList<IRectangle<int>> cellRectangles,
		IRectangle<int>? splitRectangle,
		int? focusedOutlineIndex,
		IWindow? anchorWindow,
		IMonitor monitor
	)
	{
		// The window has to be positioned before the cells are measured against it: where its client
		// area ends up on screen is what the cell rectangles have to be made relative to.
		Show(monitor, anchorWindow);

		SplitPreviewCanvas.Children.Clear();

		for (int idx = 0; idx < cellRectangles.Count; idx++)
		{
			// The engine orders the cells so that the deepest - the only one which splits - comes
			// last, so highlighting that one is what tells the user where a split would land.
			bool isDeepest = idx == cellRectangles.Count - 1;
			AddBorder(cellRectangles[idx], monitor, isDeepest ? Palette.DeepestCell : Palette.Cell, isDeepest ? 2 : 1);
		}

		// The focused cell's outline goes last so it lands on top of the deepest cell's when the
		// two are the same cell, which is the common case.
		if (
			focusedOutlineIndex is int focused
			&& focused >= 0
			&& focused < cellRectangles.Count
			&& focused != cellRectangles.Count - 1
		)
		{
			AddBorder(cellRectangles[focused], monitor, Palette.FocusedCell, 2);
		}

		if (splitRectangle is not null)
		{
			AddBorder(splitRectangle, monitor, Palette.Split, 3);
		}
	}

	/// <summary>
	/// Positions the overlay over the monitor's working area and shows it.
	/// </summary>
	/// <param name="monitor"></param>
	/// <param name="anchorWindow">
	/// The window to sit above, or null for HWND_TOP. The overlay is a hint, so it must never steal
	/// focus.
	/// </param>
	private void Show(IMonitor monitor, IWindow? anchorWindow)
	{
		// The border is a hint drawn over the window being dragged, so it goes directly above it and
		// must not steal focus. With no anchor to sit above, the overlay has to go to the very top of
		// the Z-order - and it has to be HWND_TOP explicitly, because DeferWindowPosState's null
		// default is new HWND(1), which is HWND_BOTTOM: that would bury the overlay underneath every
		// window it is meant to annotate. default(HWND) is a zero handle, i.e. HWND_TOP.
		using DeferWindowPosHandle handle = _context.NativeManager.DeferWindowPos();
		handle.DeferWindowPos(
			new DeferWindowPosState(
				_window.Handle,
				WindowSize.Normal,
				monitor.WorkingArea,
				hwndInsertAfter: anchorWindow?.Handle ?? default(HWND),
				flags: SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
			)
		);
	}

	/// <summary>
	/// Where the overlay's client area starts on screen, in absolute physical pixels.
	/// <br />
	/// The cells are absolute screen rectangles, but they have to be drawn in the overlay's own
	/// coordinate space - and that space starts at the client area, not at the window rectangle.
	/// A WinUI window keeps a caption and an invisible resize border, and
	/// <see cref="DeferWindowPosHandle"/> shifts the window by <see cref="INativeManager.GetWindowOffset"/>
	/// to compensate for them, so the client area does not land where the working area was requested.
	/// </summary>
	private IPoint<int> GetCanvasOrigin() => _context.NativeManager.GetClientAreaOrigin(_window.Handle);

	/// <summary>
	/// The scale factor to divide absolute pixel rectangles by before positioning them inside the
	/// overlay: the window is sized in physical pixels, its contents are laid out in logical ones.
	/// </summary>
	/// <param name="monitor"></param>
	private static double GetScale(IMonitor monitor) => monitor.ScaleFactor / 100.0;

	/// <summary>
	/// Hides the window.
	/// </summary>
	public void Hide() => _window.Hide();

	private void AddBorder(IRectangle<int> rectangle, IMonitor monitor, Brush brush, double thickness)
	{
		double scale = GetScale(monitor);
		IPoint<int> origin = GetCanvasOrigin();

		Border border = new()
		{
			BorderBrush = brush,
			BorderThickness = new Thickness(thickness),
			CornerRadius = new CornerRadius(4),
			Width = rectangle.Width / scale,
			Height = rectangle.Height / scale,
			IsHitTestVisible = false,
		};

		Canvas.SetLeft(border, (rectangle.X - origin.X) / scale);
		Canvas.SetTop(border, (rectangle.Y - origin.Y) / scale);
		SplitPreviewCanvas.Children.Add(border);
	}

	/// <summary>
	/// A filled block with the cell's number in its top left corner and its size across the middle.
	/// </summary>
	private void AddZone(
		IRectangle<int> rectangle,
		IMonitor monitor,
		Brush fill,
		Brush border,
		double thickness,
		int cellIndex,
		bool isDeepest
	)
	{
		double scale = GetScale(monitor);
		IPoint<int> origin = GetCanvasOrigin();
		double width = rectangle.Width / scale;
		double height = rectangle.Height / scale;

		TextBlock caption = new()
		{
			Text = isDeepest ? $"C{cellIndex}  ·  可分裂" : $"C{cellIndex}",
			Foreground = Palette.White,
			FontSize = Math.Clamp(height * 0.16, 9, 18),
			Margin = new Thickness(6, 3, 0, 0),
			IsHitTestVisible = false,
		};

		TextBlock size = new()
		{
			Text = string.Create(CultureInfo.InvariantCulture, $"{rectangle.Width} x {rectangle.Height}"),
			Foreground = Palette.White,
			Opacity = 0.85,
			FontSize = Math.Clamp(height * 0.16, 9, 18),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			IsHitTestVisible = false,
		};

		// The fill and the two labels live in a grid so that the caption can sit in the corner while
		// the size stays centred, which is what FancyZones does.
		Grid grid = new()
		{
			Width = width,
			Height = height,
			Background = fill,
			BorderBrush = border,
			BorderThickness = new Thickness(thickness),
			CornerRadius = new CornerRadius(4),
			IsHitTestVisible = false,
		};

		grid.Children.Add(size);
		grid.Children.Add(caption);

		Canvas.SetLeft(grid, (rectangle.X - origin.X) / scale);
		Canvas.SetTop(grid, (rectangle.Y - origin.Y) / scale);
		SplitPreviewCanvas.Children.Add(grid);
	}

	/// <summary>
	/// Disposes the window.
	/// </summary>
	/// <param name="disposing"></param>
	private void Dispose(bool disposing)
	{
		if (!_disposedValue)
		{
			if (disposing)
			{
				// dispose managed objects
				_transparentWindowController.Dispose();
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
