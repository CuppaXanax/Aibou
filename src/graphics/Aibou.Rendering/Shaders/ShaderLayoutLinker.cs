using Aibou.RHI;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>Links the resource declarations reachable from a single program.</summary>
public static class ShaderLayoutLinker
{
    /// <summary>Gets the layout of the declared entries before any device-specific fallback.</summary>
    public static RHIShaderLayout CreateShaderLayout(this GeneratedShaderModule module, ShaderProgramReference program)
    {
        var resolved = ShaderProgramContractResolver.ResolveProgram(module, program);
        return ShaderResourceLayout.Link(ShaderProgramContractResolver.GetContract(module), resolved.Entries);
    }

    internal static RHIShaderLayout CreateSelectedLayout(this GeneratedShaderModule module, params string[] entryPoints) =>
        ShaderResourceLayout.Link(ShaderProgramContractResolver.GetContract(module),
            Array.ConvertAll(entryPoints, name => module.FindEntry(name)
                ?? throw new InvalidOperationException($"Unknown entry '{module.Name}.{name}'.")));
}
