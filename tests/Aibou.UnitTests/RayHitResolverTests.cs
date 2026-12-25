using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RayHitResolverTests
{
    [Fact]
    public void TryResolve_InterpolatesHitAttributesAndOrientsTwoSidedBackfaces()
    {
        RayTriangle triangle = CreateTriangle(twoSided: true);
        var ray = new RaySegment(new Vector3(0.25f, 0.25f, -1f), Vector3.UnitZ, 0f, 2f, 0f, 0f);

        Assert.True(RayHitResolver.TryResolve(in triangle, in ray, 1f, new Vector2(0.25f, 0.25f), out RayHit hit));

        Assert.Equal(new Vector3(0.25f, 0.25f, 0f), hit.Position);
        Assert.Equal(new Vector2(0.25f, 0.25f), hit.Barycentrics);
        Assert.Equal(new Vector2(0.25f, 0.25f), hit.TexCoord);
        Assert.Equal(new Vector4(0.5f, 0.25f, 0.25f, 1f), hit.Color);
        Assert.False(hit.FrontFace);
        Assert.Equal(Vector3.UnitZ, hit.GeometricNormal);
        Assert.Equal(-Vector3.UnitZ, hit.Normal);
        Assert.True(float.IsFinite(hit.Tangent.X));
        Assert.Equal(1f, hit.Alpha);
    }

    [Fact]
    public void TryResolve_RejectsOneSidedBackfaceAndDegenerateTriangles()
    {
        RayTriangle triangle = CreateTriangle(twoSided: false);
        var backRay = new RaySegment(new Vector3(0.25f, 0.25f, -1f), Vector3.UnitZ, 0f, 2f, 0f, 0f);
        Assert.False(RayHitResolver.TryResolve(in triangle, in backRay, 1f, new Vector2(0.25f), out _));

        RayTriangle degenerate = triangle with
        {
            C = triangle.B
        };
        var frontRay = new RaySegment(new Vector3(0.25f, 0.25f, 1f), -Vector3.UnitZ, 0f, 2f, 0f, 0f);
        Assert.False(RayHitResolver.TryResolve(in degenerate, in frontRay, 1f, new Vector2(0.25f), out _));
    }

    [Fact]
    public void TryResolve_AppliesAlphaCutoutAndComputesConeLod()
    {
        var texture = new RayAlphaTexture(4, 4, Enumerable.Repeat(0.5f, 16).ToArray());
        RayTriangle triangle = CreateTriangle(twoSided: true) with
        {
            Surface = new RaySurface(12u, 1f, 0.6f, true, texture)
        };
        var ray = new RaySegment(new Vector3(0.25f, 0.25f, 1f), -Vector3.UnitZ, 0f, 2f, 0.5f, 0f);

        Assert.False(RayHitResolver.TryResolve(in triangle, in ray, 1f, new Vector2(0.25f), out _));

        triangle = triangle with { Surface = triangle.Surface with { AlphaCutoff = 0.4f } };
        Assert.True(RayHitResolver.TryResolve(in triangle, in ray, 1f, new Vector2(0.25f), out RayHit hit));
        Assert.Equal(1f, hit.TextureLod);
        Assert.Equal(0.5f, hit.Alpha);
    }

    [Fact]
    public void RayAlphaTexture_UsesRepeatBilinearAndTrilinearSamplingAndCopiesInput()
    {
        float[] alpha = [0f, 1f, 1f, 0f];
        var texture = new RayAlphaTexture(2, 2, alpha);
        alpha[0] = 1f;

        Assert.Equal(0f, texture.Sample(new Vector2(0.25f, 0.25f), 0f), 5);
        Assert.Equal(texture.Sample(new Vector2(0.25f, 0.25f), 0f), texture.Sample(new Vector2(1.25f, 0.25f), 0f), 5);
        Assert.Equal(0.5f, texture.Sample(new Vector2(0.5f, 0.5f), 1f), 5);
        Assert.Equal(2, texture.MipCount);
    }

    [Fact]
    public void RayAlphaTexture_ExtractsAlphaFromUncompressedTexture()
    {
        var source = new AibouTexture
        {
            Width = 2,
            Height = 1,
            Format = AibouTextureFormat.Rgba8Unorm,
            RgbaPixels = [1, 2, 3, 0, 4, 5, 6, 255]
        };

        Assert.True(RayAlphaTexture.TryCreateFromTexture(source, out RayAlphaTexture? extracted));
        Assert.NotNull(extracted);
        Assert.Equal(0f, extracted.Sample(new Vector2(0.25f, 0.5f), 0f));
        Assert.Equal(1f, extracted.Sample(new Vector2(0.75f, 0.5f), 0f));

        source = new AibouTexture
        {
            Width = source.Width,
            Height = source.Height,
            Format = AibouTextureFormat.Bc7Unorm,
            RgbaPixels = source.RgbaPixels
        };
        Assert.False(RayAlphaTexture.TryCreateFromTexture(source, out _));
    }

    private static RayTriangle CreateTriangle(bool twoSided)
    {
        var a = new RayVertex(
            Vector3.Zero,
            Vector3.UnitZ,
            new Vector4(1f, 0f, 0f, 1f),
            Vector2.Zero,
            new Vector4(1f, 0f, 0f, 1f));
        var b = new RayVertex(
            Vector3.UnitX,
            Vector3.UnitZ,
            new Vector4(1f, 0f, 0f, 1f),
            Vector2.UnitX,
            new Vector4(0f, 1f, 0f, 1f));
        var c = new RayVertex(
            Vector3.UnitY,
            Vector3.UnitZ,
            new Vector4(1f, 0f, 0f, 1f),
            Vector2.UnitY,
            new Vector4(0f, 0f, 1f, 1f));
        return new RayTriangle(7u, 3u, a, b, c, new RaySurface(12u, 1f, 0.5f, twoSided, null));
    }
}
