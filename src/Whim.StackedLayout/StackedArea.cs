using Whim.SliceLayout;

namespace Whim.StackedLayout;

/// <summary>
/// Represents an area that can hold multiple ordered windows in a stack.
/// Each cell represents one slice of the layout with an ordered list of windows.
/// The last window in the stack is the visible one.
/// </summary>
public record StackedArea : BaseSliceArea
{
	/// <summary>
	/// Maximum number of windows this area can hold. This must be a non-negative integer.
	/// </summary>
	public int MaxCapacity { get; }

	/// <summary>
	/// Creates a new <see cref="StackedArea"/> with the given maximum capacity.
	/// </summary>
	/// <param name="maxCapacity"></param>
	/// <param name="isRow"></param>
	public StackedArea(int maxCapacity = 1, bool isRow = false)
	{
		MaxCapacity = maxCapacity;
		IsRow = isRow;
	}
}
