using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI blend mode values.</summary>
public enum RHIBlendMode : byte
{
    /// <summary>Opaque rendering with blending disabled.</summary>
    Opaque = 0,

    /// <summary>Standard alpha blending.</summary>
    AlphaBlend = 1,

    /// <summary>Additive blending.</summary>
    Additive = 2,

    /// <summary>Premultiplied alpha blending.</summary>
    PremultipliedAlpha = 3
}
