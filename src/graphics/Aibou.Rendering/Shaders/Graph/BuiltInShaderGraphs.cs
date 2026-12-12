using System.Numerics;
using Aibou.Rendering.Shaders;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Provides the shader graphs that define the built-in material templates.
/// </summary>
/// <remarks>
/// <see cref="ShaderLibrary"/> compiles these graphs with <see cref="ShaderGraphCompiler"/> to produce the HLSL and WGSL surfaces of
/// <see cref="ShaderLibrary.StandardTemplateName"/>, <see cref="ShaderLibrary.MToonTemplateName"/> and
/// <see cref="ShaderLibrary.UnlitTemplateName"/>. Texture colors are decoded from sRGB with a 2.2 power curve.
/// </remarks>
public static class BuiltInShaderGraphs
{
    /// <summary>
    /// Creates the metallic-roughness physically based surface graph.
    /// </summary>
    /// <returns>A graph that reads the <c>BaseColor</c>, <c>Normal</c>, <c>MetalRough</c> (metallic in blue, roughness in green)
    /// and <c>Emissive</c> texture slots and the standard material factors.</returns>
    public static ShaderGraph StandardPbr()
    {
        var g = new ShaderGraphBuilder(ShaderLibrary.StandardTemplateName);
        Expr<Vector2> uv = g.Uv0();
        Expr<Vector4> baseFactor = g.MaterialBaseColor();
        Expr<Vector4> baseTex = g.Sample("BaseColor", uv);
        Expr<Vector4> metalRough = g.Sample("MetalRough", uv);
        Expr<Vector4> emissiveTex = g.Sample("Emissive", uv);

        g.Surface(
            albedo: DecodeSrgb(g, baseTex.Rgb) * baseFactor.Rgb,
            alpha: baseFactor.A * baseTex.A,
            normal: g.NormalMap("Normal", uv, g.MaterialNormalScale()),
            metallic: g.Saturate(g.MaterialMetallic() * metalRough.B),
            roughness: g.Clamp(g.MaterialRoughness() * metalRough.G, 0.04f, 1f),
            occlusion: g.Saturate(g.MaterialOcclusion()),
            emissive: g.MaterialEmissive() * DecodeSrgb(g, emissiveTex.Rgb));
        return g.Build();
    }

    /// <summary>
    /// Creates the toon surface graph.
    /// </summary>
    /// <returns>A graph that reads the <c>BaseColor</c>, <c>Normal</c> and <c>Emissive</c> texture slots, tints the shade color by
    /// the base texture, and masks the rim color with the green channel of the <c>MetalRough</c> slot.</returns>
    public static ShaderGraph MToon()
    {
        var g = new ShaderGraphBuilder(ShaderLibrary.MToonTemplateName);
        Expr<Vector2> uv = g.Uv0();
        Expr<Vector4> baseFactor = g.MaterialBaseColor();
        Expr<Vector4> baseTex = g.Sample("BaseColor", uv);
        Expr<Vector3> baseLinear = DecodeSrgb(g, baseTex.Rgb);
        Expr<Vector4> rimMask = g.Sample("MetalRough", uv);
        Expr<Vector4> emissiveTex = g.Sample("Emissive", uv);

        g.Surface(
            albedo: baseLinear * baseFactor.Rgb,
            alpha: baseFactor.A * baseTex.A,
            normal: g.NormalMap("Normal", uv, g.MaterialNormalScale()),
            occlusion: g.Saturate(g.MaterialOcclusion()),
            emissive: g.MaterialEmissive() * DecodeSrgb(g, emissiveTex.Rgb),
            shadeColor: g.MaterialShadeColor() * baseLinear,
            rimColor: g.MaterialRimColor() * rimMask.G);
        return g.Build();
    }

    /// <summary>
    /// Creates the unlit surface graph.
    /// </summary>
    /// <returns>A graph that reads the <c>BaseColor</c> and <c>Emissive</c> texture slots.</returns>
    public static ShaderGraph Unlit()
    {
        var g = new ShaderGraphBuilder(ShaderLibrary.UnlitTemplateName);
        Expr<Vector2> uv = g.Uv0();
        Expr<Vector4> baseFactor = g.MaterialBaseColor();
        Expr<Vector4> baseTex = g.Sample("BaseColor", uv);
        Expr<Vector4> emissiveTex = g.Sample("Emissive", uv);

        g.Surface(
            albedo: DecodeSrgb(g, baseTex.Rgb) * baseFactor.Rgb,
            alpha: baseFactor.A * baseTex.A,
            emissive: g.MaterialEmissive() * DecodeSrgb(g, emissiveTex.Rgb));
        return g.Build();
    }

    private static Expr<Vector3> DecodeSrgb(ShaderGraphBuilder g, Expr<Vector3> encoded) => g.Pow(g.Max(encoded, 0f), 2.2f);
}
