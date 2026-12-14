using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

/// <summary>
/// Describes the configuration, limits, and viewport gizmo metadata for a control element in a <see cref="RigHierarchy"/>.
/// </summary>
public sealed class RigControlDescriptor
{
    /// <summary>Gets the unique control name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the control value type.</summary>
    public RigControlType ControlType { get; init; } = RigControlType.Transform;

    /// <summary>Gets the optional parent element key in the rig hierarchy.</summary>
    public RigElementKey ParentKey { get; init; }

    /// <summary>Gets the initial local transform of the control.</summary>
    public Transform InitialTransform { get; init; } = Transform.Identity;

    /// <summary>Gets the initial scalar value for <see cref="RigControlType.Float"/> controls.</summary>
    public float InitialFloatValue { get; init; }

    /// <summary>Gets the initial boolean value for <see cref="RigControlType.Bool"/> controls.</summary>
    public bool InitialBoolValue { get; init; }

    /// <summary>Gets the minimum allowed scalar value for <see cref="RigControlType.Float"/> controls.</summary>
    public float MinFloat { get; init; } = float.NegativeInfinity;

    /// <summary>Gets the maximum allowed scalar value for <see cref="RigControlType.Float"/> controls.</summary>
    public float MaxFloat { get; init; } = float.PositiveInfinity;

    /// <summary>Gets the minimum allowed local translation per axis.</summary>
    public Vector3 MinTranslation { get; init; } = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

    /// <summary>Gets the maximum allowed local translation per axis.</summary>
    public Vector3 MaxTranslation { get; init; } = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    /// <summary>Gets the viewport gizmo primitive shape.</summary>
    public RigGizmoShape GizmoShape { get; init; } = RigGizmoShape.Sphere;

    /// <summary>Gets the RGBA viewport gizmo color.</summary>
    public Vector4 GizmoColor { get; init; } = new(0.2f, 0.8f, 1f, 1f);

    /// <summary>Gets the uniform viewport gizmo scale.</summary>
    public float GizmoScale { get; init; } = 0.1f;
}
