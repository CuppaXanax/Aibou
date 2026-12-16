using System.Diagnostics.CodeAnalysis;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.WebGpu;

namespace Aibou.UnitTests;

internal static class ShaderGraphTestEmitters
{
    internal static ShaderGraphCompilation Compile(ShaderGraph graph) =>
        ShaderGraphCompiler.Compile(graph, CreateHlslEmitter(), new WgslGraphEmitter());

    internal static BuiltInShaderSources WgslSources => new(new WgslGraphEmitter());

    [SuppressMessage("Interoperability", "CA1416", Justification = "HlslGraphEmitter performs platform-independent managed shader source generation.")]
    internal static IShaderGraphEmitter CreateHlslEmitter() => new HlslGraphEmitter();
}
