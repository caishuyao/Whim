using System.Collections.Immutable;
using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests the drag behaviour of the heap stack layout: a plain drag moves the dragged window onto
/// the target cell's stack, holding Ctrl swaps the two cells' whole stacks instead, and either way
/// the cells are compacted so none of them is left with a hole.
/// </summary>
public class HeapStackDragTests
{
	private static readonly LayoutEngineIdentity identity = new();

	private static readonly IRectangle<int> monitorBounds = new Rectangle<int>(0, 0, 100, 100);

	/// <summary>
	/// Creates an engine and <paramref name="windowCount"/> windows.
	/// </summary>
	private static (SliceLayoutEngine Engine, ISliceLayoutPlugin Plugin, IWindow[] Windows) CreateSut(
		IContext ctx,
		int windowCount,
		bool ctrlDown
	)
	{
		ctx.NativeManager.IsKeyDown(Arg.Any<VIRTUAL_KEY>()).Returns(ctrlDown);

		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();

		SliceLayoutEngine engine = (SliceLayoutEngine)
			SliceLayouts.CreateHeapStackLayout(ctx, plugin, identity, SliceLayouts.HeapStackDefaultDepth);

		IWindow[] windows = Enumerable.Range(0, windowCount).Select(_ => Substitute.For<IWindow>()).ToArray();
		foreach (IWindow window in windows)
		{
			engine = (SliceLayoutEngine)engine.AddWindow(window);
		}

		return (engine, plugin, windows);
	}

	/// <summary>
	/// The cell each window sits in, in the order the windows were passed in.
	/// </summary>
	private static int[] CellOf(SliceLayoutEngine engine, params IWindow[] windows) =>
		windows.Select(w => engine.GetWindowCellIndices()[engine.Windows.IndexOf(w)]).ToArray();

	/// <summary>
	/// The windows of each cell, in cell order - which is the order a swap has to preserve.
	/// </summary>
	private static ImmutableList<IWindow>[] CellContents(SliceLayoutEngine engine, IWindow[] windows) =>
		[
			.. Enumerable
				.Range(0, SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth))
				.Select(cellIdx =>
					(ImmutableList<IWindow>)
						engine
							.Windows.Where(w => engine.GetWindowCellIndices()[engine.Windows.IndexOf(w)] == cellIdx)
							.ToImmutableList()
				),
		];

	/// <summary>
	/// A point in the middle of the cell at <paramref name="cellIndex"/>, in the 0-1 coordinates
	/// <see cref="ILayoutEngine.MoveWindowToPoint"/> takes.
	/// </summary>
	private static IPoint<double> CentreOfCell(IContext ctx, SliceLayoutEngine engine, int cellIndex)
	{
		ctx.Store.Pick(Pickers.PickPrimaryMonitor()).Returns(Substitute.For<IMonitor>());

		IWindowState[] states = engine.DoLayout(monitorBounds, Substitute.For<IMonitor>()).ToArray();
		IWindowState cellState = states.Single(s =>
			s.WindowSize == WindowSize.Normal
			&& engine.GetWindowCellIndices()[engine.Windows.IndexOf(s.Window)] == cellIndex
		);

		return new Point<double>(
			(cellState.Rectangle.X + (cellState.Rectangle.Width / 2)) / 100.0,
			(cellState.Rectangle.Y + (cellState.Rectangle.Height / 2)) / 100.0
		);
	}

	[Theory]
	[InlineAutoSubstituteData(new int[] { 0, 1, 1 })]
	[InlineAutoSubstituteData(new int[] { 0, 1, 0 })]
	[InlineAutoSubstituteData(new int[] { 1, 1, 0 })]
	public void CompactCells_PacksTheNonEmptyCellsToTheFront(int[] occupancy, IContext ctx)
	{
		// Given - a cell per occupancy flag.
		IWindow[] windows = Enumerable.Range(0, occupancy.Length).Select(_ => Substitute.For<IWindow>()).ToArray();
		ImmutableList<ImmutableList<IWindow>> cells =
		[
			.. occupancy.Select((occupied, idx) => occupied == 0 ? [] : ImmutableList.Create(windows[idx])),
		];

		// When
		ImmutableList<ImmutableList<IWindow>> compacted = SliceLayoutEngine.CompactCells(cells);

		// Then - the occupied cells keep their relative order and slide to the front, and the
		// trailing cells are emptied rather than dropped.
		ImmutableList<ImmutableList<IWindow>> expectedOccupied = [.. cells.Where(c => c.Count > 0)];
		for (int idx = 0; idx < cells.Count; idx++)
		{
			compacted[idx].Should().BeEquivalentTo(idx < expectedOccupied.Count ? expectedOccupied[idx] : []);
		}
	}

	[Theory, AutoSubstituteData]
	public void DragWithCtrl_SwapsTheTwoCellsWholeStacks(IContext ctx)
	{
		// Given - cell 0 holds the first window and the sixth overflowed into it.
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 6, ctrlDown: true);
		CellOf(engine, windows[0], windows[5]).Should().Equal(0, 0);
		CellOf(engine, windows[3]).Should().Equal(3);

		// When - the window in cell 0 is dragged onto cell 3.
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[0], CentreOfCell(ctx, engine, 3));

		// Then - the two windows of cell 0 went to cell 3, and cell 3's window came over.
		CellOf(dragged, windows[0], windows[5]).Should().Equal(3, 3);
		CellOf(dragged, windows[3]).Should().Equal(0);
	}

	[Theory, AutoSubstituteData]
	public void Drag_PushesTheWindowOntoTheTargetCell(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 6, ctrlDown: false);
		CellOf(engine, windows[0], windows[3]).Should().Equal(0, 3);

		// When
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[0], CentreOfCell(ctx, engine, 3));

		// Then - only the dragged window moved, and it landed on top of cell 3's stack.
		CellOf(dragged, windows[0]).Should().Equal(3);
		CellOf(dragged, windows[5]).Should().Equal(0);
		ImmutableList<IWindow>[] contents = CellContents(dragged, windows);
		contents[3].Should().Equal(windows[3], windows[0]);
	}

	/// <summary>
	/// A dragged window lands on top of the target cell's stack - the top is the last window of the
	/// cell, and the only one the user can see.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void Drag_LandsOnTopOfTheTargetCellsStack(IContext ctx)
	{
		// Given - seven windows, so cells 1 to 4 each have one and cell 0 has three.
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 7, ctrlDown: false);
		CellContents(engine, windows)[0].Should().Equal(windows[0], windows[5], windows[6]);

		// When - the topmost window of cell 0 is dragged onto cell 1.
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[6], CentreOfCell(ctx, engine, 1));

		// Then - it is the last window of cell 1, not the first.
		CellContents(dragged, windows)[1].Should().Equal(windows[1], windows[6]);
	}

	[Theory, AutoSubstituteData]
	public void Drag_CompactsTheHoleBehind(IContext ctx)
	{
		// Given - five windows, one per cell.
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 5, ctrlDown: false);

		// When - the window in cell 0 is dragged onto cell 4, leaving cell 0 empty.
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[0], CentreOfCell(ctx, engine, 4));

		// Then - the cells slide forward: what was in cells 1 to 4 moves up by one, and the
		// dragged window ends up on top of cell 3's new stack.",
		ImmutableList<IWindow>[] contents = CellContents(dragged, windows);
		contents[0].Should().Equal(windows[1]);
		contents[1].Should().Equal(windows[2]);
		contents[2].Should().Equal(windows[3]);
		contents[3].Should().Equal(windows[4], windows[0]);
		contents[4].Should().BeEmpty();
	}

	[Theory, AutoSubstituteData]
	public void Drag_LeavesNoGapInTheLayout(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 5, ctrlDown: false);

		// When
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[0], CentreOfCell(ctx, engine, 4));

		// Then - the cells still cover the whole screen. The area is summed over distinct
		// rectangles, because a plain drag can leave two windows sharing one cell's rectangle.
		dragged
			.DoLayout(monitorBounds, Substitute.For<IMonitor>())
			.Select(s => (s.Rectangle.X, s.Rectangle.Y, s.Rectangle.Width, s.Rectangle.Height))
			.Distinct()
			.Sum(r => r.Item3 * r.Item4)
			.Should()
			.Be(100 * 100);
	}

	[Theory, AutoSubstituteData]
	public void Drag_OntoItsOwnCellIsANoOp(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 5, ctrlDown: false);

		// When
		SliceLayoutEngine dragged = (SliceLayoutEngine)
			engine.MoveWindowToPoint(windows[2], CentreOfCell(ctx, engine, 2));

		// Then
		dragged.Should().BeSameAs(engine);
	}

	[Theory, AutoSubstituteData]
	public void Drag_OntoNothingIsANoOp(IContext ctx)
	{
		// Given - a point outside every cell.
		(SliceLayoutEngine engine, _, IWindow[] windows) = CreateSut(ctx, 5, ctrlDown: false);
		ctx.Store.Pick(Pickers.PickPrimaryMonitor()).Returns(Substitute.For<IMonitor>());

		// When
		SliceLayoutEngine dragged = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], new Point<double>(-1, -1));

		// Then
		dragged.Should().BeSameAs(engine);
	}

	/// <summary>
	/// The drag behaviour belongs to the cell layout only; the other slice layouts keep swapping
	/// windows by index.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void Drag_UsesIndexSemanticsForNonCellLayouts(IContext ctx, SliceLayoutPlugin plugin)
	{
		// Given
		SliceLayoutEngine engine = new(ctx, plugin, identity, SampleSliceLayouts.CreateNestedLayout());
		IWindow[] windows = Enumerable.Range(0, 2).Select(_ => Substitute.For<IWindow>()).ToArray();
		foreach (IWindow window in windows)
		{
			engine = (SliceLayoutEngine)engine.AddWindow(window);
		}

		ctx.Store.Pick(Pickers.PickPrimaryMonitor()).Returns(Substitute.For<IMonitor>());

		// When - Ctrl is held, but this layout has no cells to stack into.
		SliceLayoutEngine moved = (SliceLayoutEngine)engine.MoveWindowToPoint(windows[0], new Point<double>(0.9, 0.5));

		// Then - the index based behaviour still applies, so the window did move.
		moved.Should().NotBeSameAs(engine);
	}
}
