using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Contiguous, cache-friendly transform record stored in WorldStorage.
/// Propagated in a flat array pass with zero steady-state managed allocations.
/// </summary>
public struct TransformNode
{
    public Transform Local;
    public Matrix4x4 WorldMatrix;
    public Matrix4x4 PreviousWorldMatrix;
    public int ParentSlot;
    public bool Dirty;
    public bool Active;
}
