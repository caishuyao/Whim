using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests how the heap stack layout places windows into its cells: which cell a new window lands in,
/// what happens once every cell is occupied, and which window of a stacked cell is the visible one.
/// </summary>
/// <remarks>
/// The engine's window list is a <em>flattened</em> view of the cells, in cell order - so window
/// index 0 is not necessarily the first window which was added. These tests therefore look windows
/// up by identity via <see cref="CellOf"/> rather than by index.
/// </remarks>
public class HeapStackCellTests
{
	private static readonly LayoutEngineIdentity identity = new();
	private static readonly IRectangle<int> primaryMonitorBounds = new Rectangle<int>(0, 0, 100, 100);

	/// <summary>
	/// Creates an empty heap stack layout engine, with the default depth.
	/// </summary>
	private static SliceLayoutEngine CreateEngine(IContext ctx) =>
		(SliceLayoutEngine)
			SliceLayouts.CreateHeapStackLayout(
				ctx,
				Substitute.For<ISliceLayoutPlugin>(),
				identity,
				SliceLayouts.HeapStackDefaultDepth
			);

	/// <summary>
	/// Adds <paramref name="count"/> distinct windows, in order.
	/// </summary>
	private static (SliceLayoutEngine Engine, IWindow[] Windows) AddWindows(SliceLayoutEngine engine, int count)
	{
		IWindow[] windows = Enumerable.Range(0, count).Select(_ => Substitute.For<IWindow>()).ToArray();
		foreach (IWindow window in windows)
		{
			engine = (SliceLayoutEngine)engine.AddWindow(window);
		}

		return (engine, windows);
	}

	/// <summary>
	/// The cell each of the given windows sits in, in the order the windows were passed in.
	/// </summary>
	/// <param name="engine"></param>
	/// <param name="windows"></param>
	private static int[] CellOf(SliceLayoutEngine engine, params IWindow[] windows)
	{
		int[] cellIndices = engine.GetWindowCellIndices();
		return windows.Select(w => cellIndices[engine.Windows.IndexOf(w)]).ToArray();
	}

	/// <summary>
	/// A new window goes into the first empty cell, so the cells fill from the top left down the
	/// right hand side. With the default depth that is five cells.
	/// </summary>
	[Theory]
	[InlineAutoSubstituteData(1, new[] { 0 })]
	[InlineAutoSubstituteData(2, new[] { 0, 1 })]
	[InlineAutoSubstituteData(3, new[] { 0, 1, 2 })]
	[InlineAutoSubstituteData(4, new[] { 0, 1, 2, 3 })]
	[InlineAutoSubstituteData(5, new[] { 0, 1, 2, 3, 4 })]
	public void AddWindow_FillsCellsInOrder(int windowCount, int[] expectedCells, IContext ctx)
	{
		// Given
		SliceLayoutEngine engine = CreateEngine(ctx);

		// When
		(SliceLayoutEngine engineWithWindows, IWindow[] windows) = AddWindows(engine, windowCount);

		// Then
		CellOf(engineWithWindows, windows).Should().Equal(expectedCells);
	}

	/// <summary>
	/// Once every cell is occupied, further windows stack on the first cell rather than the last one.
	/// The first cell is the largest, so the window which arrived last is still readable - stacking
	/// into the deepest cell would hide it.
	/// </summary>
	[Theory]
	[InlineAutoSubstituteData(6, new[] { 0, 1, 2, 3, 4, 0 })]
	[InlineAutoSubstituteData(7, new[] { 0, 1, 2, 3, 4, 0, 0 })]
	[InlineAutoSubstituteData(8, new[] { 0, 1, 2, 3, 4, 0, 0, 0 })]
	public void AddWindow_OverflowsIntoTheFirstCell(int windowCount, int[] expectedCells, IContext ctx)
	{
		// Given - the default depth gives five cells.
		SliceLayoutEngine engine = CreateEngine(ctx);
		SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth).Should().Be(5);

		// When
		(SliceLayoutEngine engineWithWindows, IWindow[] windows) = AddWindows(engine, windowCount);

		// Then
		CellOf(engineWithWindows, windows).Should().Equal(expectedCells);
	}

	/// <summary>
	/// The overflow cell is the first one, as declared by
	/// <see cref="SliceLayouts.HeapStackOverflowCell"/>.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void OverflowCellIsTheFirstCell(IContext ctx)
	{
		SliceLayoutEngine engine = CreateEngine(ctx);
		(SliceLayoutEngine filled, IWindow[] windows) = AddWindows(engine, 8);

		// The sixth window onwards all land in the overflow cell.
		CellOf(filled, windows[5], windows[6], windows[7]).Should().Equal([0, 0, 0]);
		SliceLayouts.HeapStackOverflowCell.Should().Be(0);
	}

	/// <summary>
	/// Every cell shows the window on top of its own stack - the last one which was added to it - and
	/// hides the ones underneath.
	/// </summary>
	/// <summary>
	/// Every window in a cell is laid out at the cell's full rectangle, so the windows of a cell
	/// cover one another instead of being minimized away.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void DoLayout_CoversTheWindowsOfEachCell(IContext ctx)
	{
		// Given - five cells filled, then three more windows stacking into the first cell.
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 8);

		// When
		IWindowState[] states = engine.DoLayout(primaryMonitorBounds, Substitute.For<IMonitor>()).ToArray();

		// Then - eight states, one per window, and none of them is minimized away.
		states.Should().HaveCount(8);
		states.Should().OnlyContain(s => s.WindowSize == WindowSize.Normal);

		// The four windows in the overflowed first cell all share that cell's rectangle, so they
		// cover each other rather than disappearing.
		IWindowState[] firstCell = states.Where(s => CellOf(engine, s.Window)[0] == 0).ToArray();
		firstCell.Should().HaveCount(4);
		firstCell
			.Select(s => s.Window)
			.Should()
			.BeEquivalentTo(new[] { windows[0], windows[5], windows[6], windows[7] });
		IRectangle<int> cellRect = firstCell[0].Rectangle;
		firstCell
			.Should()
			.OnlyContain(s =>
				s.Rectangle.X == cellRect.X
				&& s.Rectangle.Y == cellRect.Y
				&& s.Rectangle.Width == cellRect.Width
				&& s.Rectangle.Height == cellRect.Height
			);
		firstCell[0].Rectangle.Should().NotBe(new Rectangle<int>());
	}

	/// <summary>
	/// A genuinely minimized window is the only kind which is minimized onto an empty rectangle.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void DoLayout_OnlyMinimizesGenuinelyMinimizedWindows(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 6);

		// When - the first window is minimized.
		SliceLayoutEngine minimized = (SliceLayoutEngine)engine.MinimizeWindowStart(windows[0]);
		IWindowState[] states = minimized.DoLayout(primaryMonitorBounds, Substitute.For<IMonitor>()).ToArray();

		// Then - the minimized window is on an empty rectangle, and everything else is normal.
		IWindowState hidden = states.Single(s => s.Window == windows[0]);
		hidden.WindowSize.Should().Be(WindowSize.Minimized);
		hidden.Rectangle.Should().Be(new Rectangle<int>());

		states.Where(s => s.Window != windows[0]).Should().OnlyContain(s => s.WindowSize == WindowSize.Normal);

		// The sixth window stacked on top of the first one, so it keeps a real rectangle.
		IWindowState visible = states.Single(s => s.Window == windows[5]);
		visible.WindowSize.Should().Be(WindowSize.Normal);
		visible.Rectangle.Should().NotBe(new Rectangle<int>());
	}

	/// <summary>
	/// Restoring a minimized window puts it on top of the cell it came from, so that the windows
	/// above its old depth don't cover it again.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void MinimizeWindowEnd_PutsTheWindowOnTopOfItsCell(IContext ctx)
	{
		// Given - the first five windows fill the cells, then two more overflow into cell 0.
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 7);
		CellOf(engine, windows).Should().Equal(0, 1, 2, 3, 4, 0, 0);

		// When - a window which is buried in cell 0 is minimized and then restored.
		SliceLayoutEngine minimized = (SliceLayoutEngine)engine.MinimizeWindowStart(windows[5]);
		SliceLayoutEngine restored = (SliceLayoutEngine)minimized.MinimizeWindowEnd(windows[5]);

		// Then - it is still in cell 0, but now on top of the stack rather than under window 6.
		CellOf(restored, windows).Should().Equal(0, 1, 2, 3, 4, 0, 0);
		CellOf(restored, windows[6], windows[5]).Should().Equal(0, 0);
		restored.Windows.IndexOf(windows[5]).Should().BeGreaterThan(restored.Windows.IndexOf(windows[6]));
	}

	/// <summary>
	/// Closing a window empties its cell, and the space goes back to the sibling cells. The other
	/// windows keep the cells they were in - a cell's identity doesn't depend on it being occupied.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void RemoveWindow_EmptiesTheCellAndTheOthersGrow(IContext ctx)
	{
		// Given - three windows, one in each of the first three cells.
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 3);
		CellOf(engine, windows).Should().Equal(0, 1, 2);

		// When - the window in the second cell is closed.
		SliceLayoutEngine engineWithoutWindow = (SliceLayoutEngine)engine.RemoveWindow(windows[1]);

		// Then - the remaining windows keep their cells, and the layout closes the gap.
		CellOf(engineWithoutWindow, windows[0], windows[2]).Should().Equal(0, 2);
		engineWithoutWindow.Count.Should().Be(2);

		IWindowState[] states = engineWithoutWindow
			.DoLayout(primaryMonitorBounds, Substitute.For<IMonitor>())
			.ToArray();
		states.Should().HaveCount(2);

		// With the gap closed, the two cells share the whole screen between them.
		states.Sum(s => s.Rectangle.Width * s.Rectangle.Height).Should().Be(100 * 100);
	}

	/// <summary>
	/// A minimized window comes back to the cell it was in, at the depth it was at.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void MinimizeWindowEnd_RestoresTheWindowToItsCell(IContext ctx)
	{
		// Given - cell 0 holds two windows, the first one and the sixth.
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 6);
		CellOf(engine, windows[0], windows[5]).Should().Equal(0, 0);

		// When - the window underneath on cell 0's stack is minimized and then restored.
		SliceLayoutEngine minimized = (SliceLayoutEngine)engine.MinimizeWindowStart(windows[0]);
		CellOf(minimized, windows[5]).Should().Equal(0);

		SliceLayoutEngine restored = (SliceLayoutEngine)minimized.MinimizeWindowEnd(windows[0]);

		// Then - it is back in cell 0, underneath the other window, where it started.
		CellOf(restored, windows[0], windows[5]).Should().Equal(0, 0);
		restored.Count.Should().Be(6);
	}

	/// <summary>
	/// Minimizing the window on top of a cell reveals the one underneath it.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void MinimizeWindowStart_RevealsTheWindowUnderneath(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, IWindow[] windows) = AddWindows(CreateEngine(ctx), 6);

		// When - the window on top of cell 0 is minimized.
		SliceLayoutEngine minimized = (SliceLayoutEngine)engine.MinimizeWindowStart(windows[5]);

		// Then - the window which was underneath is now the visible one.
		IWindowState[] states = minimized.DoLayout(primaryMonitorBounds, Substitute.For<IMonitor>()).ToArray();
		states.Should().Contain(s => s.Window == windows[0] && s.WindowSize == WindowSize.Normal);
		states.Should().Contain(s => s.Window == windows[5] && s.WindowSize == WindowSize.Minimized);
	}

	/// <summary>
	/// Adding the same window twice is a no-op, so a cell never ends up with a duplicate.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void AddWindow_IsIdempotent(IContext ctx, IWindow window)
	{
		// Given
		SliceLayoutEngine engine = (SliceLayoutEngine)CreateEngine(ctx).AddWindow(window);

		// When
		SliceLayoutEngine engineAgain = (SliceLayoutEngine)engine.AddWindow(window);

		// Then
		CellOf(engineAgain, window).Should().Equal([0]);
		engineAgain.Count.Should().Be(1);
	}

	/// <summary>
	/// A layout which doesn't manage its cells keeps every window visible, which is how the other
	/// slice layouts behave.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void NonStackedLayoutsAreUnaffected(IContext ctx, SliceLayoutPlugin plugin)
	{
		// Given
		SliceLayoutEngine engine = new(ctx, plugin, identity, SampleSliceLayouts.CreateNestedLayout());

		// When
		(SliceLayoutEngine withWindows, _) = AddWindows(engine, 3);

		// Then - no cells are tracked, and every window is shown.
		IWindowState[] states = withWindows.DoLayout(primaryMonitorBounds, Substitute.For<IMonitor>()).ToArray();
		states.Should().HaveCount(3);
		states.Should().OnlyContain(s => s.WindowSize == WindowSize.Normal);
	}
}
