using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Stores directional light parameters attached to an entity and synchronized to <see cref="Aibou.Rendering.RenderScene"/> during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct DirectionalLightData
{
    public Vector3 Direction;
    public Vector3 Color;
    public float Intensity;

    public static DirectionalLightData CreateDefault() => new()
    {
        Direction = Vector3.Normalize(new Vector3(-0.35f, -0.55f, -0.75f)),
        Color = new Vector3(1.0f, 0.96f, 0.90f),
        Intensity = 2.4f
    };
}
