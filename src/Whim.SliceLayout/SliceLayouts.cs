using System;
using System.Collections.Immutable;

namespace Whim.SliceLayout;

/// <summary>
/// Methods to create common slice layouts.
/// </summary>
public static class SliceLayouts
{
	/// <summary>
	/// Creates a column layout, where windows are stacked vertically.
	/// </summary>
	/// <example>
	/// Usage:
	/// <code>
	/// context.Store.Dispatch(
	/// 	new SetCreateLayoutEnginesTransform(
	/// 		() => new CreateLeafLayoutEngine[]
	/// 		{
	/// 			(id) => SliceLayouts.CreateColumnLayout(context, sliceLayoutPlugin, id)
	/// 		}
	/// 	)
	/// );
	/// </code>
	///
	/// Layout:
	/// <code>
	/// ---------------------------------------------------------
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                |                      |
	/// |                                |                      |
	/// |                       Overflow |                      |
	/// |                                |                      |
	/// |                                ↓                      |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// ---------------------------------------------------------
	/// </code>
	/// </example>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <returns></returns>
	public static ILayoutEngine CreateColumnLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity
	) => new SliceLayoutEngine(context, plugin, identity, CreateColumnArea()) { Name = "Column" };

	internal static ParentArea CreateColumnArea() => new(isRow: false, (1, new OverflowArea()));

	/// <summary>
	/// Creates a row layout, where windows are stacked horizontally.
	/// </summary>
	/// <example>
	/// Usage:
	/// <code>
	/// context.Store.Dispatch(
	/// 	new SetCreateLayoutEnginesTransform(
	/// 		() => new CreateLeafLayoutEngine[]
	/// 		{
	/// 			(id) => SliceLayouts.CreateRowLayout(context, sliceLayoutPlugin, id)
	/// 		}
	/// 	)
	/// );
	/// </code>
	///
	/// Layout:
	/// <code>
	/// ---------------------------------------------------------
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                       Overflow                        |
	/// |                       -------→                        |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// |                                                       |
	/// ---------------------------------------------------------
	/// </code>
	/// </example>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <returns></returns>
	public static ILayoutEngine CreateRowLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity
	) => new SliceLayoutEngine(context, plugin, identity, CreateRowArea()) { Name = "Row" };

	internal static ParentArea CreateRowArea() => new(isRow: true, (1, new OverflowArea(isRow: true)));

	/// <summary>
	/// Creates a primary stack layout, where the first window takes up half the screen, and the
	/// remaining windows are stacked vertically on the other half.
	/// </summary>
	/// <example>
	/// Usage:
	/// <code>
	/// context.Store.Dispatch(
	/// 	new SetCreateLayoutEnginesTransform(
	/// 		() => new CreateLeafLayoutEngine[]
	/// 		{
	/// 			(id) => SliceLayouts.CreatePrimaryStackLayout(context, sliceLayoutPlugin, id)
	/// 		}
	/// 	)
	/// );
	/// </code>
	///
	/// Layout:
	/// <code>
	/// ----------------------------------------------------------------
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                     |         |
	/// |                              |                     |         |
	/// |           Primary            |           Overflow  |         |
	/// |          1 window            |                     |         |
	/// |                              |                     ↓         |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// |                              |                               |
	/// ----------------------------------------------------------------
	/// </code>
	/// </example>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <returns></returns>
	public static ILayoutEngine CreatePrimaryStackLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity
	) => new SliceLayoutEngine(context, plugin, identity, CreatePrimaryStackArea()) { Name = "Primary stack" };

	internal static ParentArea CreatePrimaryStackArea() =>
		new(isRow: true, (0.5, new SliceArea(order: 0, maxChildren: 1)), (0.5, new OverflowArea()));

	/// <summary>
	/// Creates a multi-column layout with the given number of windows in each column.
	/// <br />
	/// For example, new <c>uint[] { 2, 1, 0 }</c> will create a layout with 3 columns, where the
	/// first column has 2 rows, the second column has 1 row, and the third column has infinite rows.
	/// </summary>
	/// <example>
	/// Usage:
	/// <code>
	/// context.Store.Dispatch(
	/// 	new SetCreateLayoutEnginesTransform(
	/// 		() => new CreateLeafLayoutEngine[]
	/// 		{
	/// 			(id) => SliceLayouts.CreateMultiColumnLayout(context, sliceLayoutPlugin, id)
	/// 		}
	/// 	)
	/// );
	/// </code>
	///
	/// Layout:
	/// <code>
	/// -------------------------------------------------------------------------------------------------
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                    |          |                               |                    |          |
	/// |                    |          |                               |                    |          |
	/// |           Slice 1  |          |           Slice 2             |           Overflow |          |
	/// |          2 windows |          |          1 window             |                    |          |
	/// |                    ↓          |                               |                    ↓          |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// |                               |                               |                               |
	/// -------------------------------------------------------------------------------------------------
	/// </code>
	/// </example>
	/// <param name="context">The <see cref="IContext"/> to use</param>
	/// <param name="plugin">The <see cref="ISliceLayoutPlugin"/> to use</param>
	/// <param name="identity">The identity of the layout engine</param>
	/// <param name="capacities">The number of rows in each column</param>
	/// <returns></returns>
	public static ILayoutEngine CreateMultiColumnLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		params uint[] capacities
	) => new SliceLayoutEngine(context, plugin, identity, CreateMultiColumnArea(capacities)) { Name = "Multi-column " };

	internal static ParentArea CreateMultiColumnArea(uint[] capacities)
	{
		double weight = 1.0 / capacities.Length;
		(double, IArea)[] areas = new (double, IArea)[capacities.Length];

		int overflowIdx = -1;
		for (int idx = 0; idx < capacities.Length; idx++)
		{
			uint capacity = capacities[idx];
			if (capacity == 0)
			{
				if (overflowIdx != -1)
				{
					// Replace the last overflow area with a slice area
					areas[overflowIdx] = (weight, new SliceArea(order: (uint)overflowIdx, maxChildren: 0));
				}

				areas[idx] = (weight, new OverflowArea());
				overflowIdx = idx;
			}
			else
			{
				areas[idx] = (weight, new SliceArea(order: (uint)idx, maxChildren: capacity));
			}
		}

		ParentArea parentArea = new(isRow: true, areas);
		return parentArea;
	}

	/// <summary>
	/// Creates a three-column layout, where the primary column is in the middle, the secondary
	/// column is on the left, and the overflow column is on the right.
	///
	/// The middle column takes up 50% of the screen, and the left and right columns take up 25%.
	/// </summary>
	/// <example>
	/// Usage:
	/// <code>
	/// context.Store.Dispatch(
	/// 	new SetCreateLayoutEnginesTransform(
	/// 		() => new CreateLeafLayoutEngine[]
	/// 		{
	/// 			(id) => SliceLayouts.CreateSecondaryPrimaryLayout(context, sliceLayoutPlugin, id)
	/// 		}
	/// 	)
	/// );
	/// </code>
	///
	/// Layout:
	/// <code>
	/// ------------------------------------------------------------------------
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |              |  |                             |                |     |
	/// |              |  |                             |                |     |
	/// |     Slice 2  |  |           Slice 1           |       Overflow |     |
	/// |    2 windows |  |          1 window           |                |     |
	/// |              ↓  |                             |                ↓     |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// |                 |                             |                      |
	/// ------------------------------------------------------------------------
	/// </code>
	/// </example>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <param name="primaryColumnCapacity">
	/// The number of rows in the primary column. This must be a non-negative integer.
	/// </param>
	/// <param name="secondaryColumnCapacity">
	/// The number of rows in the secondary column. This must be a non-negative integer.
	/// </param>
	/// <returns></returns>
	public static ILayoutEngine CreateSecondaryPrimaryLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		uint primaryColumnCapacity = 1,
		uint secondaryColumnCapacity = 2
	) =>
		new SliceLayoutEngine(
			context,
			plugin,
			identity,
			CreateSecondaryPrimaryArea(primaryColumnCapacity, secondaryColumnCapacity)
		)
		{
			Name = "Secondary primary",
		};

	internal static ParentArea CreateSecondaryPrimaryArea(uint primaryColumnCapacity, uint secondaryColumnCapacity)
	{
		return new ParentArea(
			isRow: true,
			(0.25, new SliceArea(order: 1, maxChildren: secondaryColumnCapacity)),
			(0.5, new SliceArea(order: 0, maxChildren: primaryColumnCapacity)),
			(0.25, new OverflowArea())
		);
	}

	/// <summary>
	/// Creates a heap stack layout: a chain of cells where each cell takes up the left two thirds of
	/// its region, and the right third is split top and bottom between the next cell and the level
	/// below it. Cells which hold no windows are pruned, and their space is given back to their
	/// siblings.
	/// <br />
	/// The layout has <c>2 * maxDepth + 1</c> cells. This must be between 1 and
	/// <see cref="HeapStackMaxDepth"/>.
	/// <br />
	/// The name is "Heap stack" - it is the heap stack layout.
	/// </summary>
	/// <example>
	/// Layout with three windows:
	/// <code>
	/// +---------------------------+---------------------+
	/// |                           |                     |
	/// |                           |        Cell 1        |
	/// |                           |                     |
	/// |          Cell 0           +---------------------+
	/// |                           |                     |
	/// |                           |        Cell 2        |
	/// |                           |                     |
	/// +---------------------------+---------------------+
	/// </code>
	/// </example>
	/// <param name="context"></param>
	/// <param name="plugin"></param>
	/// <param name="identity"></param>
	/// <param name="maxDepth">
	/// How many times the right hand column is subdivided. This must be between 1 and
	/// <see cref="HeapStackMaxDepth"/>.
	/// </param>
	/// <returns></returns>
	public static ILayoutEngine CreateHeapStackLayout(
		IContext context,
		ISliceLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		uint maxDepth = HeapStackDefaultDepth
	)
	{
		uint depth = ClampDepth(maxDepth);

		return new SliceLayoutEngine(
			context,
			plugin,
			identity,
			CreateHeapStackArea(depth),
			GetHeapStackCellCount(depth)
		)
		{
			Name = "Heap stack",
		};
	}

	/// <summary>
	/// Keeps a requested depth within the supported range, so that a bad value from a config file
	/// can't produce an unusable layout.
	/// </summary>
	/// <param name="maxDepth"></param>
	private static uint ClampDepth(uint maxDepth) => Math.Clamp(maxDepth, 1, HeapStackMaxDepth);

	/// <summary>
	/// The number of times the right hand column is subdivided when <c>max_depth</c> isn't given.
	/// </summary>
	/// <remarks>
	/// A depth of two gives five cells. Every extra level shrinks the new cells to a third of the
	/// width and a half of the height of the level above, so the deepest cells of a depth of three
	/// are only 3.7% of the screen width at 1080p - too small to be usable.
	/// </remarks>
	public const uint HeapStackDefaultDepth = 2;

	/// <summary>
	/// The largest <c>max_depth</c> that <see cref="CreateHeapStackLayout"/> accepts.
	/// </summary>
	/// <remarks>
	/// Each level shrinks the cells it creates, so beyond a handful of levels the cells are too
	/// small to be usable.
	/// </remarks>
	public const uint HeapStackMaxDepth = 6;

	/// <summary>
	/// The cell which takes the extra windows once every other cell is occupied.
	/// </summary>
	/// <remarks>
	/// Overflowing into the first cell rather than the last one matters: the first cell is the
	/// largest, so the window which arrives last is still readable, whereas the deepest cell is too
	/// small to show anything and the overflow would be invisible.
	/// </remarks>
	public const int HeapStackOverflowCell = 0;

	/// <summary>
	/// The most cells a heap stack layout can be split into.
	/// </summary>
	/// <remarks>
	/// This is deliberately lower than <see cref="GetHeapStackCellCount"/> of
	/// <see cref="HeapStackMaxDepth"/>. A cell can only be split if it is big enough to be worth
	/// having, and the recursive chain gets small quickly: at 1080p, the seventh cell of a depth
	/// three layout is already smaller than a title bar. Seven is where splitting stops paying for
	/// itself, and a drag past this point falls back to an ordinary stacked drag.
	/// </remarks>
	public const int HeapStackMaxCells = 7;

	/// <summary>
	/// The number of cells in the layout created by <see cref="CreateHeapStackLayout"/> for a given
	/// <paramref name="maxDepth"/>. Each level contributes two cells, plus the cell which takes up the
	/// left two thirds of the screen.
	/// </summary>
	/// <param name="maxDepth"></param>
	/// <returns></returns>
	public static int GetHeapStackCellCount(uint maxDepth) => (2 * (int)ClampDepth(maxDepth)) + 1;

	/// <summary>
	/// Builds the area tree: a chain of heap stack levels, where the bottom right cell of each level
	/// is the next level down.
	/// </summary>
	/// <param name="maxDepth"></param>
	/// <returns></returns>
	internal static ParentArea CreateHeapStackArea(uint maxDepth)
	{
		uint depth = ClampDepth(maxDepth);

		// The deepest level is a plain cell, then each level wraps the one below it.
		IArea deepest = new StackedArea(order: 2 * depth);

		for (uint level = depth - 1; level > 0; level--)
		{
			deepest = CreateHeapStackLevel(2 * level, deepest);
		}

		return CreateHeapStackLevel(0, deepest);
	}

	/// <summary>
	/// Creates a single heap stack level: the cell which takes up the left two thirds of the region,
	/// and the right third split between the cell below it and the next level down.
	/// </summary>
	/// <param name="orderOffset"></param>
	/// <param name="overflow"></param>
	/// <returns></returns>
	private static ParentArea CreateHeapStackLevel(uint orderOffset, IArea overflow) =>
		new(
			isRow: true,
			(3.0 / 5.0, new StackedArea(order: orderOffset)),
			(2.0 / 5.0, new ParentArea(isRow: false, (0.5, new StackedArea(order: orderOffset + 1)), (0.5, overflow)))
		);

	/// <summary>
	/// Rebuilds the area tree with the cell at <paramref name="cellIndex"/> cut into two halves top
	/// and bottom, and a new cell taking the lower half. The new cell sits directly after the cell it
	/// was carved out of, so every cell below it moves down one place.
	/// <br />
	/// The cut is always top and bottom, never left and right. That is the same rule the rest of the
	/// heap stack uses - each level takes the left three fifths, and its right two fifths is split
	/// top and bottom - so a split reads as one more step down the same spine rather than as a
	/// different kind of division. It also means the split needs nothing but the tree itself: there
	/// is no screen size to measure against, so the tree is the same whichever monitor it is built
	/// for.
	/// <br />
	/// When <paramref name="cellIndex"/> isn't in the tree, the tree is returned unchanged.
	/// </summary>
	/// <param name="rootArea">The tree to split.</param>
	/// <param name="cellIndex">The cell to cut in half.</param>
	/// <returns>The new tree.</returns>
	public static ParentArea SplitCellArea(ParentArea rootArea, int cellIndex)
	{
		int nextOrder = 0;
		(ParentArea Area, bool Split) = SplitAndRenumber(rootArea, cellIndex, ref nextOrder);

		return Split ? Area : rootArea;
	}

	/// <summary>
	/// Walks the tree, cutting the requested cell in half and renumbering every cell so that its
	/// <see cref="SliceArea.Order"/> is its position in a depth first, left to right, top to bottom
	/// walk.
	/// <br />
	/// For an unsplit heap stack this reproduces the <c>2 * level</c> numbering that
	/// <see cref="CreateHeapStackArea"/> assigns, because that chain is already laid out in cell
	/// order.
	/// </summary>
	/// <param name="area">The area to walk.</param>
	/// <param name="cellIndex">The cell to cut in half.</param>
	/// <param name="nextOrder">
	/// The order to give the next cell found. A split consumes two orders, because the cell it
	/// creates takes the place directly after the one it was cut from.
	/// </param>
	/// <returns>
	/// The rebuilt area, and whether the requested cell was found in it.
	/// </returns>
	private static (ParentArea Area, bool Split) SplitAndRenumber(ParentArea area, int cellIndex, ref int nextOrder)
	{
		ImmutableList<IArea>.Builder childrenBuilder = ImmutableList.CreateBuilder<IArea>();
		ImmutableList<double>.Builder weightsBuilder = ImmutableList.CreateBuilder<double>();
		bool didSplit = false;

		for (int idx = 0; idx < area.Children.Count; idx++)
		{
			double weight = area.Weights[idx];
			IArea child = area.Children[idx];

			if (child is ParentArea parentArea)
			{
				(ParentArea newParentArea, bool splitInChild) = SplitAndRenumber(parentArea, cellIndex, ref nextOrder);

				child = newParentArea;
				didSplit |= splitInChild;
			}
			else if (child is StackedArea stackedArea)
			{
				int order = nextOrder;

				if (order == cellIndex)
				{
					child = CreateSplitCellPair(stackedArea, order);

					// The cell we just created takes the order directly after the one it was cut
					// from, which pushes every cell below it along by one.
					nextOrder += 2;
					didSplit = true;
				}
				else
				{
					child = new StackedArea(
						order: (uint)order,
						maxChildren: (uint)stackedArea.MaxChildren,
						isRow: stackedArea.IsRow
					);

					nextOrder++;
				}
			}

			childrenBuilder.Add(child);
			weightsBuilder.Add(weight);
		}

		return (new ParentArea(area.IsRow, weightsBuilder.ToImmutable(), childrenBuilder.ToImmutable()), didSplit);
	}

	/// <summary>
	/// Builds the two halves of a split cell: the original cell, and the new one below it. The
	/// halves are a column, split the same way the right hand side of every heap stack level is.
	/// </summary>
	/// <param name="stackedArea">The cell being cut in half.</param>
	/// <param name="order">The original cell's order.</param>
	/// <returns></returns>
	private static ParentArea CreateSplitCellPair(StackedArea stackedArea, int order)
	{
		uint maxChildren = (uint)stackedArea.MaxChildren;

		return new ParentArea(
			isRow: false,
			(0.5, new StackedArea(order: (uint)order, maxChildren: maxChildren)),
			(0.5, new StackedArea(order: (uint)(order + 1), maxChildren: maxChildren))
		);
	}
}
