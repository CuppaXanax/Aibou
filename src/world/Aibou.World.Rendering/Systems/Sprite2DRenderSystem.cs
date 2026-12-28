using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Sprites;
using Aibou.World.Components;

namespace Aibou.World.Systems;

/// <summary>
/// Submits <see cref="SpriteRenderer2D"/> components to <see cref="SpriteBatch"/> during <see cref="TickPhase.RenderSync"/>
/// using the active <see cref="Camera2D"/> and <see cref="Transform2DStorage"/>.
/// </summary>
public sealed class Sprite2DRenderSystem : IWorldSystem
{
    private static readonly SystemAccessDescriptor AccessDescriptor = new SystemAccessDescriptor()
        .Read<Transform2DAccess>()
        .Read<SpriteRenderer2D>()
        .Read<Camera2D>();

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.RenderSync;

    /// <inheritdoc />
    public SystemAccessDescriptor Access => AccessDescriptor;

    /// <inheritdoc />
    public void Execute(EntityWorld world, float deltaTime)
    {
        if (!world.HasTransforms2D)
        {
            return;
        }

        SpriteBatch? spriteBatch = world.Services?
            .GetService<RendererSubsystem>()?
            .GetFeature<SpriteRendererFeature>()?
            .Batch;
        if (spriteBatch is null)
        {
            return;
        }

        Transform2DStorage transforms = world.Transforms2D;
        Matrix3x2? viewTransform = ResolveCameraViewMatrix(world, transforms);

        spriteBatch.Begin(
            SpriteSortMode.BackToFront,
            SpriteBlend.AlphaBlend,
            SpriteSampler.LinearClamp,
            viewTransform);

        var sprites = world.Table<SpriteRenderer2D>();
        ReadOnlySpan<EntityId> entities = sprites.Entities;
        ReadOnlySpan<SpriteRenderer2D> data = sprites.ReadOnlyValues;

        for (int i = 0; i < data.Length; i++)
        {
            EntityId id = entities[i];
            if (!transforms.IsValid(id))
            {
                continue;
            }

            int slot = id.SlotIndex;

            ref readonly SpriteRenderer2D sprite = ref data[i];
            Matrix3x2 worldMat = transforms.GetWorldMatrix(slot);
            Vector2 worldPos = new(worldMat.M31, worldMat.M32);
            float scaleX = MathF.Sqrt(worldMat.M11 * worldMat.M11 + worldMat.M12 * worldMat.M12);
            float scaleY = MathF.Sqrt(worldMat.M21 * worldMat.M21 + worldMat.M22 * worldMat.M22);
            float rotation = MathF.Atan2(worldMat.M12, worldMat.M11);
            float depth = transforms.GetDepth(slot) + sprite.SortLayer;

            if (sprite.Texture.IsValid)
            {
                IntRect? src = sprite.Source.Width > 0 && sprite.Source.Height > 0 ? sprite.Source : null;
                float baseW = src.HasValue ? src.Value.Width : sprite.Texture.Width;
                float baseH = src.HasValue ? src.Value.Height : sprite.Texture.Height;

                Vector2 drawScale;
                if (sprite.Size.X > 0f && sprite.Size.Y > 0f)
                {
                    drawScale = new Vector2((sprite.Size.X / baseW) * scaleX, (sprite.Size.Y / baseH) * scaleY);
                }
                else
                {
                    drawScale = new Vector2(scaleX, scaleY);
                }

                Vector2 originTexels = new(sprite.Origin.X * baseW, sprite.Origin.Y * baseH);
                spriteBatch.Draw(
                    sprite.Texture,
                    worldPos,
                    src,
                    sprite.Tint,
                    rotation,
                    originTexels,
                    drawScale,
                    sprite.Flip,
                    depth);
            }
            else
            {
                Vector2 quadSize = new(
                    (sprite.Size.X > 0f ? sprite.Size.X : 1f) * scaleX,
                    (sprite.Size.Y > 0f ? sprite.Size.Y : 1f) * scaleY);
                Vector2 origin = new(sprite.Origin.X * quadSize.X, sprite.Origin.Y * quadSize.Y);
                spriteBatch.DrawRect(worldPos, quadSize, sprite.Tint, rotation, origin, depth);
            }
        }

        spriteBatch.End();
    }

    private static Matrix3x2? ResolveCameraViewMatrix(EntityWorld world, Transform2DStorage transforms)
    {
        var cameras = world.Table<Camera2D>();
        if (cameras.Count == 0)
        {
            return null;
        }

        ReadOnlySpan<EntityId> entities = cameras.Entities;
        ReadOnlySpan<Camera2D> data = cameras.ReadOnlyValues;

        int chosenIndex = -1;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i].IsPrimary != 0)
            {
                chosenIndex = i;
                break;
            }
        }

        if (chosenIndex < 0)
        {
            chosenIndex = 0;
        }

        EntityId camEntity = entities[chosenIndex];
        Vector2 camPos = Vector2.Zero;
        float camRot = 0f;
        if (transforms.IsValid(camEntity))
        {
            Matrix3x2 mat = transforms.GetWorldMatrix(camEntity.SlotIndex);
            camPos = new Vector2(mat.M31, mat.M32);
            camRot = MathF.Atan2(mat.M12, mat.M11);
        }

        var rendererOpts = world.Services?.GetService<RendererOptions>();
        float vw = rendererOpts?.Width ?? 1280f;
        float vh = rendererOpts?.Height ?? 720f;
        return data[chosenIndex].BuildViewMatrix(camPos, camRot, vw, vh);
    }
}
