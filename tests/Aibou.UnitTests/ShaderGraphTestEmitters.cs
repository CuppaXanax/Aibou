using System.Runtime.CompilerServices;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.WebGpu;

namespace Aibou.UnitTests;

internal static class ShaderGraphTestEmitters
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        BuiltInShaders.ConfigureGraphEmitter(new HlslGraphEmitter());
        BuiltInShaders.ConfigureGraphEmitter(new WgslGraphEmitter());
    }

    internal static ShaderGraphCompilation Compile(ShaderGraph graph) =>
        ShaderGraphCompiler.Compile(graph, new HlslGraphEmitter(), new WgslGraphEmitter());
}
