using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Stores directional light parameters attached to an entity and synchronized to RenderScene during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct DirectionalLightData
{
    /// <summary>The direction.</summary>
    public Vector3 Direction;
    /// <summary>The color.</summary>
    public Vector3 Color;
    /// <summary>The intensity.</summary>
    public float Intensity;

    /// <summary>Creates default.</summary>
    public static DirectionalLightData CreateDefault() => new()
    {
        Direction = Vector3.Normalize(new Vector3(-0.35f, -0.55f, -0.75f)),
        Color = new Vector3(1.0f, 0.96f, 0.90f),
        Intensity = 2.4f
    };
}
