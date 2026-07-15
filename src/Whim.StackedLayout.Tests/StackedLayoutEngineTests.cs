using FluentAssertions;
using NSubstitute;
using Whim.SliceLayout;
using Xunit;

namespace Whim.StackedLayout.Tests;

public class StackedLayoutEngineTests
{
	private readonly IContext _context;
	private readonly IStackedLayoutPlugin _plugin;
	private readonly LayoutEngineIdentity _identity;

	public StackedLayoutEngineTests()
	{
		_context = Substitute.For<IContext>();
		_plugin = Substitute.For<IStackedLayoutPlugin>();
		_identity = new LayoutEngineIdentity();
	}

	[Fact]
	public void Create_DefaultValues()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);

		// When
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);

		// Then
		engine.Name.Should().Be("Stacked");
		engine.Count.Should().Be(0);
		engine.GetFirstWindow().Should().BeNull();
	}

	[Fact]
	public void AddWindow_AddsWindow()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();

		// When
		ILayoutEngine newEngine = engine.AddWindow(window);

		// Then
		newEngine.Count.Should().Be(1);
		newEngine.ContainsWindow(window).Should().BeTrue();
	}

	[Fact]
	public void AddWindow_DoesNotAddDuplicate()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);

		// When
		ILayoutEngine newEngine = engine.AddWindow(window);

		// Then
		newEngine.Count.Should().Be(1);
	}

	[Fact]
	public void RemoveWindow_RemovesWindow()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);

		// When
		ILayoutEngine newEngine = engine.RemoveWindow(window);

		// Then
		newEngine.Count.Should().Be(0);
		newEngine.ContainsWindow(window).Should().BeFalse();
	}

	[Fact]
	public void ContainsWindow_WhenNotAdded_ReturnsFalse()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();

		// When & Then
		engine.ContainsWindow(window).Should().BeFalse();
	}

	[Fact]
	public void GetFirstWindow_WhenEmpty_ReturnsNull()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);

		// When & Then
		engine.GetFirstWindow().Should().BeNull();
	}

	[Fact]
	public void GetFirstWindow_WhenHasWindows_ReturnsFirst()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window1 = Substitute.For<IWindow>();
		IWindow window2 = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window1);
		engine = (StackedLayoutEngine)engine.AddWindow(window2);

		// When
		IWindow? firstWindow = engine.GetFirstWindow();

		// Then
		firstWindow.Should().Be(window1);
	}

	[Fact]
	public void DoLayout_WhenEmpty_ReturnsEmpty()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IRectangle<int> rectangle = new Rectangle<int>(0, 0, 1000, 500);
		IMonitor monitor = Substitute.For<IMonitor>();

		// When
		IEnumerable<IWindowState> windowStates = engine.DoLayout(rectangle, monitor);

		// Then
		windowStates.Should().BeEmpty();
	}

	[Fact]
	public void DoLayout_WithWindows_ReturnsVisibleWindows()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window1 = Substitute.For<IWindow>();
		IWindow window2 = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window1);
		engine = (StackedLayoutEngine)engine.AddWindow(window2);

		IRectangle<int> rectangle = new Rectangle<int>(0, 0, 1000, 500);
		IMonitor monitor = Substitute.For<IMonitor>();

		// When
		IWindowState[] windowStates = engine.DoLayout(rectangle, monitor).ToArray();

		// Then
		windowStates.Should().NotBeEmpty();
		windowStates.Should().Contain(ws => ws.Window == window1 || ws.Window == window2);
	}

	[Fact]
	public void MinimizeWindowStart_WhenWindowExists_MinimizesIt()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);

		// When
		ILayoutEngine newEngine = engine.MinimizeWindowStart(window);

		// Then
		newEngine.Count.Should().Be(0);
		newEngine.ContainsWindow(window).Should().BeTrue();
	}

	[Fact]
	public void MinimizeWindowEnd_WhenWindowExists_RestoresIt()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);
		engine = (StackedLayoutEngine)engine.MinimizeWindowStart(window);

		// When
		ILayoutEngine newEngine = engine.MinimizeWindowEnd(window);

		// Then
		newEngine.Count.Should().Be(1);
		newEngine.ContainsWindow(window).Should().BeTrue();
	}

	[Fact]
	public void PerformCustomAction_WithStackAction_StacksWindow()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);

		_plugin.StackWindowActionName.Returns("whim.stacked_layout.stack.window");

		LayoutEngineCustomAction<IWindow> action = new()
		{
			Name = "whim.stacked_layout.stack.window",
			Window = window,
			Payload = window,
		};

		// When
		ILayoutEngine newEngine = engine.PerformCustomAction(action);

		// Then
		newEngine.Should().NotBeNull();
	}

	[Fact]
	public void PerformCustomAction_WithUnknownAction_ReturnsSameEngine()
	{
		// Given
		ParentArea rootArea = new(
			isRow: true,
			(0.25, new StackedArea(maxCapacity: 2)),
			(0.5, new StackedArea(maxCapacity: 1)),
			(0.25, new StackedArea(maxCapacity: 0))
		);
		StackedLayoutEngine engine = new(_context, _plugin, _identity, rootArea);
		IWindow window = Substitute.For<IWindow>();
		engine = (StackedLayoutEngine)engine.AddWindow(window);

		LayoutEngineCustomAction<IWindow> action = new()
		{
			Name = "unknown.action",
			Window = window,
			Payload = window,
		};

		// When
		ILayoutEngine newEngine = engine.PerformCustomAction(action);

		// Then
		newEngine.Should().BeSameAs(engine);
	}
}
