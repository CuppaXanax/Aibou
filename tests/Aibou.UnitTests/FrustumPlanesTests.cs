using System.Numerics;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class FrustumPlanesTests
{
    [Fact]
    public void IdentityClipVolume_ContainsCenterAndTouchesBoundary()
    {
        var vp = Matrix4x4.Identity;
        var frustum = FrustumPlanes.FromViewProjection(in vp);
        Assert.True(frustum.IntersectsSphere(new Vector3(0f, 0f, 0.5f), 0f));
        Assert.True(frustum.IntersectsSphere(new Vector3(1.125f, 0f, 0.5f), 0.125f));
        Assert.True(frustum.IntersectsSphere(new Vector3(0f, 0f, -0.25f), 0.25f));
    }

    [Fact]
    public void NdcMarginExpandsOnlyTheRequestedJitteredFrustumEdges()
    {
        var vp = Matrix4x4.Identity;
        var frustum = FrustumPlanes.FromViewProjection(in vp, new Vector2(0.2f, 0f));

        Assert.True(frustum.IntersectsSphere(new Vector3(1.1f, 0f, 0.5f), 0f));
        Assert.False(frustum.IntersectsSphere(new Vector3(0f, 1.1f, 0.5f), 0f));
    }

    [Theory]
    [InlineData(-1.3f, 0f, 0.5f)]
    [InlineData(1.3f, 0f, 0.5f)]
    [InlineData(0f, -1.3f, 0.5f)]
    [InlineData(0f, 1.3f, 0.5f)]
    [InlineData(0f, 0f, -0.3f)]
    [InlineData(0f, 0f, 1.3f)]
    public void IdentityClipVolume_RejectsEachOutsidePlane(float x, float y, float z)
    {
        var vp = Matrix4x4.Identity;
        Assert.False(FrustumPlanes.FromViewProjection(in vp).IntersectsSphere(new Vector3(x, y, z), 0.1f));
    }

    [Fact]
    public void ScaledWorldSphere_UsesLargestWorldAxisAndNormalizedPlanes()
    {
        var vp = Matrix4x4.CreateScale(0.5f, 2f, 1f);
        var frustum = FrustumPlanes.FromViewProjection(in vp);
        var world = Matrix4x4.CreateScale(3f, 1f, 0.5f) * Matrix4x4.CreateTranslation(2.4f, 0f, 0.5f);
        Vector3 center = Vector3.Transform(Vector3.Zero, world);
        float radius = 0.2f * 3f;
        Assert.True(frustum.IntersectsSphere(center, radius));
        Assert.False(frustum.IntersectsSphere(center, 0.2f));
    }
}
