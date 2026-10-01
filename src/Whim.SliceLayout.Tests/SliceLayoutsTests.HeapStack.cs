using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Whim.SliceLayout.Tests;

public class SliceLayoutsHeapStackTests
{
	/// <summary>
	/// Walks the area tree and returns every <see cref="StackedArea"/> in
	/// <see cref="SliceArea.Order"/> sequence.
	/// </summary>
	private static List<StackedArea> GetStackedAreas(IArea area)
	{
		List<StackedArea> areas = [];

		if (area is StackedArea stackedArea)
		{
			areas.Add(stackedArea);
		}
		else if (area is ParentArea parentArea)
		{
			foreach (IArea child in parentArea.Children)
			{
				areas.AddRange(GetStackedAreas(child));
			}
		}

		areas.Sort((a, b) => a.Order.CompareTo(b.Order));
		return areas;
	}

	[Theory]
	[InlineData(1u)]
	[InlineData(2u)]
	[InlineData(3u)]
	[InlineData(4u)]
	[InlineData(5u)]
	[InlineData(6u)]
	public void CreateHeapStackLayout_HasExpectedCellCount(uint maxDepth)
	{
		// Given
		IContext ctx = Substitute.For<IContext>();
		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();
		LayoutEngineIdentity identity = new();

		// When
		SliceLayoutEngine sut = (SliceLayoutEngine)SliceLayouts.CreateHeapStackLayout(ctx, plugin, identity, maxDepth);

		// Then
		sut.Name.Should().Be("Heap stack");
		GetStackedAreas(sut.RootArea).Should().HaveCount(SliceLayouts.GetHeapStackCellCount(maxDepth));
	}

	[Theory]
	[InlineData(1u)]
	[InlineData(2u)]
	[InlineData(3u)]
	public void CreateHeapStackArea_CellsAreOrderedSequentially(uint maxDepth)
	{
		// Given
		IContext ctx = Substitute.For<IContext>();
		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();
		LayoutEngineIdentity identity = new();

		// When
		SliceLayoutEngine sut = (SliceLayoutEngine)SliceLayouts.CreateHeapStackLayout(ctx, plugin, identity, maxDepth);

		// Then
		List<StackedArea> areas = GetStackedAreas(sut.RootArea);
		for (int idx = 0; idx < areas.Count; idx++)
		{
			areas[idx].Order.Should().Be(idx);
		}
	}

	[Theory]
	[InlineData(1u, 3)]
	[InlineData(2u, 5)]
	[InlineData(3u, 7)]
	[InlineData(6u, 13)]
	public void GetHeapStackCellCount_ReturnsTwoCellsPerLevelPlusOne(uint maxDepth, int expected)
	{
		SliceLayouts.GetHeapStackCellCount(maxDepth).Should().Be(expected);
	}

	[Theory]
	[InlineData(0u, 1u)]
	[InlineData(1u, 1u)]
	[InlineData(7u, SliceLayouts.HeapStackMaxDepth)]
	[InlineData(uint.MaxValue, SliceLayouts.HeapStackMaxDepth)]
	public void CreateHeapStackArea_ClampsDepth(uint requested, uint expectedDepth)
	{
		SliceLayouts
			.CreateHeapStackArea(requested)
			.Should()
			.BeEquivalentTo(SliceLayouts.CreateHeapStackArea(expectedDepth));
	}

	[Fact]
	public void CreateHeapStackArea_TopLevelSplitsThreeFifthsToTwoFifths()
	{
		// Given
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(SliceLayouts.HeapStackDefaultDepth);

		// Then - the root splits horizontally, with the cell taking up three fifths.
		rootArea.IsRow.Should().BeTrue();
		rootArea.Children.Should().HaveCount(2);
		rootArea.Weights[0].Should().Be(3.0 / 5.0);
		rootArea.Weights[1].Should().Be(2.0 / 5.0);

		// The left child is cell 0, and the right child is a column.
		StackedArea cell0 = rootArea.Children[0].Should().BeOfType<StackedArea>().Subject;
		cell0.Order.Should().Be(0);

		ParentArea rightColumn = rootArea.Children[1].Should().BeOfType<ParentArea>().Subject;
		rightColumn.IsRow.Should().BeFalse();
		rightColumn.Weights.Should().Equal(0.5, 0.5);
	}

	[Fact]
	public void CreateHeapStackArea_RightColumnTopIsNextCellAndBottomIsDeeperLevel()
	{
		// Given
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(SliceLayouts.HeapStackDefaultDepth);

		// When
		ParentArea rightColumn = (ParentArea)rootArea.Children[1];
		StackedArea topCell = rightColumn.Children[0].Should().BeOfType<StackedArea>().Subject;
		IArea deeperLevel = rightColumn.Children[1];

		// Then - the top half of the right column is cell 1.
		topCell.Order.Should().Be(1);

		// The bottom half is the next level down, which starts again with cell 2.
		ParentArea nextLevel = deeperLevel.Should().BeOfType<ParentArea>().Subject;
		StackedArea nextLevelCell = nextLevel.Children[0].Should().BeOfType<StackedArea>().Subject;
		nextLevelCell.Order.Should().Be(2);
	}

	[Fact]
	public void CreateHeapStackArea_DeepestLevelIsASingleCell()
	{
		// Given
		uint depth = SliceLayouts.HeapStackDefaultDepth;

		// When
		ParentArea rootArea = SliceLayouts.CreateHeapStackArea(depth);

		// Then - the deepest cell is 2 * depth.
		List<StackedArea> areas = GetStackedAreas(rootArea);
		StackedArea deepest = areas[^1];
		deepest.Order.Should().Be((int)(2 * depth));
	}
}
