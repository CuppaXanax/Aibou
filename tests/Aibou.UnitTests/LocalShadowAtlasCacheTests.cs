using Aibou.Rendering.Passes;
using Aibou.RHI;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>Validates opt-in local shadow atlas cache invalidation.</summary>
public sealed class LocalShadowAtlasCacheTests
{
    private static readonly RHITextureHandle AtlasA = new(1);
    private static readonly RHITextureHandle AtlasB = new(2);
    private static readonly RHITextureHandle AtlasC = new(3);

    /// <summary>Checks that reuse requires eligibility and an unchanged signature.</summary>
    [Fact]
    public void ReusesOnlyAnEligibleMatchingAtlas()
    {
        var cache = new LocalShadowAtlasCache();

        Assert.False(cache.TryReuse(42, true, AtlasA, AtlasB));
        cache.MarkRendered(42, AtlasA, AtlasB);
        Assert.True(cache.TryReuse(42, true, AtlasB, AtlasA));
        Assert.False(cache.TryReuse(42, false, AtlasA, AtlasB));
        Assert.False(cache.TryReuse(42, true, AtlasB, AtlasA));
    }

    /// <summary>Checks that changed content or recreated history textures force a redraw.</summary>
    [Fact]
    public void SignatureOrHistoryRecreationRequiresRedrawBeforeReuse()
    {
        var cache = new LocalShadowAtlasCache();
        cache.MarkRendered(10, AtlasA, AtlasB);

        Assert.False(cache.TryReuse(11, true, AtlasA, AtlasB));
        Assert.False(cache.TryReuse(10, true, AtlasB, AtlasA));
        cache.MarkRendered(11, AtlasA, AtlasB);
        Assert.False(cache.TryReuse(11, true, AtlasA, AtlasC));
        cache.MarkRendered(11, AtlasA, AtlasC);
        Assert.True(cache.TryReuse(11, true, AtlasC, AtlasA));
    }
}
