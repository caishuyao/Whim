using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Whim.SliceLayout;

internal static class AreaHelpers
{
	/// <summary>
	/// Prune the tree of empty areas.
	/// </summary>
	/// <param name="area"></param>
	/// <param name="windowCount"></param>
	/// <returns></returns>
	public static ParentArea Prune(this ParentArea area, int windowCount)
	{
		ImmutableList<IArea>.Builder childrenBuilder = ImmutableList.CreateBuilder<IArea>();
		ImmutableList<double>.Builder weightsBuilder = ImmutableList.CreateBuilder<double>();

		double ignoredWeight = 0;
		bool foundOverflowArea = false;
		for (int i = 0; i < area.Children.Count; i++)
		{
			IArea child = area.Children[i];
			if (child is ParentArea parentArea)
			{
				// Prune the child area. If the child tree has changed, then rebuild the tree.
				ParentArea prunedParentArea = parentArea.Prune(windowCount);
				if (prunedParentArea.Children.Count == 0)
				{
					ignoredWeight += area.Weights[i];
					continue;
				}

				child = prunedParentArea;
			}
			else if (child is OverflowArea overflowArea)
			{
				if (foundOverflowArea)
				{
					Logger.Error($"Found multiple overflow areas, ignoring");
					ignoredWeight += area.Weights[i];
					continue;
				}

				foundOverflowArea = true;
				if (overflowArea.StartIndex >= windowCount)
				{
					ignoredWeight += area.Weights[i];
					continue;
				}
			}
			else if (child is SliceArea sliceArea)
			{
				bool isPruned;

				if (sliceArea is StackedArea stackedArea && stackedArea.CellSize is int cellSize)
				{
					// The engine tracks this cell's contents explicitly, so the cell is empty if
					// and only if the engine says so.
					isPruned = cellSize == 0;
				}
				else
				{
					// A StackedArea with MaxChildren == 0 is an overflow-style cell, so it is only
					// pruned when no windows can fall in its range.
					bool isOverflowStackedArea = sliceArea is StackedArea && sliceArea.MaxChildren == 0;

					isPruned =
						sliceArea.StartIndex >= windowCount || (sliceArea.MaxChildren == 0 && !isOverflowStackedArea);
				}

				if (isPruned)
				{
					ignoredWeight += area.Weights[i];
					continue;
				}
			}

			childrenBuilder.Add(child);
			weightsBuilder.Add(area.Weights[i]);
		}

		// Redistribute the weight of the ignored children to the remaining children.
		if (ignoredWeight > 0)
		{
			double redistributedWeight = ignoredWeight / childrenBuilder.Count;
			for (int i = 0; i < weightsBuilder.Count; i++)
			{
				weightsBuilder[i] += redistributedWeight;
			}
		}

		return new ParentArea(area.IsRow, weightsBuilder.ToImmutable(), childrenBuilder.ToImmutable());
	}

	/// <summary>
	/// Set the start indexes of the areas. If there is no <see cref="OverflowArea"/>, then the last
	/// <see cref="SliceArea"/> is replaced with an <see cref="OverflowArea"/>.
	/// </summary>
	/// <param name="rootArea"></param>
	/// <returns>
	/// The <see cref="ParentArea"/> root area to use, and the areas which directly contain windows, in order.
	/// </returns>
	public static (ParentArea RootArea, BaseSliceArea[] OrderedSliceAreas) SetStartIndexes(
		this ParentArea rootArea,
		ImmutableList<int>? stackedCellSizes = null
	)
	{
		if (rootArea.Children.Count == 0)
		{
			Logger.Error($"No children found, creating single overflow area");
			return SingleOverflowArea();
		}

		(List<SliceArea> sliceAreas, OverflowArea? overflowArea) = GetAreasSorted(rootArea);

		// Set the start indexes.
		int currIdx = 0;
		int stackedIdx = 0;
		foreach (SliceArea sliceArea in sliceAreas)
		{
			sliceArea.StartIndex = currIdx;

			if (sliceArea is StackedArea stackedArea)
			{
				if (stackedCellSizes is not null && stackedIdx < stackedCellSizes.Count)
				{
					stackedArea.CellSize = stackedCellSizes[stackedIdx];
				}
				else
				{
					// Areas are shared between layout engine instances, so make sure a cell size left
					// over from a previous layout engine doesn't leak into this one.
					stackedArea.CellSize = null;
				}

				stackedIdx++;
				currIdx += stackedArea.CellSize ?? stackedArea.MaxChildren;
				continue;
			}

			currIdx += sliceArea.MaxChildren;
		}

		if (overflowArea is null && sliceAreas.Count > 0)
		{
			SliceArea lastSliceArea = sliceAreas[^1];

			if (lastSliceArea is StackedArea)
			{
				// Layouts which manage their cells explicitly (e.g. the heap stack layout) have no
				// overflow area - the trailing stacked cell holds the remaining windows instead.
				Logger.Debug($"No overflow area found, using the trailing StackedArea instead");
			}
			else
			{
				// Replace the last slice area with an overflow area.
				Logger.Error($"No overflow area found, replacing last slice area with overflow area");

				overflowArea = new(isRow: lastSliceArea.IsRow);
				rootArea = RebuildTree(rootArea, lastSliceArea, overflowArea);
				sliceAreas.RemoveAt(sliceAreas.Count - 1);
			}
		}
		else if (overflowArea is null)
		{
			Logger.Error($"No overflow area or slice area found, creating single overflow area");
			return SingleOverflowArea();
		}

		// If there are multiple slice areas, then the overflow area should start after the last slice area.
		if (overflowArea is not null && sliceAreas.Count > 0)
		{
			SliceArea lastSlice = sliceAreas[^1];
			overflowArea.StartIndex =
				lastSlice.StartIndex
				+ (
					lastSlice is StackedArea trailingStack
						? trailingStack.CellSize ?? trailingStack.MaxChildren
						: lastSlice.MaxChildren
				);
		}

		// Create an array of the slice areas, and add the overflow area to the end.
		BaseSliceArea[] windowAreas = new BaseSliceArea[sliceAreas.Count + (overflowArea is null ? 0 : 1)];
		for (int i = 0; i < sliceAreas.Count; i++)
		{
			windowAreas[i] = sliceAreas[i];
		}

		if (overflowArea is not null)
		{
			windowAreas[^1] = overflowArea;
		}

		return (rootArea, windowAreas);
	}

	private static (ParentArea Parent, BaseSliceArea[] OrderedSliceAreas) SingleOverflowArea()
	{
		OverflowArea overflowArea = new(isRow: true);
		ParentArea parentArea = new(isRow: true, (1.0, overflowArea));
		return (parentArea, new BaseSliceArea[] { overflowArea });
	}

	/// <summary>
	/// Get the areas sorted by order, and the overflow area if it exists. We take the last overflow
	/// area if there are multiple.
	/// </summary>
	/// <param name="rootArea"></param>
	/// <returns></returns>
	private static (List<SliceArea> SliceAreas, OverflowArea? OverflowArea) GetAreasSorted(ParentArea rootArea)
	{
		// Iterate through the tree and add the areas to the list, using DFS.
		List<SliceArea> sliceAreas = [];
		OverflowArea? overflowArea = null;
		List<IArea> areas = [rootArea];

		while (areas.Count > 0)
		{
			IArea currArea = areas[^1];
			areas.RemoveAt(areas.Count - 1);

			if (currArea is ParentArea parentArea)
			{
				for (int i = 0; i < parentArea.Children.Count; i++)
				{
					areas.Add(parentArea.Children[i]);
				}
			}
			else if (currArea is SliceArea sliceArea)
			{
				sliceAreas.Add(sliceArea);
			}
			else if (currArea is OverflowArea currOverflowArea)
			{
				overflowArea = currOverflowArea;
			}
		}

		// Sort the areas by order.
		sliceAreas.Sort((a, b) => a.Order.CompareTo(b.Order));

		return (sliceAreas, overflowArea);
	}

	/// <summary>
	/// Use recursive DFS to find the parent area which contains the child area, then replace the
	/// child area with the new child area.
	/// </summary>
	/// <param name="rootArea"></param>
	/// <param name="oldChild"></param>
	/// <param name="newChild"></param>
	/// <returns></returns>
	private static ParentArea RebuildTree(ParentArea rootArea, IArea oldChild, IArea newChild)
	{
		foreach (IArea child in rootArea.Children)
		{
			if (child == oldChild)
			{
				return ReplaceNode(rootArea, oldChild, newChild);
			}
			else if (child is ParentArea parentArea)
			{
				ParentArea newParentArea = RebuildTree(parentArea, oldChild, newChild);
				if (newParentArea != parentArea)
				{
					return ReplaceNode(rootArea, parentArea, newParentArea);
				}
			}
		}

		return rootArea;
	}

	private static ParentArea ReplaceNode(ParentArea rootArea, IArea oldChild, IArea newChild)
	{
		ImmutableList<IArea> newRootAreaChildren = rootArea.Children;
		newRootAreaChildren = newRootAreaChildren.SetItem(newRootAreaChildren.IndexOf(oldChild), newChild);
		return new ParentArea(isRow: rootArea.IsRow, rootArea.Weights, newRootAreaChildren);
	}

	/// <summary>
	/// Perform a general layout of the given <see cref="ParentArea"/>. This will recursively layout
	/// the children of the <see cref="ParentArea"/>, and place the generated rectangles will be
	/// placed inside <paramref name="items"/>.
	///
	/// <br />
	///
	/// The <paramref name="items"/> are in order of the tree, not the order of the windows.
	/// </summary>
	/// <param name="area"></param>
	/// <param name="rectangle"></param>
	/// <param name="items"></param>
	public static void DoParentLayout(this ParentArea area, IRectangle<int> rectangle, SliceRectangleItem[] items)
	{
		int x = rectangle.X;
		int y = rectangle.Y;
		int width = rectangle.Width;
		int height = rectangle.Height;

		for (int childIdx = 0; childIdx < area.Children.Count; childIdx++)
		{
			double weight = area.Weights[childIdx];
			IArea childArea = area.Children[childIdx];

			if (area.IsRow)
			{
				width = Convert.ToInt32(rectangle.Width * weight);
			}
			else
			{
				height = Convert.ToInt32(rectangle.Height * weight);
			}

			Rectangle<int> childRectangle = new(x, y, width, height);

			if (childArea is ParentArea parentArea)
			{
				parentArea.DoParentLayout(childRectangle, items);
			}
			else if (childArea is BaseSliceArea sliceArea)
			{
				sliceArea.DoSliceLayout(childRectangle, items);
			}

			if (area.IsRow)
			{
				x += width;
			}
			else
			{
				y += height;
			}
		}
	}

	/// <summary>
	/// The number of windows which fit in the given area.
	/// </summary>
	/// <param name="area"></param>
	/// <param name="itemCount"></param>
	/// <returns></returns>
	private static int GetSliceItemCount(BaseSliceArea area, int itemCount)
	{
		int sliceItemsCount = itemCount - area.StartIndex;

		if (area is SliceArea sliceArea)
		{
			int maxChildren = sliceArea is StackedArea stackedArea
				? stackedArea.CellSize ?? stackedArea.MaxChildren
				: sliceArea.MaxChildren;

			sliceItemsCount = Math.Min(maxChildren, sliceItemsCount);
		}

		return sliceItemsCount;
	}

	/// <summary>
	/// Perform a layout of the given <see cref="BaseSliceArea"/>. This will place the generated
	/// rectangles inside <paramref name="items"/>.
	/// </summary>
	/// <param name="area"></param>
	/// <param name="rectangle"></param>
	/// <param name="items"></param>
	private static void DoSliceLayout(this BaseSliceArea area, IRectangle<int> rectangle, SliceRectangleItem[] items)
	{
		int x = rectangle.X;
		int y = rectangle.Y;
		int width = rectangle.Width;
		int height = rectangle.Height;

		int deltaX = 0;
		int deltaY = 0;

		int sliceItemsCount = GetSliceItemCount(area, items.Length);
		int maxIdx = area.StartIndex + sliceItemsCount;

		if (area is StackedArea)
		{
			// Every window in a stacked area shares the cell's full rectangle. The
			// SliceLayoutEngine decides which one is visible, and minimizes the rest.
			for (int windowCurrIdx = area.StartIndex; windowCurrIdx < maxIdx; windowCurrIdx++)
			{
				items[windowCurrIdx] = new SliceRectangleItem(windowCurrIdx, new Rectangle<int>(x, y, width, height));
			}

			return;
		}

		if (area.IsRow)
		{
			deltaX = rectangle.Width / sliceItemsCount;
			width = deltaX;
		}
		else
		{
			deltaY = rectangle.Height / sliceItemsCount;
			height = deltaY;
		}

		for (int windowCurrIdx = area.StartIndex; windowCurrIdx < maxIdx; windowCurrIdx++)
		{
			items[windowCurrIdx] = new SliceRectangleItem(windowCurrIdx, new Rectangle<int>(x, y, width, height));

			if (area.IsRow)
			{
				x += deltaX;
			}
			else
			{
				y += deltaY;
			}
		}
	}
}
