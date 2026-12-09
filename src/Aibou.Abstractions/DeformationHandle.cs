using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Opaque handle referencing an active deformation/animation instance.
/// Lives in Aibou.Abstractions so Aibou.Animation, Aibou.Rendering, and future
/// gameplay systems share contracts without depending on each other's implementations.
/// </summary>
public readonly record struct DeformationHandle(uint Value)
{
    public static DeformationHandle None => default;
    public bool IsValid => Value != 0;
}
