using Aibou.Rendering.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderPreprocessorOptionalIncludeTests
{
    [Fact]
    public void EmptyVirtualInclude_IsOmittedWithoutChangingOtherSource()
    {
        var sources = new InMemoryShaderSourceProvider();
        var preprocessor = new ShaderPreprocessor(sources);

        string flattened = preprocessor.PreprocessSource(
            "Passes/OptionalHook.hlsl",
            "#include <AibouSurfaceModule>\nfloat4 MainVS() : SV_Position { return 0; }\n",
            virtualIncludes: new Dictionary<string, string> { ["AibouSurfaceModule"] = string.Empty },
            emitLineDirectives: false);

        Assert.DoesNotContain("AibouSurfaceModule", flattened, StringComparison.Ordinal);
        Assert.Contains("float4 MainVS()", flattened, StringComparison.Ordinal);
    }

    [Fact]
    public void MappedVirtualInclude_IsFlattenedAndTracked()
    {
        var sources = new InMemoryShaderSourceProvider();
        sources.SetSource("Generated/SurfaceModule.hlsl", "float3 Displace() { return 0.0; }\n");
        sources.SetSource("Aibou/VertexFactory.hlsli", "float3 Factory() { return Displace(); }\n");
        sources.SetSource("Passes/OptionalHook.hlsl", "#include <AibouSurfaceModule>\n#include \"../Aibou/VertexFactory.hlsli\"\n");
        var preprocessor = new ShaderPreprocessor(sources);

        string flattened = preprocessor.PreprocessWithDependencies(
            "Passes/OptionalHook.hlsl",
            defines: null,
            virtualIncludes: new Dictionary<string, string> { ["AibouSurfaceModule"] = "Generated/SurfaceModule.hlsl" },
            emitLineDirectives: false,
            out IReadOnlyCollection<string> dependencies);

        Assert.True(
            flattened.IndexOf("float3 Displace()", StringComparison.Ordinal) <
            flattened.IndexOf("float3 Factory()", StringComparison.Ordinal));
        Assert.Contains("Generated/SurfaceModule.hlsl", dependencies);
    }

    [Theory]
    [InlineData("Hlsl/Passes/ForwardMain.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/ForwardMain.wgsl", "VertexFactory")]
    [InlineData("Hlsl/Passes/Transparent.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/Transparent.wgsl", "VertexFactory")]
    [InlineData("Hlsl/Passes/DepthPrePass.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/DepthPrePass.wgsl", "VertexFactory")]
    [InlineData("Hlsl/Passes/ShadowCaster.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/ShadowCaster.wgsl", "VertexFactory")]
    [InlineData("Hlsl/Passes/RsmCaster.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/RsmCaster.wgsl", "VertexFactory")]
    [InlineData("Hlsl/Passes/Outline.hlsl", "VertexFactory")]
    [InlineData("Wgsl/Passes/Outline.wgsl", "VertexFactory")]
    public void GeneratedPasses_IncludeSurfaceModuleBeforeVertexFactory(string passPath, string factoryName)
    {
        var provider = new Aibou.Shaders.Generated.GeneratedShaderSourceProvider();

        Assert.True(provider.TryReadSource(passPath, out string source));
        int moduleInclude = source.IndexOf("#include <AibouSurfaceModule>", StringComparison.Ordinal);
        int vertexFactory = source.IndexOf(factoryName, StringComparison.Ordinal);

        Assert.True(moduleInclude >= 0, $"'{passPath}' has no AibouSurfaceModule include.");
        Assert.True(vertexFactory >= 0, $"'{passPath}' has no vertex factory dependency.");
        Assert.True(moduleInclude < vertexFactory, $"'{passPath}' includes the surface module after the vertex factory.");
    }
}
