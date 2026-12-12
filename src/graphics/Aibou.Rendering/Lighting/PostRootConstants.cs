using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the post-process tone-mapping pass (12 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PostRootConstants
{
    /// <summary>Bindless texture index of the HDR color buffer.</summary>
    public uint HdrTextureIndex;

    /// <summary>Linear exposure scale applied before tone mapping.</summary>
    public float Exposure;

    /// <summary>Vignette darkening strength.</summary>
    public float VignetteStrength;

    /// <summary>Elapsed application time in seconds.</summary>
    public float TimeSeconds;

    /// <summary>Post-process flags (bit 0 = debug bypass; bit 1 = FXAA).</summary>
    public uint Flags;

    /// <summary>Tone mapping operator (<see cref="Aibou.Rendering.TonemapMode"/>).</summary>
    public uint TonemapMode;

    /// <summary>Display transfer encoding (<see cref="Aibou.Rendering.OutputEncoding"/>).</summary>
    public uint OutputEncoding;

    /// <summary>Reserved padding.</summary>
    public uint ColorGradingLutIndex;

    /// <summary>The optional bloom texture bindless index.</summary>
    public uint BloomTextureIndex;

    /// <summary>The optional bloom composition intensity.</summary>
    public float BloomIntensity;

    /// <summary>Constant buffer padding.</summary>
    public float ColorGradingLutIntensity;

    /// <summary>Constant buffer padding.</summary>
    public float RetroDitherLevels;
}
