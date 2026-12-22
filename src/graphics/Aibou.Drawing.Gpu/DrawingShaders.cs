using Aibou.Shaders;

namespace Aibou.Drawing.Gpu;

/// <summary>Provides language-neutral generated drawing shader modules.</summary>
public static class DrawingShaders
{
    /// <summary>Gets the generated drawing fill module.</summary>
    public static GeneratedShaderModule Fill => DrawingFillShader.Module;
}
