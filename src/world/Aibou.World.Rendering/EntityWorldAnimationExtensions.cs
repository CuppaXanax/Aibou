using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.World.Components;

namespace Aibou.World;

/// <summary>
/// Provides model animation binding extension methods for <see cref="EntityWorld"/>.
/// </summary>
public static class EntityWorldAnimationExtensions
{
    /// <summary>
    /// Creates an animation instance for the specified model's skeleton and attaches its <see cref="AnimatorData"/> to the entity.
    /// </summary>
    public static bool BindModelAnimation(this EntityWorld world, Entity entity, AssetHandle<AibouModel> modelHandle, int morphTargetCount = 3)
    {
        ArgumentNullException.ThrowIfNull(world);

        IAnimationSystem? animation = world.Services?.GetService<IAnimationSystem>();
        if (animation is null)
        {
            return false;
        }

        var content = world.Services!.GetRequiredService<IContentManager>();
        if (!content.TryGetModel(modelHandle, out var model) || model is null || !model.Skeleton.IsValid)
        {
            return false;
        }

        var defHandle = animation.CreateInstance(model.Skeleton, morphTargetCount);
        if (model.Animations.Length > 0)
        {
            animation.PlayClip(defHandle, model.Animations[0], loop: true);
        }

        var animTable = world.Table<AnimatorData>();
        animTable.Removed ??= (EntityId _, ref AnimatorData component) =>
        {
            if (component.Handle.IsValid)
            {
                animation.DestroyInstance(component.Handle);
            }
        };
        entity.Set(new AnimatorData(defHandle));
        return true;
    }
}
