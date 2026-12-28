using Aibou.Animation;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Sprites;
using Aibou.World.Components;
using Aibou.World.Systems;

namespace Aibou.World;

/// <summary>
/// Pre-creates rendering component tables, installs animator cleanup hooks, and registers <see cref="RenderSyncSystem"/> and <see cref="Sprite2DRenderSystem"/> on <see cref="EntityWorld"/> initialization.
/// </summary>
internal sealed class WorldRenderingFeature : IWorldFeature
{
    /// <inheritdoc />
    public void Configure(EntityWorld world, IAibouServiceProvider services)
    {
        if (services.GetService<RendererOptions>()?.UseDefault3DPasses == true && world.HasTransforms3D)
        {
            world.Table<CameraData>();
            world.Table<DirectionalLightData>();
            world.Table<RenderModelData>();
            var animTable = world.Table<AnimatorData>();

            IAnimationSystem? animation = services.GetService<IAnimationSystem>();
            if (animation is not null)
            {
                animTable.Removed = (EntityId _, ref AnimatorData component) =>
                {
                    if (component.Handle.IsValid)
                    {
                        animation.DestroyInstance(component.Handle);
                    }
                };
            }

            var renderSync = new RenderSyncSystem();
            renderSync.Attach(world);
            world.AddSystem(renderSync);
        }

        if (world.HasTransforms2D &&
            services.GetService<RendererSubsystem>()?.GetFeature<SpriteRendererFeature>() is not null)
        {
            world.Table<SpriteRenderer2D>();
            world.Table<Camera2D>();
            world.AddSystem(new Sprite2DRenderSystem());
        }
    }
}
