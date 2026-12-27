using System.Diagnostics.CodeAnalysis;
using Aibou.Rendering.Shaders;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;

namespace Aibou.UnitTests;

internal static class ShaderGraphTestEmitters
{
    internal static ShaderGraphCompilation Compile(ShaderGraph graph) =>
        ShaderGraphCompiler.Compile(graph, CreateHlslEmitter(), new WgslGraphEmitter());

    internal static BuiltInShaderSources WgslSources => new(new WgslGraphEmitter());

    [SuppressMessage("Interoperability", "CA1416", Justification = "HlslGraphEmitter performs platform-independent managed shader source generation.")]
    internal static IShaderGraphEmitter CreateHlslEmitter() => new HlslGraphEmitter();
}
