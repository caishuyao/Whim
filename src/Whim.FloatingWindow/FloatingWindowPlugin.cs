using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Win32.Foundation;

namespace Whim.FloatingWindow;

/// <inheritdoc />
/// <summary>
/// Creates a new instance of the floating window plugin.
/// </summary>
/// <param name="context"></param>
public class FloatingWindowPlugin(IContext context) : IFloatingWindowPlugin
{
	private readonly IContext _ctx = context;

	/// <summary>
	/// Where the human-readable mirror of <see cref="_rules"/> lives.
	/// </summary>
	private readonly string _rulesFilePath = context.FileManager.GetWhimFileDir(FloatingWindowRuleSerializer.FileName);

	/// <summary>
	/// <c>whim.floating_window</c>
	/// </summary>
	public string Name => "whim.floating_window";

	private readonly HashSet<HWND> _floatingWindows = [];

	/// <summary>
	/// The windows which float across restarts, by window class and title. A window which is
	/// floating right now but isn't in here is floating by accident - it was docked once and the
	/// rule was removed - and won't come back next time.
	/// </summary>
	private readonly HashSet<FloatingWindowRule> _rules = [];

	/// <inheritdoc />
	public IReadOnlySet<HWND> FloatingWindows => _floatingWindows;

	/// <inheritdoc />
	public void PreInitialize()
	{
		_ctx.Store.Dispatch(
			new AddProxyLayoutEngineTransform(layout => new ProxyFloatingLayoutEngine(_ctx, this, layout))
		);
		_ctx.Store.WindowEvents.WindowRemoved += WindowEvents_WindowRemoved;
		_ctx.Store.WindowEvents.WindowAdded += WindowEvents_WindowAdded;
	}

	/// <inheritdoc />
	public void PostInitialize()
	{
		// The YAML file is read after the plugins are up so that a window which was already open
		// before this ran - Whim adopts existing windows on startup - still gets floated.
		foreach (FloatingWindowRule rule in ReadRulesFile())
		{
			_rules.Add(rule);
		}

		if (_rules.Count > 0)
		{
			Logger.Information($"Loaded {_rules.Count} floating window rules from {_rulesFilePath}");
		}

		// Anything already on screen when Whim started needs the same treatment a newly added
		// window would.
		foreach (IWindow window in _ctx.Store.Pick(Pickers.PickAllWindows()).ToArray())
		{
			TryFloatFromRule(window);
		}
	}

	/// <inheritdoc />
	public IPluginCommands PluginCommands => new FloatingWindowCommands(this);

	private void WindowEvents_WindowRemoved(object? sender, WindowEventArgs e) =>
		_floatingWindows.Remove(e.Window.Handle);

	/// <summary>
	/// Floats a window which matches one of the remembered rules. A window the user has since
	/// docked is skipped, so that removing a rule and reopening the app doesn't undo the choice.
	/// </summary>
	/// <param name="sender"></param>
	/// <param name="e"></param>
	private void WindowEvents_WindowAdded(object? sender, WindowAddedEventArgs e)
	{
		TryFloatFromRule(e.Window);
	}

	private void TryFloatFromRule(IWindow window)
	{
		if (!_rules.Any(rule => rule.Matches(window)))
		{
			return;
		}

		if (_ctx.Store.Pick(Pickers.PickWindowPosition(window.Handle)).TryGet(out WindowPosition position))
		{
			Logger.Debug($"Floating {window} because it matches a remembered rule");
			_floatingWindows.Add(window.Handle);
			_ctx.Store.Dispatch(new MoveWindowToPointTransform(window.Handle, position.LastWindowRectangle));
		}
	}

	/// <inheritdoc />
	public void MarkWindowAsFloating(IWindow? window = null)
	{
		window ??= _ctx.Store.Pick(Pickers.PickLastFocusedWindow()).ValueOrDefault;

		if (window == null)
		{
			Logger.Error("No window to mark as floating");
			return;
		}

		if (!_ctx.Store.Pick(Pickers.PickWindowPosition(window.Handle)).TryGet(out WindowPosition windowPosition))
		{
			Logger.Error($"Could not obtain position for floating window {window}");
			return;
		}

		_floatingWindows.Add(window.Handle);
		_rules.Add(new FloatingWindowRule(window.WindowClass, window.Title));
		WriteRulesFile();
		_ctx.Store.Dispatch(new MoveWindowToPointTransform(window.Handle, windowPosition.LastWindowRectangle));
	}

	/// <inheritdoc />
	public void MarkWindowAsDocked(IWindow? window = null)
	{
		window ??= _ctx.Store.Pick(Pickers.PickLastFocusedWindow()).ValueOrDefault;

		if (window == null)
		{
			Logger.Error("No window to mark as docked");
			return;
		}

		if (!_ctx.Store.Pick(Pickers.PickWindowPosition(window.Handle)).TryGet(out WindowPosition windowPosition))
		{
			Logger.Error($"Could not obtain position for docked window {window}");
			return;
		}

		if (_floatingWindows.Remove(window.Handle))
		{
			// Dropping the rule is what makes "dock" mean "never do this again", rather than
			// "not right now". Marking it floating again adds it straight back.
			_rules.Remove(new FloatingWindowRule(window.WindowClass, window.Title));
			WriteRulesFile();
			_ctx.Store.Dispatch(new MoveWindowToPointTransform(window.Handle, windowPosition.LastWindowRectangle));
		}
	}

	/// <inheritdoc />
	public void ToggleWindowFloating(IWindow? window = null)
	{
		window ??= _ctx.Store.Pick(Pickers.PickLastFocusedWindow()).ValueOrDefault;

		if (window == null)
		{
			Logger.Error("No window to toggle floating");
			return;
		}

		if (_floatingWindows.Contains(window.Handle))
		{
			MarkWindowAsDocked(window);
		}
		else
		{
			MarkWindowAsFloating(window);
		}
	}

	/// <inheritdoc />
	public void LoadState(JsonElement pluginSavedState)
	{
		if (!pluginSavedState.TryGetProperty("rules", out JsonElement rules))
		{
			return;
		}

		foreach (JsonElement rule in rules.EnumerateArray())
		{
			string? windowClass = rule.GetProperty("window_class").GetString();
			string? title = rule.GetProperty("title").GetString();

			if (!string.IsNullOrEmpty(windowClass) && title is not null)
			{
				_rules.Add(new FloatingWindowRule(windowClass, title));
			}
		}
	}

	/// <inheritdoc />
	public JsonElement? SaveState()
	{
		// Whim's own plugin state is the canonical copy - it survives Whim moving its config
		// directory, and it is written on shutdown rather than on every change.
		JsonArray array = [];
		foreach (FloatingWindowRule rule in _rules)
		{
			array.Add(new JsonObject { ["window_class"] = rule.WindowClass, ["title"] = rule.Title });
		}

		return JsonSerializer.SerializeToElement(new JsonObject { ["rules"] = array });
	}

	private void WriteRulesFile()
	{
		try
		{
			_ctx.FileManager.WriteAllText(_rulesFilePath, FloatingWindowRuleSerializer.Serialize(_rules));
		}
		catch (Exception e)
		{
			// The state file is the one that matters; the readable mirror is a convenience, so a
			// failure to write it must not stop the user floating a window.
			Logger.Warning($"Could not write {_rulesFilePath}: {e.Message}");
		}
	}

	private IReadOnlyList<FloatingWindowRule> ReadRulesFile()
	{
		try
		{
			if (!_ctx.FileManager.FileExists(_rulesFilePath))
			{
				return [];
			}

			return FloatingWindowRuleSerializer.Deserialize(_ctx.FileManager.ReadAllText(_rulesFilePath));
		}
		catch (Exception e)
		{
			Logger.Warning($"Could not read {_rulesFilePath}: {e.Message}");
			return [];
		}
	}
}
