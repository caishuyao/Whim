using System.Text.Json;
using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Windows.Win32.Foundation;
using Xunit;
using static Whim.TestUtils.StoreTestUtils;

namespace Whim.FloatingWindow.Tests;

/// <summary>
/// Tests that a window the user floated stays floated across a restart, and that docking it again
/// stops that.
/// </summary>
public class FloatingWindowRuleTests
{
	private const string Class = "Chrome_WidgetWin_1";
	private const string Title = "Total Commander";

	[Fact]
	public void SerializeThenDeserialize_RoundTripsTheRules()
	{
		FloatingWindowRule[] rules = [new(Class, Title), new("ApplicationFrameWindow", "Settings")];

		FloatingWindowRuleSerializer
			.Deserialize(FloatingWindowRuleSerializer.Serialize(rules))
			.Should()
			.BeEquivalentTo(rules);
	}

	[Fact]
	public void Serialize_QuotesTheColonsInATitle()
	{
		// Window titles routinely contain colons and quotes, which is exactly what breaks a naive
		// hand-written YAML line.
		FloatingWindowRule rule = new("ApplicationFrameWindow", "Bob: \"the\" builder");

		FloatingWindowRuleSerializer
			.Deserialize(FloatingWindowRuleSerializer.Serialize([rule]))
			.Should()
			.BeEquivalentTo([rule]);
	}

	[Fact]
	public void Deserialize_SkipsWhatItDoesNotUnderstand()
	{
		// The user is allowed to edit this file, so junk has to be skipped rather than thrown.
		const string yaml = """
			# a comment
			something_else:
			  - nested: value
			floating_windows:
			  - window_class: "Chrome_WidgetWin_1"
			    title: "Total Commander"
			""";

		FloatingWindowRuleSerializer.Deserialize(yaml).Should().BeEquivalentTo([new FloatingWindowRule(Class, Title)]);
	}

	[Theory, AutoSubstituteData<StoreCustomization>]
	internal void MarkWindowAsFloating_RemembersTheWindow(IContext ctx, MutableRootSector root, IWindow window)
	{
		window.WindowClass.Returns(Class);
		window.Title.Returns(Title);
		Workspace activeWorkspace = CreateWorkspace();
		PopulateWindowWorkspaceMap(root, window, activeWorkspace);

		FloatingWindowPlugin sut = new(ctx);
		sut.PreInitialize();

		sut.MarkWindowAsFloating(window);

		// The rule goes into Whim's own plugin state, so it survives the config directory moving.
		sut.SaveState()!.Value.GetRawText().Should().Contain(Class).And.Contain(Title);
	}

	[Theory, AutoSubstituteData<StoreCustomization>]
	internal void MarkWindowAsDocked_ForgetsTheWindow(IContext ctx, MutableRootSector root, IWindow window)
	{
		window.WindowClass.Returns(Class);
		window.Title.Returns(Title);
		Workspace activeWorkspace = CreateWorkspace();
		PopulateWindowWorkspaceMap(root, window, activeWorkspace);

		FloatingWindowPlugin sut = new(ctx);
		sut.PreInitialize();
		sut.MarkWindowAsFloating(window);

		sut.MarkWindowAsDocked(window);

		// Docking means "never again", not "not right now" - otherwise a restart would undo it.
		sut.SaveState()!.Value.GetRawText().Should().NotContain(Title);
	}

	[Theory, AutoSubstituteData<StoreCustomization>]
	internal void LoadState_ThenAnAddedWindow_Floats(IContext ctx, MutableRootSector root, IWindow window)
	{
		window.WindowClass.Returns(Class);
		window.Title.Returns(Title);
		Workspace activeWorkspace = CreateWorkspace();
		PopulateWindowWorkspaceMap(root, window, activeWorkspace);

		FloatingWindowPlugin sut = new(ctx);
		sut.PreInitialize();
		sut.LoadState(SavedStateFor(Class, Title));
		AddWindowToSector(root, window);

		// When the same window turns up again.
		root.WindowSector.QueueEvent(new WindowAddedEventArgs { Window = window });
		root.WindowSector.DispatchEvents();

		// Then it is floating again without the user doing anything.
		sut.FloatingWindows.Should().Contain(window.Handle);
	}

	[Theory, AutoSubstituteData<StoreCustomization>]
	internal void LoadState_ADifferentTitleDoesNotFloat(IContext ctx, MutableRootSector root, IWindow window)
	{
		window.WindowClass.Returns(Class);
		window.Title.Returns("Something else entirely");
		Workspace activeWorkspace = CreateWorkspace();
		PopulateWindowWorkspaceMap(root, window, activeWorkspace);

		FloatingWindowPlugin sut = new(ctx);
		sut.PreInitialize();
		sut.LoadState(SavedStateFor(Class, Title));
		AddWindowToSector(root, window);

		root.WindowSector.QueueEvent(new WindowAddedEventArgs { Window = window });
		root.WindowSector.DispatchEvents();

		// The rule is the pair, so a different window of the same application stays docked.
		sut.FloatingWindows.Should().NotContain(window.Handle);
	}

	/// <summary>
	/// The plugin state a previous run would have written for one remembered window.
	/// </summary>
	private static JsonElement SavedStateFor(string windowClass, string title) =>
		JsonSerializer.SerializeToElement(
			new System.Text.Json.Nodes.JsonObject
			{
				["rules"] = new System.Text.Json.Nodes.JsonArray
				{
					new System.Text.Json.Nodes.JsonObject { ["window_class"] = windowClass, ["title"] = title },
				},
			}
		);
}
