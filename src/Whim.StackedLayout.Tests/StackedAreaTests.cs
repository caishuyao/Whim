using FluentAssertions;
using Whim.SliceLayout;
using Xunit;

namespace Whim.StackedLayout.Tests;

public class StackedAreaTests
{
	[Fact]
	public void Create_DefaultValues()
	{
		// When
		StackedArea area = new();

		// Then
		area.MaxCapacity.Should().Be(1);
		area.IsRow.Should().BeFalse();
	}

	[Fact]
	public void Create_CustomValues()
	{
		// When
		StackedArea area = new(maxCapacity: 5, isRow: true);

		// Then
		area.MaxCapacity.Should().Be(5);
		area.IsRow.Should().BeTrue();
	}

	[Fact]
	public void Create_ZeroCapacity()
	{
		// When
		StackedArea area = new(maxCapacity: 0);

		// Then
		area.MaxCapacity.Should().Be(0);
	}

	[Fact]
	public void StartIndex_DefaultIsZero()
	{
		// When
		StackedArea area = new(maxCapacity: 3);

		// Then
		area.StartIndex.Should().Be(0);
	}
}
