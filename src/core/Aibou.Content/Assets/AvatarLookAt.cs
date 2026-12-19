using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Output scales are degrees for bone gaze or expression weights for expression gaze.</summary>
public sealed class AvatarLookAt
{
    /// <summary>Drive directional presets instead of eye joints.</summary>
    public bool UseExpressions { get; init; }
    /// <summary>Gaze origin in head-local meters.</summary>
    public Vector3 OffsetFromHead { get; init; }
    /// <summary>Inward eye rotation mapping.</summary>
    public AvatarRangeMap HorizontalInner { get; init; } = new(90, 10);
    /// <summary>Outward eye rotation mapping.</summary>
    public AvatarRangeMap HorizontalOuter { get; init; } = new(90, 10);
    /// <summary>Upward eye rotation mapping.</summary>
    public AvatarRangeMap VerticalUp { get; init; } = new(90, 10);
    /// <summary>Downward eye rotation mapping.</summary>
    public AvatarRangeMap VerticalDown { get; init; } = new(90, 10);
}
