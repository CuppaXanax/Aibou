using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>GPU-oriented vertex layout with position, normal, UVs, tangent, skinning influences, and color.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct AibouVertex
{
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The normal.</summary>
    public Vector3 Normal;
    /// <summary>The tex coord.</summary>
    public Vector2 TexCoord;
    /// <summary>The tangent.</summary>
    public Vector4 Tangent;
    /// <summary>The bone index 0.</summary>
    public uint BoneIndex0;
    /// <summary>The bone index 1.</summary>
    public uint BoneIndex1;
    /// <summary>The bone index 2.</summary>
    public uint BoneIndex2;
    /// <summary>The bone index 3.</summary>
    public uint BoneIndex3;
    /// <summary>The bone weights.</summary>
    public Vector4 BoneWeights;
    /// <summary>The color.</summary>
    public Vector4 Color;
    /// <summary>The tex coord 1.</summary>
    public Vector2 TexCoord1;

    /// <summary>
    /// Initializes a new <see cref="AibouVertex"/> with a white default vertex color.
    /// </summary>
    public AibouVertex()
    {
        Color = Vector4.One;
    }
}
