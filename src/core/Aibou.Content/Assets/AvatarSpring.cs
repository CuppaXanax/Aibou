namespace Aibou.Content.Assets;

/// <summary>Root to tip; the last joint is the endpoint. CenterJointIndex -1 means world space.</summary>
public sealed class AvatarSpring
{
    /// <summary>Source name or description.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Joint defining the simulation frame, or -1.</summary>
    public int CenterJointIndex { get; init; } = -1;
    /// <summary>Joint chain including its endpoint.</summary>
    public AvatarSpringJoint[] Joints { get; init; } = [];
    /// <summary>Flattened, unique indices into <see cref="AvatarDefinition.Colliders"/>.</summary>
    public int[] ColliderIndices { get; init; } = [];
}
