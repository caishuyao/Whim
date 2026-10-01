using System.Collections.Immutable;
using FluentAssertions;
using Xunit;

namespace Whim.SliceLayout.Tests;

/// <summary>
/// Tests the geometry of the heap stack layout, by giving every cell exactly one window and
/// checking the rectangles which <see cref="AreaHelpers.DoParentLayout"/> produces.
/// <br />
/// The layout rule: each region splits into a cell taking the left three fifths, and a right two
/// fifths column which is split top and bottom between the next cell and the level below it. Empty
/// cells are pruned and their space is given back to their siblings, so e.g. with two windows the
/// right two fifths is not split at all - it goes to the second cell in full.
/// </summary>
public class HeapStackGeometryTests
{
	/// <summary>
	/// Lays out the heap stack area with <paramref name="occupiedCells"/> windows, one per cell, and
	/// returns the rectangle of each cell which ended up on screen.
	/// </summary>
	private static Dictionary<int, Rectangle<int>> Layout(uint maxDepth, int occupiedCells)
	{
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(maxDepth);

		// One window for each of the first `occupiedCells` cells, and no windows for the rest. The
		// engine sets StackedArea.CellSize in a later step; here we describe which cells are occupied.
		int cellCount = SliceLayouts.GetHeapStackCellCount(maxDepth);
		ImmutableList<int> cellSizes = [.. Enumerable.Range(0, cellCount).Select(i => i < occupiedCells ? 1 : 0)];

		(ParentArea startIndexRoot, _) = rootArea.SetStartIndexes(cellSizes);

		// Prune drops the empty cells and gives their space back to their siblings, which is what
		// makes e.g. two windows split three fifths to two fifths rather than leaving a gap.
		ParentArea prunedRoot = startIndexRoot.Prune(occupiedCells);

		SliceRectangleItem[] items = new SliceRectangleItem[occupiedCells];
		prunedRoot.DoParentLayout(new Rectangle<int>(0, 0, 100, 100), items);

		Dictionary<int, Rectangle<int>> rectangles = [];
		for (int idx = 0; idx < items.Length; idx++)
		{
			rectangles[idx] = items[idx].Rectangle;
		}

		return rectangles;
	}

	[Fact]
	public void OneWindow_TakesUpTheWholeScreen()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, 1);

		rectangles.Should().HaveCount(1);
		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 100, 100));
	}

	[Fact]
	public void TwoWindows_SplitThreeFifthsToTwoFifths()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, 2);

		// 60 and 40 exactly, because DoParentLayout rounds with Convert.ToInt32 and both
		// Convert.ToInt32(100 * 3/5) and Convert.ToInt32(100 * 2/5) are whole numbers.
		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 60, 100));
		rectangles[1].Should().Be(new Rectangle<int>(60, 0, 40, 100));
	}

	[Fact]
	public void ThreeWindows_SplitRightColumnTopAndBottom()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, 3);

		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 60, 100));
		rectangles[1].Should().Be(new Rectangle<int>(60, 0, 40, 50));
		rectangles[2].Should().Be(new Rectangle<int>(60, 50, 40, 50));
	}

	[Fact]
	public void FourWindows_SplitTheBottomRightCell()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, 4);

		// Cells 0 and 1 are unchanged from the three window case.
		rectangles[0].Should().Be(new Rectangle<int>(0, 0, 60, 100));
		rectangles[1].Should().Be(new Rectangle<int>(60, 0, 40, 50));

		// The third cell takes up three fifths of the bottom right region, and the right two fifths of
		// it goes to the fourth cell in full.
		rectangles[2].Should().Be(new Rectangle<int>(60, 50, 24, 50));
		rectangles[3].Should().Be(new Rectangle<int>(84, 50, 16, 50));
	}

	[Fact]
	public void FiveWindows_FillEveryDefaultCell()
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, 5);

		rectangles.Should().HaveCount(5);
		rectangles.Keys.Should().Equal(0, 1, 2, 3, 4);
		rectangles[4].Should().Be(new Rectangle<int>(84, 75, 16, 25));
	}

	/// <summary>
	/// The default depth is two, so a fifth window is already enough to fill every cell.
	/// </summary>
	[Fact]
	public void DefaultDepthIsTwo()
	{
		SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth).Should().Be(5);
	}

	/// <summary>
	/// Whichever cells are occupied, the cells must stay within the screen, and the unused space must
	/// be a rounding artefact rather than a gap left behind by an unpruned cell.
	/// </summary>
	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	[InlineData(5)]
	public void LayoutsStayWithinTheScreen(int occupiedCells)
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, occupiedCells);

		// No cell may fall outside the screen, which is what a cell left unpruned would look like.
		foreach (Rectangle<int> rectangle in rectangles.Values)
		{
			rectangle.X.Should().BeGreaterThanOrEqualTo(0);
			rectangle.Y.Should().BeGreaterThanOrEqualTo(0);
			(rectangle.X + rectangle.Width).Should().BeLessThanOrEqualTo(100);
			(rectangle.Y + rectangle.Height).Should().BeLessThanOrEqualTo(100);
		}
	}

	/// <summary>
	/// The three fifths / two fifths split divides a 100 pixel wide screen exactly, so the cells cover
	/// every pixel of the screen no matter how the deep cells are nested. This also means the layout
	/// has no rounding gap to compensate for.
	/// </summary>
	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	[InlineData(5)]
	public void EveryLayoutCoversEveryPixel(int occupiedCells)
	{
		Dictionary<int, Rectangle<int>> rectangles = Layout(SliceLayouts.HeapStackDefaultDepth, occupiedCells);

		rectangles.Values.Sum(r => r.Width * r.Height).Should().Be(100 * 100);
	}

	/// <summary>
	/// A cell which holds no windows is pruned, and the cells after it keep their own order - the
	/// geometry must not depend on which cells happen to be empty.
	/// </summary>
	[Fact]
	public void StackingWindowsInOneCellDoesNotChangeTheGeometry()
	{
		// Two windows in the first cell, and one in the second: the layout should look the same as
		// three cells' worth of windows, because the geometry only cares which cells are non-empty.
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(SliceLayouts.HeapStackDefaultDepth);
		(ParentArea startIndexRoot, _) = rootArea.SetStartIndexes([2, 1, 0, 0, 0]);
		ParentArea prunedRoot = startIndexRoot.Prune(3);

		SliceRectangleItem[] items = new SliceRectangleItem[3];
		prunedRoot.DoParentLayout(new Rectangle<int>(0, 0, 100, 100), items);

		// The first two windows share cell 0's rectangle, and the third is in cell 1.
		items[0].Rectangle.Should().Be(new Rectangle<int>(0, 0, 60, 100));
		items[1].Rectangle.Should().Be(new Rectangle<int>(0, 0, 60, 100));
		items[2].Rectangle.Should().Be(new Rectangle<int>(60, 0, 40, 100));
	}
}
