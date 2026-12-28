using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>Shares lightweight material coverage evaluation across geometry and cutout passes.</summary>
[ShaderModule("Aibou/Coverage")]
internal static partial class CoverageModule
{
    /// <summary>Optional material coverage adjustment supplied by a shader surface.</summary>
    [ShaderExtern("Coverage", "Coverage")]
    internal static float Coverage(Float2 texCoord, float alpha) => alpha;

    /// <summary>Applies optional coverage and the material alpha cutoff.</summary>
    internal static float ApplyCoverageCutout(Float2 texCoord, float alpha)
    {
        if (ShaderDefines.IsDefined("AIBOU_COVERAGE"))
        {
            alpha = Coverage(texCoord, alpha);
        }

        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            if (drawConst.EmissiveCutoff.w > 0.001f && alpha < drawConst.EmissiveCutoff.w)
            {
                Discard();
            }
        }
        else if (ShaderDefines.IsDefined("AIBOU_COVERAGE"))
        {
            if (drawConst.EmissiveCutoff.w > 0.001f && alpha < drawConst.EmissiveCutoff.w)
            {
                Discard();
            }
        }

        return alpha;
    }

    /// <summary>Evaluates the standard base-color alpha and applies shared material coverage.</summary>
    internal static float ApplyBaseColorCoverageCutout(Float2 texCoord)
    {
        float alpha = drawConst.BaseColor.w * AibouSampleBaseColorTexture(texCoord).w;
        return ApplyCoverageCutout(texCoord, alpha);
    }
}
