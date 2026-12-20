using System.Runtime.InteropServices;

namespace Aibou.Content.Assets;

/// <summary>A bone index and its normalized weight for a mesh vertex.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct AibouSkinInfluence
{
    /// <summary>The index into the owning mesh's skeleton palette.</summary>
    public uint BoneIndex;
    /// <summary>The normalized influence weight.</summary>
    public float Weight;
}

