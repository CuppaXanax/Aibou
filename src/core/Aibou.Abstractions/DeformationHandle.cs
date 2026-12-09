using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Identifies an active skeletal or morph-target deformation instance across animation and rendering subsystems.
/// </summary>
public readonly record struct DeformationHandle(uint Value)
{
    public static DeformationHandle None => default;
    public bool IsValid => Value != 0;
}
