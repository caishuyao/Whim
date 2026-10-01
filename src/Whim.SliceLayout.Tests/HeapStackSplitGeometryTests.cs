using System.Collections.Immutable;
using FluentAssertions;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests <see cref="SliceLayouts.SplitCellArea"/> - the geometry behind holding Shift while
/// dragging a window out of a cell of its own.
/// <br />
/// The rule: the cell is cut into two equal halves top and bottom, the new cell takes the lower
/// half, and it is ordered directly after the cell it was cut from, so every cell below it moves
/// down one place. The cut is always vertical, matching the way the right hand side of every heap
/// stack level is already divided.
/// </summary>
public class HeapStackSplitGeometryTests
{
	/// <summary>
	/// The area tree for a depth two heap stack, with <paramref name="splitCell"/> cut in half when
	/// it isn't <see langword="null"/>.
	/// </summary>
	private static ParentArea CreateTree(int? splitCell)
	{
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(SliceLayouts.HeapStackDefaultDepth);

		return splitCell is int cellIndex ? SliceLayouts.SplitCellArea(rootArea, cellIndex) : rootArea;
	}

	/// <summary>
	/// The number of cells in <paramref name="tree"/>.
	/// </summary>
	private static int CellCount(ParentArea tree)
	{
		int count = 0;
		Stack<IArea> areas = new([tree]);

		while (areas.Count > 0)
		{
			IArea area = areas.Pop();
			if (area is ParentArea parentArea)
			{
				foreach (IArea child in parentArea.Children)
				{
					areas.Push(child);
				}
			}
			else if (area is SliceArea)
			{
				count++;
			}
		}

		return count;
	}

	/// <summary>
	/// The <see cref="SliceArea.Order"/> of every cell in <paramref name="tree"/>, in tree order.
	/// </summary>
	private static List<int> Orders(ParentArea tree)
	{
		List<int> orders = [];
		Stack<IArea> areas = new([tree]);

		while (areas.Count > 0)
		{
			IArea area = areas.Pop();
			if (area is ParentArea parentArea)
			{
				// Push in reverse so the stack hands them back left to right, top to bottom.
				for (int idx = parentArea.Children.Count - 1; idx >= 0; idx--)
				{
					areas.Push(parentArea.Children[idx]);
				}
			}
			else if (area is SliceArea sliceArea)
			{
				orders.Add(sliceArea.Order);
			}
		}

		return orders;
	}

	/// <summary>
	/// Lays out the tree with <paramref name="windowCount"/> windows, one per cell, filling the
	/// cells in order, and returns the rectangle of each cell which ended up on screen.
	/// </summary>
	/// <remarks>
	/// The cell count comes from the tree rather than from the caller, so a split doesn't leave the
	/// test describing a layout with the wrong number of cells.
	/// </remarks>
	private static Dictionary<int, Rectangle<int>> Layout(
		IRectangle<int> screen,
		int windowCount,
		int? splitCell = null
	)
	{
		ParentArea rootArea = CreateTree(splitCell);

		ImmutableList<int> cellSizes =
		[
			.. Enumerable.Range(0, CellCount(rootArea)).Select(i => i < windowCount ? 1 : 0),
		];

		(ParentArea startIndexRoot, _) = rootArea.SetStartIndexes(cellSizes);
		ParentArea prunedRoot = startIndexRoot.Prune(windowCount);

		SliceRectangleItem[] items = new SliceRectangleItem[windowCount];
		prunedRoot.DoParentLayout(screen, items);

		Dictionary<int, Rectangle<int>> rectangles = [];
		for (int idx = 0; idx < items.Length; idx++)
		{
			rectangles[idx] = items[idx].Rectangle;
		}

		return rectangles;
	}

	/// <summary>
	/// A grid small enough that the fractions divide exactly.
	/// </summary>
	private static readonly IRectangle<int> square = new Rectangle<int>(0, 0, 100, 100);

	/// <summary>
	/// A 16 by 9 screen, wider than the first cell is tall - the case which used to be cut left and
	/// right and now has to be cut top and bottom like every other cell.
	/// </summary>
	private static readonly IRectangle<int> wide = new Rectangle<int>(0, 0, 1600, 900);

	[Fact]
	public void SplittingACell_AddsExactlyOneCell()
	{
		ParentArea tree = CreateTree(0);

		CellCount(tree).Should().Be(SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth) + 1);
	}

	[Fact]
	public void SplittingACell_OrdersTheNewCellDirectlyAfterIt()
	{
		Orders(CreateTree(1)).Should().Equal(0, 1, 2, 3, 4, 5);
		Orders(CreateTree(3)).Should().Equal(0, 1, 2, 3, 4, 5);
	}

	[Fact]
	public void SplittingTheLastCell_AppendsTheNewOneAtTheEnd()
	{
		Orders(CreateTree(4)).Should().Equal(0, 1, 2, 3, 4, 5);
	}

	[Fact]
	public void AnUnsplitLayout_KeepsItsOriginalNumbering()
	{
		// The renumbering has to be a no-op for a layout nobody has split, otherwise every existing
		// cell index would quietly mean a different cell.
		Orders(CreateTree(null)).Should().Equal(0, 1, 2, 3, 4);
	}

	[Fact]
	public void SplittingACellWhichIsntThere_LeavesTheTreeAlone()
	{
		ParentArea original = CreateTree(null);

		SliceLayouts.SplitCellArea(original, 99).Should().BeSameAs(original);
	}

	[Fact]
	public void AWideCell_IsStillCutTopAndBottom()
	{
		// The first cell takes three fifths of a 16 by 9 screen, so it is much wider than it is
		// tall - and it is still halved top and bottom, like the right hand column of every level.
		Dictionary<int, Rectangle<int>> rectangles = Layout(wide, windowCount: 3, splitCell: 0);

		rectangles.Should().HaveCount(3);
		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 960, 450));
		rectangles[1].Should().Be(new Rectangle<int>(0, 450, 960, 450));
	}

	[Fact]
	public void ATallCell_IsCutTopAndBottom()
	{
		// The third cell takes a quarter of the width but half the height. Four windows fill the
		// first four cells, so the new cell from the split is the fourth. The cells below the split
		// are empty, so pruning hands their space back and the split cell ends up spanning the whole
		// lower right region.
		Dictionary<int, Rectangle<int>> rectangles = Layout(square, windowCount: 4, splitCell: 2);

		rectangles.Should().HaveCount(4);
		rectangles[2].Should().Be(new Rectangle<int>(60, 50, 40, 25));
		rectangles[3].Should().Be(new Rectangle<int>(60, 75, 40, 25));
	}

	[Fact]
	public void SplittingTheDeepestCell_KeepsTheThreeFifthsSpine()
	{
		// The whole point of only splitting the deepest cell: the new cell continues the existing
		// 3:2 spine rather than cutting across it. Splitting the last of five cells and filling all
		// six leaves the original five rectangles untouched, bar the deepest one being halved.
		Dictionary<int, Rectangle<int>> before = Layout(square, windowCount: 5);
		Dictionary<int, Rectangle<int>> after = Layout(square, windowCount: 6, splitCell: 4);

		after.Should().HaveCount(6);
		after[0].Should().Be(before[0]);
		after[1].Should().Be(before[1]);
		after[2].Should().Be(before[2]);
		after[3].Should().Be(before[3]);

		// The deepest cell was 16 x 25, and is now two 16 x 12 halves. The odd height doesn't divide
		// evenly on this 100 pixel grid, so the last row goes unused - on a real screen the deepest
		// cell is an even number of pixels tall and the halves meet exactly.
		after[4].Should().Be(new Rectangle<int>(84, 75, 16, 12));
		after[5].Should().Be(new Rectangle<int>(84, 87, 16, 12));
	}

	[Fact]
	public void SplittingACell_LeavesItsSiblingsAlone()
	{
		// The second cell keeps the whole right hand column, both before and after the split. The
		// split pushes it down a cell, from index 1 to index 2.
		Dictionary<int, Rectangle<int>> before = Layout(square, windowCount: 2);
		Dictionary<int, Rectangle<int>> after = Layout(square, windowCount: 3, splitCell: 0);

		before[1].Should().Be(new Rectangle<int>(60, 0, 40, 100));
		after[2].Should().Be(before[1]);
	}

	[Fact]
	public void TheSplitHalves_StillAddUpToTheWholeScreen()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(square, windowCount: 3, splitCell: 1);

		rectangles.Sum(r => r.Value.Width * r.Value.Height).Should().Be(100 * 100);
	}

	[Fact]
	public void AnEmptyHalf_CollapsesBackIntoItsSibling()
	{
		// The new cell is empty, so pruning gives its half straight back to the cell it was cut from
		// rather than leaving a hole on the screen. With a single window left the whole screen goes
		// to it.
		Dictionary<int, Rectangle<int>> rectangles = Layout(square, windowCount: 1, splitCell: 0);

		rectangles.Should().HaveCount(1);
		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 100, 100));
	}

	[Fact]
	public void SplittingTwice_AddsTwoCells()
	{
		ParentArea once = SliceLayouts.SplitCellArea(CreateTree(null), 1);
		ParentArea twice = SliceLayouts.SplitCellArea(once, 0);

		CellCount(twice).Should().Be(SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth) + 2);
		Orders(twice).Should().Equal(0, 1, 2, 3, 4, 5, 6);
	}
}
