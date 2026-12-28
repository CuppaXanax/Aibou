using Aibou.Rendering.Sprites;

namespace Aibou.Rendering;

/// <summary>Provides sprite-feature configuration for renderer options.</summary>
public static class RendererOptionsExtensions
{
    /// <summary>Registers the built-in sprite renderer feature.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Feature ownership transfers to the supplied renderer options.")]
    public static RendererOptions AddSprites(this RendererOptions options, int maxSprites = SpriteBatch.DefaultMaxSprites)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.AddFeature(new SpriteRendererFeature(maxSprites));
    }

    /// <summary>Registers the built-in sprite renderer feature using an existing batch instance.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Feature ownership transfers to the supplied renderer options.")]
    public static RendererOptions AddSprites(this RendererOptions options, SpriteBatch batch)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(batch);
        return options.AddFeature(new SpriteRendererFeature(batch));
    }
}
