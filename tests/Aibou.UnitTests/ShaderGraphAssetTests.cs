using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Nodes;
using Aibou.Rhi.Materials;
using Aibou.Rhi.Shaders.Graph;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderGraphAssetTests
{
    private static ShaderGraph BuildGraph()
    {
        var builder = new ShaderGraphBuilder("Game/Painted");
        Expr<Vector3> albedo = builder.Sample("BaseColor", builder.Uv0()).Rgb;
        Expr<float> roughness = builder.Param("Roughness", 0.42f);
        builder.Surface(albedo: albedo, roughness: roughness);
        return builder.Build();
    }

    [Fact]
    public void AssetCodec_RoundTripsGraphParametersTextureSlotsAndDependenciesDeterministically()
    {
        ShaderGraph graph = BuildGraph();
        var asset = ShaderGraphAsset.Create(
            "game:surface/painted",
            graph,
            [
                new ShaderGraphDependency("game:textures/base", "Textures/Base.png", "BaseColor"),
                new ShaderGraphDependency("game:shader/include", "Shaders/Shared.hlsli"),
            ],
            "Shaders/Graphs/Painted.json");

        string encoded = ShaderGraphAssetCodec.Serialize(asset);
        string encodedAgain = ShaderGraphAssetCodec.Serialize(ShaderGraphAsset.Create(
            "game:surface/painted",
            graph,
            asset.Dependencies.Reverse(),
            "Shaders/Graphs/Painted.json"));
        ShaderGraphAsset replay = ShaderGraphRuntime.Load(encoded);

        Assert.Equal(encoded, encodedAgain);
        Assert.Equal(asset.AssetId, replay.AssetId);
        Assert.Equal(asset.LogicalPath, replay.LogicalPath);
        Assert.Equal(graph.ContentHash, replay.Graph.ContentHash);
        Assert.Equal(graph.Parameters.Select(ParameterTuple), replay.Parameters.Select(ParameterTuple));
        Assert.Equal(
            asset.Dependencies.Select(dependency => (dependency.AssetId, dependency.LogicalPath, dependency.ParameterName)),
            replay.Dependencies.Select(dependency => (dependency.AssetId, dependency.LogicalPath, dependency.ParameterName)));

        ShaderGraphCompilation cooked = ShaderGraphCooker.Compile(asset, ShaderGraphTestEmitters.CreateHlslEmitter(), new Aibou.Rhi.WebGpu.WgslGraphEmitter());
        ShaderGraphCompilation replayed = ShaderGraphCooker.Compile(encoded, ShaderGraphTestEmitters.CreateHlslEmitter(), new Aibou.Rhi.WebGpu.WgslGraphEmitter());
        Assert.Equal(cooked.Hlsl, replayed.Hlsl);
        Assert.Equal(cooked.Wgsl, replayed.Wgsl);
    }

    [Fact]
    public void AssetCodec_RejectsSchemaAndResolvedParameterTableTampering()
    {
        string encoded = ShaderGraphAssetCodec.Serialize(ShaderGraphAsset.Create("game:surface/painted", BuildGraph()));
        JsonObject json = JsonNode.Parse(encoded)!.AsObject();
        json["schemaVersion"] = ShaderGraphAssetCodec.CurrentSchemaVersion + 1;
        Assert.Equal("AIBOU_GRAPH_UNSUPPORTED_VERSION", Assert.Throws<ShaderGraphAssetException>(() => ShaderGraphAssetCodec.Deserialize(json.ToJsonString())).Code);

        json = JsonNode.Parse(encoded)!.AsObject();
        json["parameters"]![0]!["customOffset"] = 12;
        Assert.Equal("AIBOU_GRAPH_INVALID_ASSET", Assert.Throws<ShaderGraphAssetException>(() => ShaderGraphAssetCodec.Deserialize(json.ToJsonString())).Code);
    }

    [Fact]
    public void AssetCreation_RejectsInvalidTextureDependencyBindings()
    {
        ShaderGraph graph = BuildGraph();

        Assert.Throws<ShaderGraphAssetException>(() => ShaderGraphAsset.Create(
            "game:surface/painted",
            graph,
            [new ShaderGraphDependency("game:textures/base", "Textures/Base.png", "Missing")]));
        Assert.Throws<ShaderGraphAssetException>(() =>
            new ShaderGraphDependency("game:textures/base", "Textures/../Base.png"));
    }

    [Fact]
    public void AssetCreation_ReportsOversizedRuntimeOnlyGraphs()
    {
        var nodes = new ShaderNode[ShaderGraphAssetCodec.MaxNodeCount + 1];
        for (int i = 0; i < nodes.Length - 1; i++)
        {
            nodes[i] = new ShaderNode(new ShaderNodeId(i), ShaderNodeKind.Constant, ShaderValueType.Float, inlineConstant: new Vector4(1f));
        }
        ImmutableArray<ShaderPort> outputInputs = Enumerable.Repeat(ShaderPort.None, ShaderGraph.SurfaceFieldCount).ToImmutableArray();
        outputInputs = outputInputs.SetItem(0, new ShaderPort(new ShaderNodeId(0)));
        nodes[^1] = new ShaderNode(new ShaderNodeId(nodes.Length - 1), ShaderNodeKind.OutputSurface, ShaderValueType.Void, outputInputs);
        ShaderGraph oversized = ShaderGraph.Create("Game/Oversized", nodes);

        bool created = ShaderGraphAssetCodec.TryCreate("game:surface/oversized", oversized, out ShaderGraphAsset? asset, out ShaderGraphAssetDiagnostic? diagnostic);

        Assert.False(created);
        Assert.Null(asset);
        Assert.Equal("AIBOU_GRAPH_RUNTIME_ONLY", diagnostic!.Code);
        Assert.True(diagnostic.IsRuntimeOnly);
    }

    private static (string Name, ShaderValueType Type, Vector4 Default, int Offset, MaterialTextureSlot? Slot) ParameterTuple(ShaderGraphParameter parameter) =>
        (parameter.Name, parameter.ValueType, parameter.DefaultValue, parameter.CustomOffset, parameter.TextureSlot);
}
