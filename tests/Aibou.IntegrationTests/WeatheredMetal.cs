using System.Numerics;
using Aibou.Rendering.Authoring;

namespace Aibou.IntegrationTests;

[AibouMaterial]
internal partial struct WeatheredMetal
{
    public Texture2D Albedo;
    public Texture2D RustMask;
    public Texture2D DetailNormal;
    public MaterialSampler Sampler;
    public MaterialBuffer<Vector4> Palette;
    public float Weathering;

    public readonly Surface Evaluate(SurfaceInput input)
    {
        Vector4 n = DetailNormal.Sample(input.UV, Sampler);
        var normal = new Vector3(n.X, n.Y, n.Z) * 2 - Vector3.One;
        var steel = new Surface(Albedo.Sample(input.UV, Sampler), 0.85f, 0.35f, normal);
        var rust = new Surface(Palette.Data[0], 0.05f, 0.9f, normal);
        return Surface.Blend(steel, rust, RustMask.Sample(input.UV, Sampler).X * Weathering);
    }
}
