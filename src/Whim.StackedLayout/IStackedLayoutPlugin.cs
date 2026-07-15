using System.Text.Json;

namespace Whim.StackedLayout;

/// <inheritdoc cref="IPlugin"/>
public interface IStackedLayoutPlugin
{
	/// <summary>
	/// The name of the StackedLayout plugin.
	/// </summary>
	string Name { get; }

	/// <summary>
	/// The name of the action that stacks a window in the layout.
	/// </summary>
	string StackWindowActionName { get; }

	/// <summary>
	/// The name of the action that unstacks a window in the layout.
	/// </summary>
	string UnstackWindowActionName { get; }

	/// <summary>
	/// The commands for the StackedLayout plugin.
	/// </summary>
	IPluginCommands PluginCommands { get; }

	/// <summary>
	/// Pre-initializes the plugin.
	/// </summary>
	void PreInitialize() { }

	/// <summary>
	/// Post-initializes the plugin.
	/// </summary>
	void PostInitialize() { }

	/// <summary>
	/// Loads the plugin state from JSON.
	/// </summary>
	void LoadState(JsonElement state) { }

	/// <summary>
	/// Saves the plugin state to JSON.
	/// </summary>
	JsonElement? SaveState() => null;

	/// <summary>
	/// Stacks a window in the layout.
	/// </summary>
	/// <param name="window">
	/// The window to stack. If <see langword="null"/>, the last active window is used.
	/// </param>
	void StackWindowInStack(IWindow? window = null);

	/// <summary>
	/// Unstacks a window in the layout.
	/// </summary>
	/// <param name="window">
	/// The window to unstack. If <see langword="null"/>, the last active window is used.
	/// </param>
	void UnstackWindowInStack(IWindow? window = null);
}
