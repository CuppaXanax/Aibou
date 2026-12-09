using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Manages an animation instance for an entity, exposing skeletal clip playback and morph-target expression overrides.
/// </summary>
public sealed class AnimatorComponent : IEntityBehavior
{
    public Entity Entity { get; set; }
    public DeformationHandle DeformationHandle { get; private set; }
    private Dictionary<string, int>? _expressionMap;

    public void BindModel(AssetHandle<AibouModel> modelHandle, int morphTargetCount = 3)
    {
        var world = Entity.World;
        var content = world.Services.GetRequiredService<IContentManager>();
        var anim = world.Services.GetRequiredService<IAnimationSystem>();
        if (!content.TryGetModel(modelHandle, out var model) || model is null || !model.Skeleton.IsValid)
            return;

        DeformationHandle = anim.CreateInstance(model.Skeleton, morphTargetCount);
        _expressionMap = model.ExpressionMorphMap;
        if (model.Animations.Length > 0)
        {
            anim.PlayClip(DeformationHandle, model.Animations[0], loop: true);
        }
    }

    public void SetExpression(string expressionName, float weight)
    {
        if (!DeformationHandle.IsValid || _expressionMap is null) return;
        if (_expressionMap.TryGetValue(expressionName, out int morphIdx))
        {
            Entity.World.Animation?.SetMorphWeightOverride(DeformationHandle, morphIdx, weight);
        }
    }

    public void OnDetach()
    {
        if (DeformationHandle.IsValid)
        {
            Entity.World.Animation?.DestroyInstance(DeformationHandle);
            DeformationHandle = DeformationHandle.None;
        }
    }
}
