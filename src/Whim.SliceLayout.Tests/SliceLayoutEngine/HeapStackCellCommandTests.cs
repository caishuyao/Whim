using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests the cell commands of the heap stack layout: cycling within a cell's stack, moving a window
/// into another cell, and swapping two cells' whole stacks.
/// </summary>
public class HeapStackCellCommandTests
{
	private static readonly LayoutEngineIdentity identity = new();

	/// <summary>
	/// Creates an engine, a plugin stub which answers with the real action names, and
	/// <paramref name="windowCount"/> windows.
	/// </summary>
	private static (SliceLayoutEngine Engine, ISliceLayoutPlugin Plugin, IWindow[] Windows) CreateSut(
		IContext ctx,
		int windowCount
	)
	{
		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();
		plugin.PromoteWindowActionName.Returns("promote");
		plugin.DemoteWindowActionName.Returns("demote");
		plugin.PromoteFocusActionName.Returns("promote_focus");
		plugin.DemoteFocusActionName.Returns("demote_focus");
		plugin.CycleWindowActionName.Returns("cycle");
		plugin.CycleWindowReverseActionName.Returns("cycle_reverse");
		plugin.MoveWindowToCellActionName.Returns("move_to_cell");
		plugin.SwapWindowWithCellActionName.Returns("swap_with_cell");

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
	/// The window on top of a cell's stack. Windows in a cell cover one another rather than being
	/// minimized, so the top of the stack is simply the last window of that cell.
	/// </summary>
	private static IWindow? StackTopOf(SliceLayoutEngine engine, int cellIndex)
	{
		int[] cellIndices = engine.GetWindowCellIndices();

		return engine
			.Windows.Select((window, idx) => (Window: window, Cell: cellIndices[idx]))
			.Where(x => x.Cell == cellIndex)
			.Select(x => x.Window)
			.LastOrDefault();
	}

	/// <summary>
	/// The total area of the distinct rectangles the layout produces. Windows which share a cell
	/// share a rectangle, so summing per window would count a stacked cell more than once.
	/// </summary>
	private static int DistinctCellArea(SliceLayoutEngine engine, Rectangle<int> area) =>
		engine
			.DoLayout(area, Substitute.For<IMonitor>())
			.Select(s => (s.Rectangle.X, s.Rectangle.Y, s.Rectangle.Width, s.Rectangle.Height))
			.Distinct()
			.Sum(r => r.Item3 * r.Item4);

	[Theory, AutoSubstituteData]
	public void Cycle_MovesToTheNextWindowInTheCell(IContext ctx)
	{
		// Given - cell 0 holds the first window, and the sixth overflowed into it.
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 6);
		CellOf(engine, windows[0], windows[5]).Should().Equal(0, 0);
		StackTopOf(engine, 0).Should().Be(windows[5]);

		// When
		SliceLayoutEngine cycled = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<IWindow>
				{
					Name = "cycle",
					Window = windows[5],
					Payload = windows[5],
				}
			);

		// Then - the window which was underneath comes up, and it gets focus.
		StackTopOf(cycled, 0).Should().Be(windows[0]);
		windows[0].Received(1).Focus();
	}

	[Theory, AutoSubstituteData]
	public void CycleReverse_MovesToThePreviousWindowInTheCell(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 6);

		// When - cycling backwards from the window underneath.
		SliceLayoutEngine cycled = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<IWindow>
				{
					Name = "cycle_reverse",
					Window = windows[0],
					Payload = windows[0],
				}
			);

		// Then
		StackTopOf(cycled, 0).Should().Be(windows[5]);
	}

	[Theory, AutoSubstituteData]
	public void Cycle_WrapsAroundTheCell(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 6);

		// When - the window underneath cycles forwards, which wraps back to the top.
		SliceLayoutEngine cycled = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<IWindow>
				{
					Name = "cycle",
					Window = windows[0],
					Payload = windows[0],
				}
			);

		// Then
		StackTopOf(cycled, 0).Should().Be(windows[5]);
	}

	[Theory, AutoSubstituteData]
	public void Cycle_DoesNothingWhenTheCellHoldsOneWindow(IContext ctx)
	{
		// Given - each of the first five windows has a cell to itself.
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 5);

		// When
		SliceLayoutEngine cycled = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<IWindow>
				{
					Name = "cycle",
					Window = windows[1],
					Payload = windows[1],
				}
			);

		// Then
		StackTopOf(cycled, 1).Should().Be(windows[1]);
		windows[1].DidNotReceive().Focus();
	}

	[Theory, AutoSubstituteData]
	public void MoveWindowToCell_PutsTheWindowOnTopOfTheTargetCell(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 5);

		// When
		SliceLayoutEngine moved = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "move_to_cell",
					Window = windows[0],
					Payload = 3,
				}
			);

		// Then - the window left cell 0 for cell 3, landing on top of the window which was there.
		CellOf(moved, windows[0], windows[3]).Should().Equal(3, 3);
		StackTopOf(moved, 3).Should().Be(windows[0]);

		// Cell 0 is now empty, so the layout gives its space back to its siblings rather than
		// leaving a hole - the four remaining cells share the whole screen. The area is summed over
		// distinct rectangles, because the windows of a cell share one and would be counted twice.
		StackTopOf(moved, 0).Should().BeNull();
		DistinctCellArea(moved, new Rectangle<int>(0, 0, 100, 100)).Should().Be(100 * 100);
	}

	[Theory, AutoSubstituteData]
	public void MoveWindowToCell_IntoTheSameCellIsANoOp(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 5);

		// When
		SliceLayoutEngine moved = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "move_to_cell",
					Window = windows[0],
					Payload = 0,
				}
			);

		// Then
		moved.Should().BeSameAs(engine);
	}

	[Theory, AutoSubstituteData]
	public void MoveWindowToCell_OutOfRangeIsIgnored(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 5);

		// When
		SliceLayoutEngine moved = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "move_to_cell",
					Window = windows[0],
					Payload = 99,
				}
			);

		// Then
		moved.Should().BeSameAs(engine);
	}

	[Theory, AutoSubstituteData]
	public void SwapWindowWithCell_ExchangesBothWholeStacks(IContext ctx)
	{
		// Given - cell 0 holds the first window and the sixth; cell 3 holds the fourth window.
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 6);
		CellOf(engine, windows[0], windows[5], windows[3]).Should().Equal(0, 0, 3);

		// When
		SliceLayoutEngine swapped = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "swap_with_cell",
					Window = windows[0],
					Payload = 3,
				}
			);

		// Then - the two windows which were in cell 0 are now in cell 3, and vice versa.
		CellOf(swapped, windows[0], windows[5], windows[3]).Should().Equal(3, 3, 0);
		StackTopOf(swapped, 3).Should().Be(windows[5]);
		StackTopOf(swapped, 0).Should().Be(windows[3]);
	}

	[Theory, AutoSubstituteData]
	public void SwapWindowWithCell_WithTheSameCellIsANoOp(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 5);

		// When
		SliceLayoutEngine swapped = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "swap_with_cell",
					Window = windows[2],
					Payload = 2,
				}
			);

		// Then
		swapped.Should().BeSameAs(engine);
	}

	/// <summary>
	/// Promoting a window in a cell based layout cycles within its cell, rather than jumping to the
	/// neighbouring slice the way the index based layouts do.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void Promote_CyclesWithinTheCell(IContext ctx)
	{
		// Given
		(SliceLayoutEngine engine, ISliceLayoutPlugin _, IWindow[] windows) = CreateSut(ctx, 6);

		// When
		SliceLayoutEngine promoted = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<IWindow>
				{
					Name = "promote",
					Window = windows[5],
					Payload = windows[5],
				}
			);

		// Then - the window came from cell 0, and did not move out to another cell.
		CellOf(promoted, windows[0], windows[5]).Should().Equal(0, 0);
		StackTopOf(promoted, 0).Should().Be(windows[0]);
	}

	/// <summary>
	/// The cell commands don't apply to layouts which don't manage their cells.
	/// </summary>
	[Theory, AutoSubstituteData]
	public void CellCommands_AreIgnoredByNonCellLayouts(IContext ctx, SliceLayoutPlugin plugin)
	{
		// Given
		SliceLayoutEngine engine = new(ctx, plugin, identity, SampleSliceLayouts.CreateNestedLayout());
		engine = (SliceLayoutEngine)engine.AddWindow(Substitute.For<IWindow>());

		// When
		SliceLayoutEngine moved = (SliceLayoutEngine)
			engine.PerformCustomAction(
				new LayoutEngineCustomAction<int>
				{
					Name = "move_to_cell",
					Window = engine.Windows[0],
					Payload = 2,
				}
			);

		// Then
		moved.Should().BeSameAs(engine);
	}
}
