using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.WebGpu;

namespace Aibou.UnitTests;

internal static class ShaderGraphTestEmitters
{
    internal static ShaderGraphCompilation Compile(ShaderGraph graph) =>
        ShaderGraphCompiler.Compile(graph, new HlslGraphEmitter(), new WgslGraphEmitter());

    internal static BuiltInShaderSources WgslSources => new(new WgslGraphEmitter());
}
