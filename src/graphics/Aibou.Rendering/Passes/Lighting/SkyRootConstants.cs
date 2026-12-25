using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for the fullscreen physical sky pass (28 DWORDs).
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

    /// <summary>Bindless environment structured-buffer index, or <see cref="uint.MaxValue"/> when absent.</summary>
    public uint EnvironmentBufferIndex;

    /// <summary>Environment width in pixels.</summary>
    public uint EnvironmentWidth;

    /// <summary>Environment height in pixels.</summary>
    public uint EnvironmentHeight;

    /// <summary>Environment rotation around world +Y in radians.</summary>
    public float EnvironmentRotation;

    /// <summary>Environment radiance scale.</summary>
    public float EnvironmentScale;

    /// <summary>Register padding.</summary>
    public uint Padding0;

    /// <summary>Register padding.</summary>
    public uint Padding1;

    /// <summary>Register padding.</summary>
    public uint Padding2;
}
