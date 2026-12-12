using System.Numerics;
using Aibou.Rendering.Shaders.Graph;

namespace Aibou.UnitTests;

/// <summary>
/// Provides shader graphs shared by the unit and integration tests.
/// </summary>
public static class ShaderGraphTestGraphs
{
    /// <summary>
    /// Builds a graph that references every <see cref="ShaderNodeKind"/>.
    /// </summary>
    public static ShaderGraph BuildKitchenSink()
    {
        var g = new ShaderGraphBuilder("Test/KitchenSink");
        Expr<Vector2> uv = g.Uv0();
        Expr<Vector3> pos = g.WorldPos();
        Expr<Vector3> n = g.WorldNormal();
        Expr<Vector3> v = g.ViewDir();
        Expr<float> t = g.Time();
        Expr<Vector4> baseTex = g.Sample("BaseColor", uv);
        Expr<Vector3> mapped = g.NormalMap("Normal", uv, g.MaterialNormalScale());
        Expr<Vector4> mr = g.Sample("MetalRough", uv);
        Expr<Vector4> em = g.Sample("Emissive", uv);
        Expr<float> scale = g.Param("Scale", 2f);

        Expr<float> noise = g.Noise3D(pos * scale) + g.Fbm3D(pos + t, octaves: 3);
        Expr<float> waves = g.Sin(t) * g.Cos(t) - g.Abs(noise) / g.Sqrt(scale);
        Expr<Vector2> cell = g.Floor(uv * scale) + g.Frac(uv.Yx);
        Expr<float> checker = g.Step(0.5f, g.Frac((cell.X + cell.Y) * 0.5f));
        Expr<Vector3> r = g.Reflect(-v, n) + g.Refract(-v, n, 0.66f) + g.Cross(n, v);
        Expr<float> facing = g.Dot(g.Normalize(r), n) + g.Length(r);
        Expr<Vector3> film = g.ThinFilm(g.Param("Thickness", 400f), g.Saturate(g.Dot(n, v)));
        Expr<Vector3> albedo = g.Lerp(baseTex.Rgb * g.MaterialBaseColor().Rgb, film, checker);
        Expr<float> rough = g.Smoothstep(0f, 1f, g.Clamp(mr.G + waves, 0.04f, 1f));
        Expr<float> metal = g.Min(g.Max(mr.B * g.MaterialMetallic(), 0f), 1f);
        Expr<float> fres = g.Fresnel(g.Pow(scale, 1.5f));
        Expr<Vector3> emissive = g.Float3(em.R, em.G, em.B) * g.MaterialEmissive() * fres
            + g.Float4(g.VertexColor().Xyz, facing).Xyz * g.OneMinus(g.MaterialRoughness());

        Expr<Vector3> direct = g.SurfaceBaseColor() * g.LightColor() *
            g.Saturate(g.Dot(g.SurfaceNormal(), g.LightDir())) * g.ShadowFactor()
            + g.SurfaceEmissive() + g.SurfaceShadeColor() * g.SurfaceRoughness()
            + g.LocalLightsPbr() + g.LocalLightsToon()
            + g.Sample("Ramp", g.Uv1()).Rgb * g.Saturate(g.SceneDepth() + g.FragmentDepth())
            + g.VertexColor().Rgb * g.ScreenUv().X;
        Expr<Vector3> indirect = g.AmbientIrradiance() * g.SurfaceOcclusion()
            + g.SurfaceRimColor() * g.SurfaceMetallic();
        g.CustomLighting(direct, indirect);

        g.Surface(
            albedo: albedo,
            alpha: g.Constant(1f),
            normal: mapped,
            metallic: metal,
            roughness: rough,
            occlusion: g.MaterialOcclusion(),
            emissive: emissive,
            shadeColor: g.MaterialShadeColor() * g.Float3(g.Float2(waves, 0.5f), 1f),
            rimColor: g.MaterialRimColor());
        return g.Build();
    }
}
