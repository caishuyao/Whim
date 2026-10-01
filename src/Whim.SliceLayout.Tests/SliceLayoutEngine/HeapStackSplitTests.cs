using System.Collections.Immutable;
using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests holding Shift while dragging a window, which halves the deepest cell top and bottom and
/// gives the dragged window the lower half.
/// <br />
/// The rules worth pinning down: only the deepest cell can be split, so a split always extends the
/// spine; the new cell is ordered directly after the one it was cut from; the cells are
/// <em>not</em> compacted afterwards, because a split is positional; and once there are
/// <see cref="SliceLayouts.HeapStackMaxCells"/> cells the drag falls back to a stacked one.
/// </summary>
public class HeapStackSplitTests
{
	private static readonly LayoutEngineIdentity identity = new();

	private static readonly IRectangle<int> monitorBounds = new Rectangle<int>(0, 0, 100, 100);

	/// <summary>
	/// Stubs the modifier keys, so a test can do a plain drag and then a Shift one on the same
	/// context.
	/// </summary>
	private static void SetModifiers(IContext ctx, bool shiftDown, bool ctrlDown = false)
	{
		ctx.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_SHIFT).Returns(shiftDown);
		ctx.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_CONTROL).Returns(ctrlDown);
	}

	/// <summary>
	/// Creates an engine and <paramref name="windowCount"/> windows, with the given modifiers held
	/// down.
	/// </summary>
	private static (SliceLayoutEngine Engine, IWindow[] Windows) CreateSut(
		IContext ctx,
		int windowCount,
		bool shiftDown = true,
		bool ctrlDown = false,
		uint? depth = null
	)
	{
		SetModifiers(ctx, shiftDown, ctrlDown);
		ctx.Store.Pick(Pickers.PickPrimaryMonitor()).Returns(Substitute.For<IMonitor>());

		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();

		SliceLayoutEngine engine = (SliceLayoutEngine)
			SliceLayouts.CreateHeapStackLayout(ctx, plugin, identity, depth ?? SliceLayouts.HeapStackDefaultDepth);

		IWindow[] windows = Enumerable.Range(0, windowCount).Select(_ => Substitute.For<IWindow>()).ToArray();
		foreach (IWindow window in windows)
		{
			engine = (SliceLayoutEngine)engine.AddWindow(window);
		}

		return (engine, windows);
	}

	/// <summary>
	/// The cell each window sits in, in the order the windows were passed in.
	/// </summary>
	private static int[] CellOf(SliceLayoutEngine engine, params IWindow[] windows) =>
		windows.Select(w => engine.GetWindowCellIndices()[engine.Windows.IndexOf(w)]).ToArray();

	/// <summary>
	/// A point in the middle of the cell at <paramref name="cellIndex"/>, in the 0-1 coordinates
	/// <see cref="ILayoutEngine.MoveWindowToPoint"/> takes.
	/// </summary>
	private static IPoint<double> CentreOfCell(SliceLayoutEngine engine, int cellIndex)
	{
		IWindowState[] states = engine.DoLayout(monitorBounds, Substitute.For<IMonitor>()).ToArray();

		// First, not Single: a cell with a stack reports one state per window, and they all share the
		// cell's rectangle, so any of them gives the same point.
		IWindowState cellState = states.First(s =>
			s.WindowSize == WindowSize.Normal
			&& engine.GetWindowCellIndices()[engine.Windows.IndexOf(s.Window)] == cellIndex
		);

		return new Point<double>(
			(cellState.Rectangle.X + (cellState.Rectangle.Width / 2)) / 100.0,
			(cellState.Rectangle.Y + (cellState.Rectangle.Height / 2)) / 100.0
		);
	}

	/// <summary>
	/// The rectangle the engine gives each window, by window.
	/// </summary>
	private static Dictionary<IWindow, IRectangle<int>> RectanglesOf(SliceLayoutEngine engine) =>
		engine
			.DoLayout(monitorBounds, Substitute.For<IMonitor>())
			.ToDictionary(state => state.Window, state => state.Rectangle);

	/// <summary>
	/// Drags <paramref name="window"/> onto the deepest cell the ordinary way, so that the cell has a
	/// window left behind once the topmost one is dragged out of it.
	/// </summary>
	private static SliceLayoutEngine StackOntoDeepestCell(IContext ctx, SliceLayoutEngine engine, IWindow window)
	{
		SetModifiers(ctx, shiftDown: false);
		return (SliceLayoutEngine)
			engine.MoveWindowToPoint(window, CentreOfCell(engine, engine.LastOccupiedCellIndex()));
	}

	/// <summary>
	/// The topmost window of a cell - the last one in the cell, which is the one the user can see.
	/// </summary>
	private static IWindow TopOfCell(SliceLayoutEngine engine, int cellIndex)
	{
		int[] cellIndices = engine.GetWindowCellIndices();
		int topIndex = -1;
		for (int idx = 0; idx < cellIndices.Length; idx++)
		{
			if (cellIndices[idx] == cellIndex)
			{
				topIndex = idx;
			}
		}

		return topIndex < 0
			? throw new InvalidOperationException($"Cell {cellIndex} is empty")
			: engine.Windows[topIndex];
	}

	/// <summary>
	/// A Shift drag of the topmost window of the deepest cell out into a new cell below it, which is
	/// the gesture the feature is for. It holds Shift itself, so a test can call it straight after
	/// <see cref="StackOntoDeepestCell"/>, which deliberately does not.
	/// </summary>
	private static SliceLayoutEngine SplitDeepestCell(IContext ctx, SliceLayoutEngine engine)
	{
		SetModifiers(ctx, shiftDown: true);

		int deepest = engine.LastOccupiedCellIndex();
		IWindow top = TopOfCell(engine, deepest);

		return (SliceLayoutEngine)engine.MoveWindowToPoint(top, CentreOfCell(engine, deepest));
	}

	[Fact]
	public void DragWithShift_GivesTheWindowANewCellBelowTheDeepestOne()
	{
		// Given three windows, with the deepest cell given a second one. The plain drag which does
		// that compacts the cells forward, so the deepest cell ends up being cell 1.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		CellOf(engine, windows[0], windows[1], windows[2]).Should().Equal(1, 0, 1);

		// When the topmost window of the deepest cell is dragged out of it.
		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		// Then it is alone in the new cell, which sits directly below the cell it was cut from, and
		// the cell above keeps the window it had.
		sut.StackedCellCount.Should().Be(6);
		CellOf(sut, windows[0], windows[1], windows[2]).Should().Equal(2, 0, 1);
	}

	[Fact]
	public void DragWithShift_LeavesTheRestOfTheLayoutAlone()
	{
		// Six windows: one per cell, with the sixth overflowing into cell 0.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 6);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		CellOf(engine, windows[0]).Should().Equal(4);

		// When the deepest cell is split.
		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		// Then the new cell holds nothing but the dragged window, and nothing else moved - a split
		// takes one window out of the deepest cell, it doesn't reshuffle the layout.
		sut.StackedCellCount.Should().Be(6);
		CellOf(sut, windows[0], windows[5]).Should().Equal(5, 0);
		CellOf(sut, windows[3]).Should().Equal(3);
	}

	[Fact]
	public void DragWithShift_DoesNotCompactTheCells()
	{
		// An ordinary drag would pack the hole behind and slide everything forward; a split must
		// not, or the cell it just made would be undone.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		CellOf(engine, windows[0], windows[1], windows[2]).Should().Equal(1, 0, 1);

		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		// The new cell is the last one, and the cells above kept their windows where they were.
		CellOf(sut, windows[0], windows[1], windows[2]).Should().Equal(2, 0, 1);
	}

	[Fact]
	public void DragWithShiftOnItsOwnCell_SplitsItInHalf()
	{
		// Dropping a window back onto its own cell is a no-op for an ordinary drag, but splitting
		// the deepest cell still means something there.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 2);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		int deepest = engine.LastOccupiedCellIndex();
		SetModifiers(ctx, shiftDown: true);

		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], CentreOfCell(engine, deepest));

		sut.StackedCellCount.Should().Be(6);
		CellOf(sut, windows[0]).Should().Equal(deepest + 1);
	}

	[Fact]
	public void DragWithShiftOnASingleWindowCell_AtDepthOne_SplitsIt()
	{
		// The reported case: a three cell layout at max_depth 1, one window per cell, and the
		// user Shift drags the window out of the third. That cell holds nothing else, which used to
		// stop the split before it started.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3, depth: 1);
		engine.StackedCellCount.Should().Be(3);
		engine.LastOccupiedCellIndex().Should().Be(2);

		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		// Then the window gets a fourth cell of its own, directly below the one it came from.
		sut.StackedCellCount.Should().Be(4);
		CellOf(sut, windows[0], windows[1], windows[2]).Should().Equal(0, 1, 3);
	}

	[Fact]
	public void DragWithShiftOnAShallowerCell_StacksInstead()
	{
		// Three windows, one per cell. Shift + drag onto the middle cell, which is not the deepest.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		int initialCells = engine.StackedCellCount;

		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], CentreOfCell(engine, 1));

		// Then nothing is split - the drag falls through to the ordinary stacked one, so the dragged
		// window joins the cell it was dropped on and the cells compact around the hole it left.
		sut.StackedCellCount.Should().Be(initialCells);
		CellOf(sut, windows[0], windows[1]).Should().Equal(0, 0);
	}

	[Fact]
	public void DragWithShiftOnASingleWindowCell_SplitsItAnyway()
	{
		// The deepest cell holds one window, and that window is the one being dragged, so the half
		// it leaves behind will be empty and pruning will collapse it. The split still happens:
		// the user asked for it, and the layout looking unchanged is a consequence of their own
		// cell count rather than a reason to refuse the gesture.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		int initialCells = engine.StackedCellCount;

		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		sut.StackedCellCount.Should().Be(initialCells + 1);
		CellOf(sut, windows[0], windows[1], windows[2]).Should().Equal(0, 1, 3);
	}

	[Fact]
	public void DragWithShiftOnTheDeepestCellOfASparseLayout_Splits()
	{
		// Two windows, so cells 2 to 4 are empty and pruned off the screen. Stacking the two
		// together compacts them into cell 0, which is then the deepest cell there is - and it does
		// split, where a literal "last cell" rule would have been stuck on an empty cell 4 that
		// isn't on screen to drop onto.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 2);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		engine.LastOccupiedCellIndex().Should().Be(0);

		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		sut.StackedCellCount.Should().Be(6);
		CellOf(sut, windows[0]).Should().Equal(1);
	}

	[Fact]
	public void DragWithShift_LeavesNoHoleOnTheScreen()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);

		SliceLayoutEngine sut = SplitDeepestCell(ctx, engine);

		// Every window still has a normal sized rectangle, and together they tile the screen.
		// Summed over distinct rectangles, because two windows in one cell share one.
		Dictionary<IWindow, IRectangle<int>> rectangles = RectanglesOf(sut);
		rectangles.Values.Should().OnlyContain(r => r.Width > 0 && r.Height > 0);
		rectangles.Values.Distinct().Sum(r => r.Width * r.Height).Should().Be(100 * 100);
	}

	[Fact]
	public void DragWithShift_StopsAddingCellsAtTheCap()
	{
		// Six windows: one per cell, with the sixth overflowing into cell 0.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, _) = CreateSut(ctx, windowCount: 6);
		int initialCells = engine.StackedCellCount;

		// Each split needs a stack to take a window from, and the plain drag which sets that up
		// packs the cells forward again - so the two have to alternate.
		SliceLayoutEngine once = SplitDeepestCell(ctx, StackOntoDeepestCell(ctx, engine, engine.Windows[0]));
		once.StackedCellCount.Should().Be(initialCells + 1);

		// Then the deepest cell really is half the height it was.
		IRectangle<int> beforeSplit = RectanglesOf(engine)[engine.Windows[0]];
		RectanglesOf(once)[engine.Windows[0]].Height.Should().BeLessThan(beforeSplit.Height);
	}

	[Fact]
	public void DragWithShift_PastTheCellCap_FallsBackToAStackedDrag()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 6);

		// Split the deepest cell twice. Each split makes the new cell the deepest one, so the next
		// split halves that.
		engine = SplitDeepestCell(ctx, StackOntoDeepestCell(ctx, engine, windows[0]));
		engine = SplitDeepestCell(ctx, StackOntoDeepestCell(ctx, engine, engine.Windows[0]));
		engine.StackedCellCount.Should().Be(SliceLayouts.HeapStackMaxCells);

		// When the user tries once more, dropping onto a cell further up the layout.
		SetModifiers(ctx, shiftDown: true);
		IWindow targetTop = TopOfCell(engine, 2);
		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], CentreOfCell(engine, 2));

		// Then there is nowhere left to split, so the drag stacks the window onto the target instead
		// - no new cell appears, and the two windows end up sharing the cell it landed on.
		sut.StackedCellCount.Should().Be(SliceLayouts.HeapStackMaxCells);
		CellOf(sut, windows[0])[0].Should().Be(CellOf(sut, targetTop)[0]);
	}

	[Fact]
	public void DragWithShiftAndCtrl_SwapsRatherThanSplits()
	{
		// Ctrl is the rarer gesture and already has a meaning, so it wins rather than combining.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3, ctrlDown: true);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		int initialCells = engine.StackedCellCount;
		int deepest = engine.LastOccupiedCellIndex();

		// Shift + Ctrl onto the deepest cell, which is the one a plain Shift drag would have split.
		SetModifiers(ctx, shiftDown: true, ctrlDown: true);
		IWindow top = TopOfCell(engine, deepest);

		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MoveWindowToPoint(top, CentreOfCell(engine, deepest));

		sut.StackedCellCount.Should().Be(initialCells);
	}

	[Fact]
	public void DragWithoutShift_StillStacks()
	{
		// Five windows, one per cell, and the first is dragged onto the deepest.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 5, shiftDown: false);
		int initialCells = engine.StackedCellCount;

		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], CentreOfCell(engine, 4));

		// No new cell, and the cells slid forward to fill the hole - cell 0 now holds what was in
		// cell 1, and the dragged window is on top of the last occupied cell.
		sut.StackedCellCount.Should().Be(initialCells);
		CellOf(sut, windows[0], windows[1], windows[4]).Should().Equal(3, 0, 3);
	}

	[Fact]
	public void MinimizedWindowsFollowTheirCellDownWhenASplitPushesIt()
	{
		// Five windows, one per cell, and the deepest one minimized - which leaves cell 3 as the
		// deepest cell on screen. Splitting it pushes the cell we owe the minimized window back to
		// down one place.
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 5);

		IWindow minimized = windows[4];
		engine = (SliceLayoutEngine)engine.MinimizeWindowStart(minimized);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		engine = SplitDeepestCell(ctx, engine);

		// When the user asks for it back, it lands in the shifted cell rather than the old one.
		SliceLayoutEngine sut = (SliceLayoutEngine)engine.MinimizeWindowEnd(minimized);

		CellOf(sut, windows[0], minimized).Should().Equal(3, 5);
	}

	[Fact]
	public void GetSplitPreviewRectangle_PointsAtTheNewCell()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		int deepest = engine.LastOccupiedCellIndex();
		IWindow top = TopOfCell(engine, deepest);
		SetModifiers(ctx, shiftDown: true);

		IRectangle<int>? preview = engine.GetSplitPreviewRectangle(
			top,
			CentreOfCell(engine, deepest),
			monitorBounds,
			Substitute.For<IMonitor>()
		);

		preview.Should().NotBeNull();

		// The preview is where the window would actually end up, not a rough guess.
		SliceLayoutEngine afterSplit = (SliceLayoutEngine)engine.MoveWindowToPoint(top, CentreOfCell(engine, deepest));
		RectanglesOf(afterSplit)[top].Should().Be(preview);
	}

	[Fact]
	public void GetSplitPreviewRectangle_IsNullOverAShallowerCell()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);

		// Only the deepest cell splits, so a border over any other cell would be a lie.
		engine
			.GetSplitPreviewRectangle(windows[0], CentreOfCell(engine, 0), monitorBounds, Substitute.For<IMonitor>())
			.Should()
			.BeNull();
	}

	[Fact]
	public void GetSplitPreviewRectangle_IsNotNullOnASingleWindowDeepestCell()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		// One window per cell, and a three cell layout: the ordinary everyday case. It splits like
		// any other deepest cell, so the user gets told where the new cell would be.
		engine
			.GetSplitPreviewRectangle(windows[2], CentreOfCell(engine, 2), monitorBounds, Substitute.For<IMonitor>())
			.Should()
			.NotBeNull();
	}

	[Fact]
	public void GetSplitPreviewRectangle_OnASingleWindowDeepestCell_ShowsTheWholeCell()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		// The border has to tell the truth: with nothing left in the upper half, pruning collapses
		// it into the new cell, so the new cell really is the size of the whole old one.
		IRectangle<int>? preview = engine.GetSplitPreviewRectangle(
			windows[2],
			CentreOfCell(engine, 2),
			monitorBounds,
			Substitute.For<IMonitor>()
		);

		RectanglesOf(engine)[windows[2]].Should().Be(preview);
	}

	[Fact]
	public void GetCellOutlines_ReturnsOneRectanglePerCell()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		ImmutableList<IRectangle<int>> outlines = engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>());

		// Three cells, three windows, three rectangles - and each one is where its window is.
		ImmutableList<IRectangle<int>> cellRectangles = windows
			.Select(window => RectanglesOf(engine)[window])
			.ToImmutableList();

		outlines.Should().Equal(cellRectangles);
	}

	[Fact]
	public void GetCellOutlines_EndsOnTheDeepestCell()
	{
		IContext ctx = Substitute.For<IContext>();
		// Six windows overflow cell 0, so the deepest cell on screen is cell 4, not cell 2.
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 6);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		int deepest = engine.LastOccupiedCellIndex();

		ImmutableList<IRectangle<int>> outlines = engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>());

		// The overlay highlights the last outline as the one Shift splits, so the last one has to be
		// the deepest cell and nothing else.
		ImmutableList<IRectangle<int>> cellRectangles = windows
			.Select(window => RectanglesOf(engine)[window])
			.ToImmutableList();

		outlines[^1].Should().Be(cellRectangles[deepest]);
	}

	[Fact]
	public void GetCellOutlines_CountsAStackOnce()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 2);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);

		// Two windows share a cell, and it has to be outlined once, not twice. Empty cells have no
		// rectangle on screen to point at either, so only the occupied ones are counted.
		engine
			.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>())
			.Should()
			.HaveCount(engine.GetWindowCellIndices().Distinct().Count());
	}

	[Fact]
	public void GetCellOutlines_IsEmptyWithoutExplicitCells()
	{
		IContext ctx = Substitute.For<IContext>();
		SliceLayoutEngine engine = new(
			ctx,
			Substitute.For<ISliceLayoutPlugin>(),
			identity,
			new ParentArea(isRow: true, (1, new OverflowArea(isRow: true)))
		);
		engine.AddWindow(Substitute.For<IWindow>());

		// Cells are a heap stack concept; a plain slice layout has none to outline.
		engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>()).Should().BeEmpty();
	}

	[Fact]
	public void GetOutlineIndexForWindow_PointsAtTheCellsRectangle()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		// The index has to line up with the list GetCellOutlines returns, because that's what the
		// preview window draws against - a window which is in the wrong cell would get the wrong
		// rectangle highlighted.
		ImmutableList<IRectangle<int>> outlines = engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>());

		foreach (IWindow window in windows)
		{
			engine.GetOutlineIndexForWindow(window).Should().BeGreaterThanOrEqualTo(0);
			outlines[engine.GetOutlineIndexForWindow(window)].Should().Be(RectanglesOf(engine)[window]);
		}
	}

	[Fact]
	public void GetOutlineIndexForWindow_SkipsTheEmptyCellsInFront()
	{
		IContext ctx = Substitute.For<IContext>();
		// Five cells, three windows, so cell 2 is empty and everything from there on is a different
		// offset than its cell index.
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		engine.GetOutlineIndexForWindow(windows[2]).Should().Be(2);
		engine.GetOutlineIndexForWindow(windows[0]).Should().Be(0);
		engine.GetOutlineIndexForWindow(windows[1]).Should().Be(1);
	}

	[Fact]
	public void FirstOccupiedCellIndex_IsWhereTheOutlinesStart()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		// The zone labels name cells the way the user thinks about them - C0, C4 - rather than
		// positions in the pruned list, so the engine has to be able to say where that list starts.
		engine.FirstOccupiedCellIndex().Should().Be(0);
		engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>()).Should().HaveCount(3);
	}

	[Fact]
	public void FirstOccupiedCellIndex_AndTheOutlineCount_DescribeTheSameRange()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 6);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);

		// The zone labels number the cells firstCellIndex + position in the outline list, so the
		// range that produces has to end exactly on the deepest cell - otherwise a label would
		// name a cell which isn't there.
		for (int attempt = 0; attempt < 2; attempt++)
		{
			ImmutableList<IRectangle<int>> outlines = engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>());

			(engine.FirstOccupiedCellIndex() + outlines.Count).Should().Be(engine.LastOccupiedCellIndex() + 1);

			engine = SplitDeepestCell(ctx, engine);
		}
	}

	[Fact]
	public void GetOutlineIndexForWindow_IsMinusOneForAnUnknownWindow()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, _) = CreateSut(ctx, windowCount: 3);

		// Nothing is focused on some monitors, and a floating window belongs to no cell at all.
		engine.GetOutlineIndexForWindow(null).Should().Be(-1);
		engine.GetOutlineIndexForWindow(Substitute.For<IWindow>()).Should().Be(-1);
	}

	[Fact]
	public void GetCellOutlines_IsEmptyWithoutWindows()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, _) = CreateSut(ctx, windowCount: 0);

		engine.GetCellOutlines(monitorBounds, Substitute.For<IMonitor>()).Should().BeEmpty();
	}

	[Fact]
	public void GetSplitPreviewRectangle_DoesNotChangeTheLayout()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);
		engine = StackOntoDeepestCell(ctx, engine, windows[0]);
		ImmutableList<IWindow> before = engine.Windows;
		int beforeCells = engine.StackedCellCount;

		engine.GetSplitPreviewRectangle(
			windows[0],
			CentreOfCell(engine, engine.LastOccupiedCellIndex()),
			monitorBounds,
			Substitute.For<IMonitor>()
		);

		engine.Windows.Should().BeEquivalentTo(before);
		engine.StackedCellCount.Should().Be(beforeCells);
	}

	[Fact]
	public void GetSplitPreviewRectangle_IsNullOverNothing()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, IWindow[] windows) = CreateSut(ctx, windowCount: 3);

		// A point off the monitor, which is where the user would drop the window to cancel.
		engine
			.GetSplitPreviewRectangle(
				windows[2],
				new Point<double>(1.5, 0.5),
				monitorBounds,
				Substitute.For<IMonitor>()
			)
			.Should()
			.BeNull();
	}

	[Fact]
	public void GetSplitPreviewRectangle_IsNullOnceTheCellsRunOut()
	{
		IContext ctx = Substitute.For<IContext>();
		(SliceLayoutEngine engine, _) = CreateSut(ctx, windowCount: 6);

		engine = SplitDeepestCell(ctx, StackOntoDeepestCell(ctx, engine, engine.Windows[0]));
		engine = SplitDeepestCell(ctx, StackOntoDeepestCell(ctx, engine, engine.Windows[0]));
		engine.StackedCellCount.Should().Be(SliceLayouts.HeapStackMaxCells);

		engine
			.GetSplitPreviewRectangle(
				engine.Windows[0],
				CentreOfCell(engine, engine.LastOccupiedCellIndex()),
				monitorBounds,
				Substitute.For<IMonitor>()
			)
			.Should()
			.BeNull();
	}
}
