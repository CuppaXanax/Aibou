using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Represents a single entity's local transform, resolved world matrices, and parent link within <see cref="TransformStorage"/>.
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
