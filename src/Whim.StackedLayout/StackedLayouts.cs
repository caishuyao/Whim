using Whim.SliceLayout;

namespace Whim.StackedLayout;

/// <summary>
/// Methods to create common stacked layouts.
/// </summary>
public static class StackedLayouts
{
	/// <summary>
	/// Creates a secondary-primary stacked layout, where the primary column is in the middle,
	/// the secondary column is on the left, and the overflow column is on the right.
	/// Each cell can hold multiple stacked windows.
	/// </summary>
	/// <param name="context">The Whim context.</param>
	/// <param name="plugin">The stacked layout plugin.</param>
	/// <param name="identity">The identity of the layout engine.</param>
	/// <param name="primaryColumnCapacity">
	/// The number of rows in the primary column. This must be a non-negative integer.
	/// </param>
	/// <param name="secondaryColumnCapacity">
	/// The number of rows in the secondary column. This must be a non-negative integer.
	/// </param>
	/// <returns></returns>
	public static ILayoutEngine CreateSecondaryPrimaryStackedLayout(
		IContext context,
		IStackedLayoutPlugin plugin,
		LayoutEngineIdentity identity,
		uint primaryColumnCapacity = 1,
		uint secondaryColumnCapacity = 2
	) =>
		new StackedLayoutEngine(
			context,
			plugin,
			identity,
			CreateSecondaryPrimaryStackedArea(primaryColumnCapacity, secondaryColumnCapacity)
		)
		{
			Name = "Secondary primary stacked",
		};

	internal static ParentArea CreateSecondaryPrimaryStackedArea(
		uint primaryColumnCapacity,
		uint secondaryColumnCapacity
	)
	{
		return new ParentArea(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: (int)secondaryColumnCapacity)),
			(0.5, new StackedArea(maxCapacity: (int)primaryColumnCapacity)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
	}

	/// <summary>
	/// Creates a column stacked layout, where windows are stacked vertically.
	/// </summary>
	/// <param name="context">The Whim context.</param>
	/// <param name="plugin">The stacked layout plugin.</param>
	/// <param name="identity">The identity of the layout engine.</param>
	/// <returns></returns>
	public static ILayoutEngine CreateColumnStackedLayout(
		IContext context,
		IStackedLayoutPlugin plugin,
		LayoutEngineIdentity identity
	) => new StackedLayoutEngine(context, plugin, identity, CreateColumnStackedArea()) { Name = "Column stacked" };

	internal static ParentArea CreateColumnStackedArea() => new(isRow: false, (1, new StackedArea(maxCapacity: 0)));

	/// <summary>
	/// Creates a row stacked layout, where windows are stacked horizontally.
	/// </summary>
	/// <param name="context">The Whim context.</param>
	/// <param name="plugin">The stacked layout plugin.</param>
	/// <param name="identity">The identity of the layout engine.</param>
	/// <returns></returns>
	public static ILayoutEngine CreateRowStackedLayout(
		IContext context,
		IStackedLayoutPlugin plugin,
		LayoutEngineIdentity identity
	) => new StackedLayoutEngine(context, plugin, identity, CreateRowStackedArea()) { Name = "Row stacked" };

	internal static ParentArea CreateRowStackedArea() => new(isRow: true, (1, new StackedArea(maxCapacity: 0)));
}
