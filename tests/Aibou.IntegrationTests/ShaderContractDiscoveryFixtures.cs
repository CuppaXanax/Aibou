using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("DiscoveryTemplate", Template = true)]
internal static partial class DiscoveryTemplateShader
{
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static Float4 MainPS() => new(1.0f, 1.0f, 1.0f, 1.0f);
}

[ShaderModule("Discovery/LibraryInclude")]
internal static partial class DiscoveryLibraryInclude
{
    public static float Add(float left, float right) => left + right;
}

[ShaderModule]
internal static partial class DiscoveryInlineLibrary
{
    static DiscoveryInlineLibrary()
    {
        AppContext.SetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed", true);
    }

    public static float Multiply(float left, float right) => left * right;
}

[AibouShader("Cooker/TypedSurface")]
[ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
[SurfaceParameter("finishRoughness", 0, 0.75f)]
[SurfaceParameter("tint", 1, 1f, 0.5f, 0.25f, 1f)]
internal static partial class CookerTypedSurfaceShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        Float4 texel = SurfaceResources.SampleCustom0(input.TexCoord);
        output.BaseColor = input.BaseColor * new Float3(texel.x, texel.y, texel.z);
        return output;
    }
}
