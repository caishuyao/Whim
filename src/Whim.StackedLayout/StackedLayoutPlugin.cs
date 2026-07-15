using System.Text.Json;

namespace Whim.StackedLayout;

/// <inheritdoc cref="IPlugin"/>
/// <summary>
/// Implements the StackedLayout plugin, providing a three-column layout where each cell
/// can hold multiple ordered windows (stacks).
/// </summary>
public class StackedLayoutPlugin(IContext context) : IStackedLayoutPlugin
{
	private readonly IContext _context = context;

	/// <summary>
	/// <c>whim.stacked_layout</c>
	/// </summary>
	public string Name => "whim.stacked_layout";

	/// <inheritdoc/>
	public string StackWindowActionName => $"{Name}.stack.window";

	/// <inheritdoc/>
	public string UnstackWindowActionName => $"{Name}.unstack.window";

	/// <inheritdoc/>
	public IPluginCommands PluginCommands => new StackedLayoutCommands(this);

	/// <inheritdoc/>
	public void PreInitialize() { }

	/// <inheritdoc/>
	public void PostInitialize() { }

	/// <inheritdoc/>
	public void LoadState(JsonElement state) { }

	/// <inheritdoc/>
	public JsonElement? SaveState() => null;

	/// <inheritdoc/>
	public void StackWindowInStack(IWindow? window = null) => ChangeWindowStack(window, promote: true);

	/// <inheritdoc/>
	public void UnstackWindowInStack(IWindow? window = null) => ChangeWindowStack(window, promote: false);

	private void ChangeWindowStack(IWindow? window, bool promote)
	{
		if (GetWindowWithStackDelta(window) is not (IWindow definedWindow, IWorkspace workspace))
		{
			return;
		}

		LayoutEngineCustomAction action = new()
		{
			Name = promote ? StackWindowActionName : UnstackWindowActionName,
			Window = definedWindow,
		};
		_context.Store.Dispatch(new LayoutEngineCustomActionTransform(workspace.Id, action));
	}

	private (IWindow, IWorkspace)? GetWindowWithStackDelta(IWindow? window)
	{
		if (window is null && !_context.Store.Pick(Pickers.PickLastFocusedWindow()).TryGet(out window))
		{
			return null;
		}

		Result<IWorkspace> workspaceResult = _context.Store.Pick(Pickers.PickWorkspaceByWindow(window.Handle));
		if (!workspaceResult.TryGet(out IWorkspace? workspace))
		{
			return null;
		}

		return (window, workspace);
	}
}
