using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Reference;

namespace Aibou.Rendering.Authoring;

/// <summary>A resolved texture shared by surface functions and GPU uploads.</summary>
public readonly struct Texture2D
{
    internal PathTexture Texture => _texture ?? throw new InvalidOperationException("Unbound material texture.");
    private readonly PathTexture? _texture;

    /// <summary>Resolves a resident texture at instance creation.</summary>
    public Texture2D(IContentManager content, AssetHandle<AibouTexture> handle)
    {
        ArgumentNullException.ThrowIfNull(content);
        _texture = content.TryGetTexture(handle, out var asset) && asset is not null
            ? PathTexture.For(handle, asset) : throw new ArgumentException("Texture is not resident.", nameof(handle));
    }

    /// <summary>Samples linear color from the base mip.</summary>
    public Vector4 Sample(Vector2 uv, MaterialSampler sampler = default) =>
        Texture.Sample(uv, sampler.Clamp, sampler.Point);
}
