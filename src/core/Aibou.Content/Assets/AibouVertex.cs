using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

[StructLayout(LayoutKind.Sequential)]
public struct AibouVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 TexCoord;
    public Vector4 Tangent;
    public uint BoneIndex0;
    public uint BoneIndex1;
    public uint BoneIndex2;
    public uint BoneIndex3;
    public Vector4 BoneWeights;
    public Vector4 Color;
    public Vector2 TexCoord1;

    /// <summary>
    /// Initializes a new <see cref="AibouVertex"/> with a white default vertex color.
    /// </summary>
    public AibouVertex()
    {
        Color = Vector4.One;
    }
}
