using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Synchronizes the primary directional light in <see cref="RenderScene"/> from the owning entity.
/// </summary>
public sealed class DirectionalLightComponent : IEntityBehavior
{
    public Entity Entity { get; set; }
    public Vector3 Direction { get; set; } = Vector3.Normalize(new Vector3(-0.35f, -0.55f, -0.75f));
    public Vector3 Color { get; set; } = new(1.0f, 0.96f, 0.90f);
    public float Intensity { get; set; } = 2.4f;

    public void OnSyncToEngine()
    {
        if (Entity.World.Renderer is null) return;
        ref var light = ref Entity.World.Renderer.Scene.SunLight;
        light.Direction = Direction;
        light.Color = Color;
        light.Intensity = Intensity;
    }
}
