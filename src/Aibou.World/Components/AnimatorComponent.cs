using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Wraps Aibou.Animation's DeformationHandle on an Actor for skeletal playback and VRM expressions.
/// </summary>
public sealed class AnimatorComponent : ActorComponent
{
    public DeformationHandle DeformationHandle { get; private set; }
    private Dictionary<string, int>? _expressionMap;

    public void BindModel(AssetHandle<AibouModel> modelHandle, int morphTargetCount = 3)
    {
        var content = World.Services.GetRequiredService<IContentManager>();
        var anim = World.Services.GetRequiredService<IAnimationSystem>();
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
            World.Animation?.SetMorphWeightOverride(DeformationHandle, morphIdx, weight);
        }
    }

    public override void OnDetach()
    {
        if (DeformationHandle.IsValid)
        {
            World.Animation?.DestroyInstance(DeformationHandle);
            DeformationHandle = DeformationHandle.None;
        }
    }
}
