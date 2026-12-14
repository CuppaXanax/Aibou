using Aibou.Shaders;

namespace Aibou.Drawing.Gpu;

/// <summary>Provides language-neutral generated drawing shader modules.</summary>
public static class DrawingShaders
{
    /// <summary>Gets the generated drawing fill module.</summary>
    public static GeneratedShaderModule Fill => DrawingFillShader.Module;

    /// <summary>Gets a module artifact by its language-neutral enum value.</summary>
    public static bool TryGetArtifact(GeneratedShaderModule module, ShaderLanguage language, out GeneratedShaderArtifact? artifact)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.TryGetArtifact(language, out artifact);
    }
}
