using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Sprites;

namespace Aibou.Rendering;

/// <summary>Provides sprite texture helpers without coupling the renderer assembly to sprite types.</summary>
public static class SpriteRendererExtensions
{
    /// <summary>Uploads a content texture and returns sprite dimensions and GPU handle.</summary>
    public static SpriteTexture GetOrUploadTexture(
        this RendererSubsystem renderer,
        AssetHandle<AibouTexture> handle,
        bool generateMips = false)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        RendererTexture texture = renderer.GetOrUploadTextureResource(handle, generateMips);
        return texture.IsValid
            ? new SpriteTexture(texture.Handle, texture.Width, texture.Height)
            : SpriteTexture.Invalid;
    }
}
