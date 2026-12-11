using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering.Sprites;

namespace Aibou.World.Components;

/// <summary>
/// Unmanaged 2D sprite rendering component rendered by <see cref="Systems.Sprite2DRenderSystem"/>.
/// </summary>
public struct SpriteRenderer2D
{
    /// <summary>
    /// The GPU texture to draw, or <see cref="SpriteTexture.Invalid"/> to render a solid colored rectangle.
    /// </summary>
    public SpriteTexture Texture;

    /// <summary>
    /// Optional source rectangle in texels. When <see cref="IntRect.Width"/> or <see cref="IntRect.Height"/> is zero, the full texture is used.
    /// </summary>
    public IntRect Source;

    /// <summary>
    /// Explicit quad size in world units (or pixels when no <see cref="Camera2D"/> is active).
    /// When zero, defaults to <see cref="Source"/> or <see cref="Texture"/> dimensions (or <c>(1, 1)</c> for untextured quads).
    /// </summary>
    public Vector2 Size;

    /// <summary>
    /// Normalized pivot origin in <c>[0, 1]</c> relative to the quad size (for example <c>(0.5, 0.5)</c> centers the sprite on its transform).
    /// </summary>
    public Vector2 Origin;

    /// <summary>
    /// Multiplicative RGBA tint applied to the sprite.
    /// </summary>
    public Color4 Tint;

    /// <summary>
    /// Optional horizontal and/or vertical texture mirroring flags.
    /// </summary>
    public SpriteFlip Flip;

    /// <summary>
    /// Sorting layer offset combined with the entity's 2D depth when ordering back-to-front.
    /// </summary>
    public short SortLayer;

    /// <summary>
    /// Creates a <see cref="SpriteRenderer2D"/> with centered origin and opaque white tint.
    /// </summary>
    public static SpriteRenderer2D Create(SpriteTexture texture, Vector2 size = default, Color4? tint = null, short sortLayer = 0) => new()
    {
        Texture = texture,
        Size = size,
        Origin = new Vector2(0.5f, 0.5f),
        Tint = tint ?? Color4.White,
        Flip = SpriteFlip.None,
        SortLayer = sortLayer
    };

    /// <summary>
    /// Creates a solid-color untextured <see cref="SpriteRenderer2D"/> centered on its entity transform.
    /// </summary>
    public static SpriteRenderer2D CreateSolid(Vector2 size, Color4 color, short sortLayer = 0) => new()
    {
        Texture = SpriteTexture.Invalid,
        Size = size,
        Origin = new Vector2(0.5f, 0.5f),
        Tint = color,
        Flip = SpriteFlip.None,
        SortLayer = sortLayer
    };
}
