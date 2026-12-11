using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the fullscreen physical sky pass (20 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SkyRootConstants
{
    /// <summary>Transposed inverse unjittered view-projection matrix.</summary>
    public Matrix4x4 InvViewProj;

    /// <summary>Sky pass flags.</summary>
    public uint Flags;

    /// <summary>Sun color R bits (float as uint) or padding.</summary>
    public float SunColorR;

    /// <summary>Sun color G.</summary>
    public float SunColorG;

    /// <summary>Sun color B * intensity.</summary>
    public float SunColorB;
}
