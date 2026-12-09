using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Synchronizes the primary <see cref="RenderScene.Camera"/> from the owning entity's world position and target point.
/// </summary>
public sealed class CameraComponent : IEntityBehavior
{
    public Entity Entity { get; set; }
    public Vector3 LookAtTarget { get; set; } = Vector3.Zero;
    public float FovYRadians { get; set; } = MathF.PI / 3.5f;
    public bool IsPrimary { get; set; } = true;

    public void OnSyncToEngine()
    {
        if (!IsPrimary || Entity.World.Renderer is null) return;
        ref var cam = ref Entity.World.Renderer.Scene.Camera;
        cam.Position = Entity.WorldMatrix.Translation;
        cam.Target = LookAtTarget;
        cam.FovYRadians = FovYRadians;
    }
}
