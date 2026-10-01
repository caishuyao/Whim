using AutoFixture;
using FluentAssertions;
using NSubstitute;
using Whim.TestUtils;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Xunit;

namespace Whim.SliceLayout.Tests;

public class SliceLayoutCommandsCustomization : ICustomization
{
	public void Customize(IFixture fixture)
	{
		ISliceLayoutPlugin plugin = fixture.Freeze<ISliceLayoutPlugin>();
		plugin.Name.Returns("whim.slicelayout");
		plugin.HeapStackCellCount.Returns(SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth));
	}
}

public class SliceLayoutCommandsTests
{
	private static ICommand CreateSut(ISliceLayoutPlugin plugin, string id) =>
		new PluginCommandsTestUtils(new SliceLayoutCommands(plugin)).GetCommand(id);

	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(
		"whim.slicelayout.set_insertion_type.swap",
		WindowInsertionType.Swap
	)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(
		"whim.slicelayout.set_insertion_type.rotate",
		WindowInsertionType.Rotate
	)]
	[Theory]
	public void SetInsertionTypeCommands(
		string commandId,
		WindowInsertionType windowInsertionType,
		ISliceLayoutPlugin plugin
	)
	{
		// Given
		ICommand command = CreateSut(plugin, commandId);

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).WindowInsertionType = windowInsertionType;
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void PromoteWindowInStack(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.window.promote");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).PromoteWindowInStack();
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void DemoteWindowInStack(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.window.demote");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).DemoteWindowInStack();
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void PromoteFocusInStack(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.focus.promote");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).PromoteFocusInStack();
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void DemoteFocusInStack(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.focus.demote");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).DemoteFocusInStack();
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void CycleWindowInStack(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.window.cycle");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).CycleWindowInStack();
	}

	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void CycleFocusInStackReverse(ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, "whim.slicelayout.window.cycle.reverse");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).CycleFocusInStackReverse();
	}

	/// <summary>
	/// One move command per cell, so that each cell can have its own keybind. The cell's index has to
	/// reach the plugin through the command, because a command's callback takes no arguments.
	/// </summary>
	[Theory]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(0)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(1)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(2)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(3)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(4)]
	public void MoveWindowToCell(int cellIndex, ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, $"whim.slicelayout.window.move_to_cell.{cellIndex}");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).MoveWindowToCell(cellIndex);
	}

	[Theory]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(0)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(1)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(2)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(3)]
	[InlineAutoSubstituteData<SliceLayoutCommandsCustomization>(4)]
	public void SwapWindowWithCell(int cellIndex, ISliceLayoutPlugin plugin)
	{
		// Given
		ICommand command = CreateSut(plugin, $"whim.slicelayout.window.swap_with_cell.{cellIndex}");

		// When
		command.TryExecute();

		// Then
		plugin.Received(1).SwapWindowWithCell(cellIndex);
	}

	/// <summary>
	/// The number of cell commands follows the layout's cell count, so a deeper
	/// <c>max_depth</c> in the config brings its own commands along.
	/// </summary>
	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void CellCommands_AreRegisteredForEveryCell(ISliceLayoutPlugin plugin)
	{
		// Given
		int cellCount = SliceLayouts.GetHeapStackCellCount(SliceLayouts.HeapStackDefaultDepth);

		// When
		SliceLayoutCommands sut = new(plugin);

		// Then - the six original commands, the two cycle commands, the cell outline toggle,
		// and a move and a swap command for each of the cells.
		sut.Commands.Should().HaveCount(9 + (2 * cellCount));

		// The deepest cell is addressable, which is what makes a deeper max_depth usable.
		sut.Commands.Select(c => c.Id).Should().Contain($"whim.slicelayout.window.move_to_cell.{cellCount - 1}");
		sut.Commands.Select(c => c.Id).Should().Contain($"whim.slicelayout.window.swap_with_cell.{cellCount - 1}");
	}

	/// <summary>
	/// Only the two cycle commands ship with a keybind. A bare letter would be swallowed by the
	/// layout instead of reaching the application the user is typing in, so every other command is
	/// left for the user to bind.
	/// </summary>
	[Theory]
	[AutoSubstituteData<SliceLayoutCommandsCustomization>]
	public void OnlyTheCycleCommandsHaveADefaultKeybind(ISliceLayoutPlugin plugin)
	{
		// Given
		SliceLayoutCommands sut = new(plugin);

		// Then
		Dictionary<string, IKeybind> keybinds = sut.Keybinds.ToDictionary(k => k.commandId, k => k.keybind);

		keybinds.Should().HaveCount(2);

		keybinds["whim.slicelayout.window.cycle"].Mods.Should().Equal(VIRTUAL_KEY.VK_LCONTROL);
		keybinds["whim.slicelayout.window.cycle"].Key.Should().Be(VIRTUAL_KEY.VK_W);

		keybinds["whim.slicelayout.window.cycle.reverse"]
			.Mods.Should()
			.Equal(VIRTUAL_KEY.VK_LCONTROL, VIRTUAL_KEY.VK_LSHIFT);
		keybinds["whim.slicelayout.window.cycle.reverse"].Key.Should().Be(VIRTUAL_KEY.VK_W);
	}

	[Fact]
	public void ToggleCellOutlines_FlipsThePluginsSetting()
	{
		// Given a plugin whose outlines are off.
		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();
		plugin.ShowCellOutlines.Returns(false);
		SliceLayoutCommands sut = new(plugin);

		// When the command runs.
		sut.Commands.Single(c => c.Id == ".window.toggle_cell_outlines").TryExecute().Should().BeTrue();

		// Then the outlines turn on. The callback flips whatever the plugin currently holds rather
		// than assigning a constant, so the command works as a toggle from the command palette too.
		plugin.Received().ShowCellOutlines = true;
	}

	[Fact]
	public void ToggleCellOutlines_IsRegisteredWithoutAKeybind()
	{
		ISliceLayoutPlugin plugin = Substitute.For<ISliceLayoutPlugin>();

		SliceLayoutCommands sut = new(plugin);

		// The outlines are a preference, so the command exists but leaves the keyboard alone.
		sut.Commands.Select(c => c.Id).Should().Contain(".window.toggle_cell_outlines");
		sut.Keybinds.Select(k => k.commandId).Should().NotContain("whim.slicelayout.window.toggle_cell_outlines");
	}
}
