using System.Runtime.InteropServices;

namespace Aibou.Content.Assets;

/// <summary>The range of auxiliary skin influences for one vertex.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct AibouSkinInfluenceRange
{
    /// <summary>The first influence in <see cref="AibouMesh.SkinInfluences"/>.</summary>
    public uint Offset;
    /// <summary>The number of influences after the four inline vertex influences.</summary>
    public uint Count;
}
