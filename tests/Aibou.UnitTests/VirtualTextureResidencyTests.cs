using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VirtualTextureResidencyTests
{
    [Fact]
    public void SamplingQueuesMissingTilesAndUsesPinnedFallbackUntilLoaded()
    {
        var residency = new VirtualTextureResidency(CreateFourByTwoTexture(), capacityBytes: 48, tileSize: 2);
        Vector2[] uvs = [new(0.1f, 0.25f), new(0.7f, 0.25f)];
        byte[] output = new byte[uvs.Length * 4];

        residency.SampleClusterUvsToRgba8(uvs, output);

        Assert.Equal((byte)105, output[0]);
        Assert.Equal((byte)105, output[4]);
        Assert.Equal(2, residency.PendingTileCount);
        Assert.Equal(2, residency.UpdateStreaming(maxTilesToLoad: 2));
        Assert.Equal(2, residency.PageFaultsLastUpdate);
        Assert.Equal(2, residency.TotalDemandMisses);

        residency.SampleClusterUvsToRgba8(uvs, output);

        Assert.Equal((byte)10, output[0]);
        Assert.Equal((byte)200, output[4]);
        Assert.Equal(1f, residency.ResidentPressure);
        Assert.True(residency.IsResident(residency.PinnedFallbackMipLevel, 0, 0));
    }

    [Fact]
    public void RecentlyUsedTilesCausePressureThenRecoverWithoutEvictingFallback()
    {
        var residency = new VirtualTextureResidency(CreateFourByTwoTexture(), capacityBytes: 32, tileSize: 2);
        Vector2[] firstTileUv = [new(0.1f, 0.25f)];
        Vector2[] secondTileUv = [new(0.7f, 0.25f)];
        Span<byte> sample = stackalloc byte[4];

        residency.SampleClusterUvsToRgba8(firstTileUv, sample);
        Assert.Equal(1, residency.UpdateStreaming());
        Assert.True(residency.IsResident(0, 0, 0));

        residency.SampleClusterUvsToRgba8(firstTileUv, sample);
        residency.SampleClusterUvsToRgba8(secondTileUv, sample);
        Assert.Equal(0, residency.UpdateStreaming());
        Assert.True(residency.IsUnderPressure);
        Assert.Equal(1, residency.TotalPressureEvents);
        Assert.Equal(1, residency.PendingTileCount);
        Assert.Equal(0, residency.TotalTilesEvicted);

        Assert.Equal(1, residency.UpdateStreaming());
        Assert.False(residency.IsUnderPressure);
        Assert.Equal(1, residency.TotalRecoveryEvents);
        Assert.Equal(1, residency.TotalTilesEvicted);
        Assert.True(residency.IsResident(0, 1, 0));
        Assert.True(residency.IsResident(residency.PinnedFallbackMipLevel, 0, 0));
    }

    [Fact]
    public void SampleBatchWrapsUvAndValidatesOutputSize()
    {
        var residency = new VirtualTextureResidency(CreateFourByTwoTexture(), capacityBytes: 16, tileSize: 2);
        Vector2[] uvs = [new(1.1f, 0.25f)];
        byte[] tooSmall = new byte[3];

        Assert.Throws<ArgumentException>(() => residency.SampleClusterUvsToRgba8(uvs, tooSmall));

        byte[] output = new byte[4];
        residency.SampleClusterUvsToRgba8(uvs, output);

        Assert.Equal((byte)105, output[0]);
        Assert.True(residency.IsResident(residency.PinnedFallbackMipLevel, 0, 0));
    }

    [Fact]
    public void ConstructorRejectsNonRgbaAndCapacitySmallerThanOneTile()
    {
        var texture = CreateFourByTwoTexture(AibouTextureFormat.Bc7Unorm);

        Assert.Throws<ArgumentException>(() => new VirtualTextureResidency(texture, capacityBytes: 32, tileSize: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualTextureResidency(CreateFourByTwoTexture(), capacityBytes: 15, tileSize: 2));
    }

    private static AibouTexture CreateFourByTwoTexture(AibouTextureFormat format = AibouTextureFormat.Rgba8Unorm)
    {
        byte[] pixels = new byte[4 * 2 * 4];
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int offset = (y * 4 + x) * 4;
                pixels[offset] = x < 2 ? (byte)10 : (byte)200;
                pixels[offset + 3] = 255;
            }
        }

        return new AibouTexture
        {
            Width = 4,
            Height = 2,
            RgbaPixels = pixels,
            Format = format,
        };
    }
}
