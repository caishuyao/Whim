namespace Whim.StackedLayout;

/// <summary>
/// Commands for the <see cref="StackedLayoutPlugin"/>.
/// </summary>
public class StackedLayoutCommands : PluginCommands
{
	private readonly IStackedLayoutPlugin _stackedLayoutPlugin;

	/// <summary>
	/// Creates a new instance of the stacked layout commands.
	/// </summary>
	/// <param name="stackedLayoutPlugin"></param>
	public StackedLayoutCommands(IStackedLayoutPlugin stackedLayoutPlugin)
		: base(stackedLayoutPlugin.Name)
	{
		_stackedLayoutPlugin = stackedLayoutPlugin;

		_ = Add(
				identifier: "stack_window",
				title: "Stack window in current cell",
				callback: () => _stackedLayoutPlugin.StackWindowInStack()
			)
			.Add(
				identifier: "unstack_window",
				title: "Unstack window from current cell",
				callback: () => _stackedLayoutPlugin.UnstackWindowInStack()
			);
	}
}
