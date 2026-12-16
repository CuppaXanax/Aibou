using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Identifies an active skeletal or morph-target deformation instance across animation and rendering subsystems.
/// </summary>
public readonly record struct DeformationHandle(uint Value)
{
    /// <summary>Gets the none.</summary>
    public static DeformationHandle None => default;
    /// <summary>Reports whether this handle or identifier is assigned and valid.</summary>
    public bool IsValid => Value != 0;
}
