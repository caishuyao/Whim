using Whim.SliceLayout;

namespace Whim.StackedLayout;

public partial record StackedLayoutEngine
{
	/// <summary>
	/// Walks the tree of areas using DFS and sets <see cref="BaseSliceArea.StartIndex"/> on each
	/// <see cref="StackedArea"/> based on the cumulative capacity of areas seen so far.
	/// Returns the flat ordered array of all <see cref="StackedArea"/> leaf nodes.
	/// </summary>
	/// <remarks>
	/// This replaces <see cref="AreaHelpers.SetStartIndexes"/> because that method only understands
	/// <see cref="SliceArea"/> and <see cref="OverflowArea"/>, not our custom <see cref="StackedArea"/>.
	/// </remarks>
	private static BaseSliceArea[] SetStackedStartIndexes(ParentArea rootArea)
	{
		List<StackedArea> stackedAreas = [];
		CollectStackedAreas(rootArea, stackedAreas);

		int currIdx = 0;
		foreach (StackedArea area in stackedAreas)
		{
			area.StartIndex = currIdx;
			currIdx += area.MaxCapacity;
		}

		return stackedAreas.ToArray();
	}

	private static void CollectStackedAreas(ParentArea area, List<StackedArea> result)
	{
		for (int i = 0; i < area.Children.Count; i++)
		{
			IArea child = area.Children[i];
			if (child is ParentArea parentArea)
			{
				CollectStackedAreas(parentArea, result);
			}
			else if (child is StackedArea stackedArea)
			{
				result.Add(stackedArea);
			}
		}
	}

	/// <summary>
	/// Removes <see cref="StackedArea"/> nodes whose <see cref="BaseSliceArea.StartIndex"/> is at or
	/// past the window count. Redistributes weight to remaining siblings.
	/// </summary>
	/// <remarks>
	/// This replaces <see cref="AreaHelpers.Prune"/> because that method only understands
	/// <see cref="SliceArea"/> and <see cref="OverflowArea"/>.
	/// A <see cref="StackedArea"/> with <c>MaxCapacity == 0</c> is treated as an overflow area
	/// (unlimited capacity) and is only pruned when <see cref="BaseSliceArea.StartIndex"/> is past
	/// the window count.
	/// </remarks>
	private static ParentArea PruneStackedAreas(ParentArea area, int windowCount)
	{
		ImmutableList<IArea>.Builder childrenBuilder = ImmutableList.CreateBuilder<IArea>();
		ImmutableList<double>.Builder weightsBuilder = ImmutableList.CreateBuilder<double>();

		double ignoredWeight = 0;
		for (int i = 0; i < area.Children.Count; i++)
		{
			IArea child = area.Children[i];
			if (child is ParentArea parentArea)
			{
				ParentArea prunedChild = PruneStackedAreas(parentArea, windowCount);
				if (prunedChild.Children.Count == 0)
				{
					ignoredWeight += area.Weights[i];
					continue;
				}

				child = prunedChild;
			}
			else if (child is StackedArea stackedArea)
			{
				// Only prune if no windows could possibly fall in this area's range.
				// MaxCapacity == 0 means overflow (unlimited), never prune based on capacity.
				if (stackedArea.StartIndex >= windowCount)
				{
					ignoredWeight += area.Weights[i];
					continue;
				}
			}

			childrenBuilder.Add(child);
			weightsBuilder.Add(area.Weights[i]);
		}

		if (ignoredWeight > 0 && childrenBuilder.Count > 0)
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
	/// Calculates how many windows are visible in a <see cref="StackedArea"/>.
	/// When <see cref="StackedArea.MaxCapacity"/> is 0 (overflow), returns all remaining windows.
	/// When positive, caps at <see cref="StackedArea.MaxCapacity"/>.
	/// </summary>
	private int GetSliceItemCount(StackedArea area)
	{
		int remaining = _windows.Count - area.StartIndex;
		if (remaining <= 0)
		{
			return 0;
		}

		// MaxCapacity == 0 means overflow area (unlimited capacity)
		return area.MaxCapacity > 0 ? Math.Min(area.MaxCapacity, remaining) : remaining;
	}

	private void DoStackedLayoutRecursive(ParentArea area, IRectangle<int> rectangle, List<IWindowState> windowStates)
	{
		int x = rectangle.X;
		int y = rectangle.Y;
		int width = rectangle.Width;
		int height = rectangle.Height;

		for (int childIdx = 0; childIdx < area.Children.Count; childIdx++)
		{
			double weight = _mutableWeights.GetValueOrDefault(childIdx, area.Weights[childIdx]);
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
				DoStackedLayoutRecursive(parentArea, childRectangle, windowStates);
			}
			else if (childArea is StackedArea stackedArea)
			{
				DoStackedAreaLayout(stackedArea, childRectangle, windowStates);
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

	private void DoStackedAreaLayout(StackedArea area, IRectangle<int> rectangle, List<IWindowState> windowStates)
	{
		int sliceItemsCount = GetSliceItemCount(area);
		if (sliceItemsCount <= 0)
		{
			return;
		}

		// The last window in the stack is the visible one
		int visibleIndex = area.StartIndex + sliceItemsCount - 1;
		IWindow visibleWindow = _windows[visibleIndex];

		windowStates.Add(
			new WindowState()
			{
				Rectangle = new Rectangle<int>(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height),
				Window = visibleWindow,
				WindowSize = WindowSize.Normal,
			}
		);
	}

	private (int Index, IWindow Window)? GetWindowAtPoint(IPoint<double> point)
	{
		int scaledX = (int)(point.X * 10000);
		int scaledY = (int)(point.Y * 10000);

		return GetWindowAtPointRecursive(
			PrunedRootArea,
			new Point<int>(scaledX, scaledY),
			new Point<int>(0, 0),
			new Point<int>(10000, 10000)
		);
	}

	private (int Index, IWindow Window)? GetWindowAtPointRecursive(
		ParentArea area,
		Point<int> point,
		Point<int> start,
		Point<int> end
	)
	{
		int currentStart = area.IsRow ? start.X : start.Y;
		int totalSize = area.IsRow ? (end.X - start.X) : (end.Y - start.Y);

		for (int childIdx = 0; childIdx < area.Children.Count; childIdx++)
		{
			double weight = _mutableWeights.GetValueOrDefault(childIdx, area.Weights[childIdx]);
			int childSize = Convert.ToInt32(totalSize * weight);
			int childEnd = currentStart + childSize;

			Point<int> childStart = area.IsRow
				? new Point<int>(currentStart, start.Y)
				: new Point<int>(start.X, currentStart);
			Point<int> childEndPoint = area.IsRow ? new Point<int>(childEnd, end.Y) : new Point<int>(end.X, childEnd);

			if (IsPointInRect(point, childStart, childEndPoint))
			{
				IArea child = area.Children[childIdx];
				if (child is ParentArea parentArea)
				{
					return GetWindowAtPointRecursive(parentArea, point, childStart, childEndPoint);
				}
				else if (child is StackedArea stackedArea)
				{
					int sliceItemsCount = GetSliceItemCount(stackedArea);
					if (sliceItemsCount > 0)
					{
						int visibleIndex = stackedArea.StartIndex + sliceItemsCount - 1;
						return (visibleIndex, _windows[visibleIndex]);
					}
				}
			}

			currentStart = childEnd;
		}

		return null;
	}

	private static bool IsPointInRect(Point<int> point, Point<int> start, Point<int> end)
	{
		return point.X >= start.X && point.X < end.X && point.Y >= start.Y && point.Y < end.Y;
	}

	private int GetAreaForWindowIndex(int windowIndex)
	{
		for (int idx = 0; idx < _windowAreas.Length; idx++)
		{
			IArea area = _windowAreas[idx];
			if (area is StackedArea stackedArea)
			{
				int sliceItemsCount = GetSliceItemCount(stackedArea);
				int areaEndIndex = stackedArea.StartIndex + sliceItemsCount;
				if (windowIndex >= stackedArea.StartIndex && windowIndex < areaEndIndex)
				{
					return idx;
				}
			}
		}

		return -1;
	}

	private int GetSiblingAreaIndex(int areaIdx, Direction direction)
	{
		if (areaIdx < 0 || areaIdx >= _windowAreas.Length)
		{
			return -1;
		}

		// For now, only handle left/right (row layout)
		if (direction.HasFlag(Direction.Left))
		{
			return areaIdx > 0 ? areaIdx - 1 : -1;
		}
		else if (direction.HasFlag(Direction.Right))
		{
			return areaIdx < _windowAreas.Length - 1 ? areaIdx + 1 : -1;
		}

		return -1;
	}

	private StackedLayoutEngine AdjustWeights(int areaIdx, int siblingIdx, IPoint<double> deltas)
	{
		double delta = deltas.X;
		if (Math.Abs(delta) < 0.001)
		{
			return this;
		}

		double currentWeight = _mutableWeights.GetValueOrDefault(areaIdx, RootArea.Weights[areaIdx]);
		double siblingWeight = _mutableWeights.GetValueOrDefault(siblingIdx, RootArea.Weights[siblingIdx]);

		// Adjust weights
		double newCurrentWeight = Math.Clamp(currentWeight + delta, 0.05, 0.95);
		double newSiblingWeight = Math.Clamp(siblingWeight - delta, 0.05, 0.95);

		// Normalize
		double total = newCurrentWeight + newSiblingWeight;
		if (total > 0)
		{
			newCurrentWeight /= total;
			newSiblingWeight /= total;
		}

		Dictionary<int, double> newWeights = new(_mutableWeights)
		{
			[areaIdx] = newCurrentWeight,
			[siblingIdx] = newSiblingWeight,
		};

		return new StackedLayoutEngine(this, _windows, _minimizedWindows, newWeights);
	}

	private StackedLayoutEngine MoveWindowToIndex(int currentIndex, int targetIndex)
	{
		if (currentIndex == targetIndex)
		{
			return this;
		}

		IWindow currentWindow = _windows[currentIndex];
		IWindow targetWindow = _windows[targetIndex];

		ImmutableList<IWindow> newWindows = _windows
			.SetItem(currentIndex, targetWindow)
			.SetItem(targetIndex, currentWindow);

		return new StackedLayoutEngine(this, newWindows, _minimizedWindows);
	}

	private IWindow? GetWindowInDirection(Direction direction, IWindow window)
	{
		int index = _windows.IndexOf(window);
		if (index == -1)
		{
			return null;
		}

		// Get the rectangle for this window
		IRectangle<int>[] rectangles = GetWindowRectangles();
		if (index >= rectangles.Length)
		{
			return null;
		}

		IRectangle<int> rect = rectangles[index];
		int x = rect.X;
		int y = rect.Y;

		int delta = 1;
		if (direction.HasFlag(Direction.Left))
		{
			x -= delta;
		}
		else if (direction.HasFlag(Direction.Right))
		{
			x += rect.Width + delta;
		}

		if (direction.HasFlag(Direction.Up))
		{
			y -= delta;
		}
		else if (direction.HasFlag(Direction.Down))
		{
			y += rect.Height + delta;
		}

		// Find the window at that point
		for (int idx = 0; idx < rectangles.Length; idx++)
		{
			if (idx != index && rectangles[idx].ContainsPoint(new Point<int>(x, y)))
			{
				return _windows[idx];
			}
		}

		return null;
	}

	private IRectangle<int>[] GetWindowRectangles()
	{
		if (_windows.Count == 0)
		{
			return [];
		}

		IRectangle<int> defaultRect = new Rectangle<int>(0, 0, 10000, 10000);
		List<IRectangle<int>> rectangles = new();
		CollectWindowRectangles(PrunedRootArea, defaultRect, rectangles);

		return rectangles.ToArray();
	}

	private void CollectWindowRectangles(ParentArea area, IRectangle<int> rectangle, List<IRectangle<int>> rectangles)
	{
		int x = rectangle.X;
		int y = rectangle.Y;
		int width = rectangle.Width;
		int height = rectangle.Height;

		for (int childIdx = 0; childIdx < area.Children.Count; childIdx++)
		{
			double weight = _mutableWeights.GetValueOrDefault(childIdx, area.Weights[childIdx]);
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
				CollectWindowRectangles(parentArea, childRectangle, rectangles);
			}
			else if (childArea is StackedArea stackedArea)
			{
				int sliceItemsCount = GetSliceItemCount(stackedArea);

				for (int i = 0; i < sliceItemsCount; i++)
				{
					rectangles.Add(childRectangle);
				}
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

	private StackedLayoutEngine StackWindow(IWindow window)
	{
		int windowIdx = _windows.IndexOf(window);
		if (windowIdx == -1)
		{
			return this;
		}

		// Move window to the first area (secondary)
		int targetAreaIdx = 0;
		if (targetAreaIdx >= _windowAreas.Length)
		{
			return this;
		}

		StackedArea targetArea = (StackedArea)_windowAreas[targetAreaIdx];
		int sliceItemsCount = GetSliceItemCount(targetArea);
		int targetIdx = targetArea.StartIndex + sliceItemsCount - 1;

		if (targetIdx < 0)
		{
			targetIdx = 0;
		}

		if (targetIdx >= _windows.Count)
		{
			targetIdx = _windows.Count - 1;
		}

		return MoveWindowToIndex(windowIdx, targetIdx);
	}

	private StackedLayoutEngine UnstackWindow(IWindow window)
	{
		int windowIdx = _windows.IndexOf(window);
		if (windowIdx == -1)
		{
			return this;
		}

		// Move window to the last area (overflow)
		int targetAreaIdx = _windowAreas.Length - 1;
		if (targetAreaIdx < 0)
		{
			return this;
		}

		BaseSliceArea targetArea = _windowAreas[targetAreaIdx];
		int targetIdx;

		if (targetArea is StackedArea stackedArea)
		{
			int sliceItemsCount = GetSliceItemCount(stackedArea);
			targetIdx = stackedArea.StartIndex + sliceItemsCount;
		}
		else
		{
			targetIdx = _windows.Count - 1;
		}

		if (targetIdx >= _windows.Count)
		{
			targetIdx = _windows.Count - 1;
		}

		return MoveWindowToIndex(windowIdx, targetIdx);
	}
}
