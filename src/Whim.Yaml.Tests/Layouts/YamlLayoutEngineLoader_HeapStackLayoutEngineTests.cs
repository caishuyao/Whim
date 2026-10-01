using FluentAssertions;
using NSubstitute;
using Whim.SliceLayout;
using Whim.TestUtils;
using Xunit;

namespace Whim.Yaml.Tests;

public class YamlLayoutEngineLoader_HeapStackLayoutEngineTests
{
	public static TheoryData<string, uint, bool> HeapStackConfig =>
		new()
		{
			{
				"""
					layout_engines:
					  entries:
					    - type: heap_stack
					      max_depth: 3
					""",
				3u,
				true
			},
			{
				"""
					{
						"layout_engines": {
							"entries": [
								{
									"type": "heap_stack",
									"max_depth": 3
								}
							]
						}
					}
					""",
				3u,
				false
			},
			{
				"""
					layout_engines:
					  entries:
					    - type: heap_stack
					""",
				SliceLayouts.HeapStackDefaultDepth,
				true
			},
		};

	[Theory, MemberAutoSubstituteData<YamlLoaderCustomization>(nameof(HeapStackConfig))]
	public void Load_HeapStackLayoutEngine(
		string config,
		uint maxDepth,
		bool isYaml,
		IContext ctx,
		ISliceLayoutPlugin plugin
	)
	{
		// Given a valid config with the heap stack layout engine
		ctx.PluginManager.LoadedPlugins.Returns([]);
		YamlLoaderTestUtils.SetupFileConfig(ctx, config, isYaml);

		// When loading the layout engine
		bool result = YamlLoader.Load(ctx, showErrorWindow: false);

		// Then the layout engine is loaded, with the requested depth
		Assert.True(result);

		ILayoutEngine[] engines = YamlLoaderTestUtils.GetLayoutEngines(ctx)!;
		Assert.Single(engines);
		SliceLayouts
			.CreateHeapStackLayout(ctx, plugin, engines[0].Identity, maxDepth)
			.Should()
			.BeEquivalentTo(engines[0]);
	}

	/// <summary>
	/// The plugin registers a move and a swap command per cell, so it has to be told the cell count
	/// while the config is being read - before any layout engine exists.
	/// </summary>
	[Theory, MemberAutoSubstituteData<YamlLoaderCustomization>(nameof(HeapStackConfig))]
	public void Load_HeapStackLayoutEngine_SetsThePluginCellCount(
		string config,
		uint maxDepth,
		bool isYaml,
		IContext ctx
	)
	{
		// Given a valid config with the heap stack layout engine
		ctx.PluginManager.LoadedPlugins.Returns([]);
		YamlLoaderTestUtils.SetupFileConfig(ctx, config, isYaml);

		// When loading the layout engine
		bool result = YamlLoader.Load(ctx, showErrorWindow: false);

		// Then the plugin which was registered was told how many cells to register commands for.
		// The loader creates that plugin itself when it isn't loaded yet, so the cell count ends up
		// on it rather than on the substitute.
		Assert.True(result);
		ctx.PluginManager.ReceivedCalls()
			.Where(c => c.GetMethodInfo().Name == "AddPlugin")
			.Select(c => (ISliceLayoutPlugin)c.GetArguments()[0])
			.Should()
			.ContainSingle(p => p.HeapStackCellCount == SliceLayouts.GetHeapStackCellCount(maxDepth));
	}

	public static TheoryData<string, bool> InvalidConfig =>
		new()
		{
			// max_depth below the range.
			{
				"""
					layout_engines:
					  entries:
					    - type: heap_stack
					      max_depth: 0
					""",
				true
			},
			// max_depth above the range.
			{
				"""
					layout_engines:
					  entries:
					    - type: heap_stack
					      max_depth: 7
					""",
				true
			},
			// An unknown property.
			{
				"""
					layout_engines:
					  entries:
					    - type: heap_stack
					      columns: [2, 1, 0]
					""",
				true
			},
		};

	[Theory, MemberAutoSubstituteData<YamlLoaderCustomization>(nameof(InvalidConfig))]
	public void Load_InvalidHeapStackLayoutEngine(string config, bool isYaml, IContext ctx)
	{
		// Given a config with an out of range max_depth
		ctx.PluginManager.LoadedPlugins.Returns([]);
		YamlLoaderTestUtils.SetupFileConfig(ctx, config, isYaml);

		// When loading the layout engine
		bool result = YamlLoader.Load(ctx, showErrorWindow: false);

		// Then the layout engine is not loaded
		Assert.True(result);
		ILayoutEngine[]? engines = YamlLoaderTestUtils.GetLayoutEngines(ctx);
		Assert.Null(engines);
	}
}
