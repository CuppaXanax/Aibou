using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Drives RenderScene.Camera from an Actor's world position and target.
/// </summary>
public sealed class CameraComponent : ActorComponent
{
    public Vector3 LookAtTarget { get; set; } = Vector3.Zero;
    public float FovYRadians { get; set; } = MathF.PI / 3.5f;
    public bool IsPrimary { get; set; } = true;

    public override void OnSyncToEngine()
    {
        if (!IsPrimary || World.Renderer is null) return;
        ref var cam = ref World.Renderer.Scene.Camera;
        cam.Position = Owner.WorldMatrix.Translation;
        cam.Target = LookAtTarget;
        cam.FovYRadians = FovYRadians;
    }
}
