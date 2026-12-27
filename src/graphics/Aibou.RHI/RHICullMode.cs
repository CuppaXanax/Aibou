using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI cull mode values.</summary>
public enum RHICullMode : byte
{
    /// <summary>Disable face culling.</summary>
    None = 0,

    /// <summary>Cull front-facing triangles.</summary>
    Front = 1,

    /// <summary>Cull back-facing triangles.</summary>
    Back = 2
}
