using Aibou.Rendering.Shaders;
using Aibou.RHI.Shaders.Graph;

static void RegisterRuntimeGraph(ShaderLibrary library, ShaderGraph graph) =>
    library.RegisterShaderGraph(graph);

Console.WriteLine(nameof(RegisterRuntimeGraph));
