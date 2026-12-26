using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for the post-process tone-mapping pass (40 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PostRootConstants
{
    internal const int WordCount = 40;

    /// <summary>Bindless texture index of the HDR color buffer.</summary>
    public uint HdrTextureIndex;

    /// <summary>Linear exposure scale applied before tone mapping.</summary>
    public float Exposure;

    /// <summary>Vignette darkening strength.</summary>
    public float VignetteStrength;

    public float FilmGrainIntensity;

    /// <summary>Post-process flags (bit 0 = debug bypass; bits 2-5 = retro effects).</summary>
    public uint Flags;

    /// <summary>Legacy tone mapper or physical display transform, selected by ImagingFlags.</summary>
    public uint TonemapMode;

    /// <summary>Display transfer encoding (<see cref="Aibou.Rendering.OutputEncoding"/>).</summary>
    public uint OutputEncoding;

    /// <summary>Optional display-space color grading LUT bindless index.</summary>
    public uint ColorGradingLutIndex;

    /// <summary>The optional bloom texture bindless index.</summary>
    public uint BloomTextureIndex;

    /// <summary>The optional bloom composition intensity.</summary>
    public float BloomIntensity;

    /// <summary>Color grading LUT blending intensity.</summary>
    public float ColorGradingLutIntensity;

    /// <summary>Retro post-process dither palette levels.</summary>
    public float RetroDitherLevels;

    /// <summary>Temporal interlace field parity source.</summary>
    public uint FrameIndex;
    /// <summary>Color-vision deficiency filter mode (<see cref="Aibou.Core.Accessibility.ColorBlindMode"/>).</summary>
    public uint ColorBlindMode;
    /// <summary>Color-vision deficiency filter strength, from zero to one.</summary>
    public float ColorBlindStrength;
    public float ChromaticAberration;
    /// <summary>Parametric filmic slope.</summary>
    public float TonemapSlope;
    /// <summary>Parametric filmic toe.</summary>
    public float TonemapToe;
    /// <summary>Parametric filmic shoulder.</summary>
    public float TonemapShoulder;
    /// <summary>Parametric black clip.</summary>
    public float TonemapBlackClip;
    /// <summary>Parametric white clip.</summary>
    public float TonemapWhiteClip;
    /// <summary>Post-tone-map saturation.</summary>
    public float TonemapSaturation;
    /// <summary>Post-tone-map contrast.</summary>
    public float TonemapContrast;
    public float LensDistortion;
    /// <summary>Post-tone-map RGB tint.</summary>
    public Vector3 TonemapTint;
    public float LensFlareIntensity;

    /// <summary>Physical imaging flags (bit 0 = enabled, bit 1 = luminance false color).</summary>
    public uint ImagingFlags;

    public float LensDirtIntensity;

    /// <summary>Local exposure strength in [0, 1].</summary>
    public float LocalExposureStrength;

    /// <summary>Local exposure neighborhood half-width in pixels.</summary>
    public float LocalExposureRadiusPixels;

    /// <summary>Linear white-balance gains applied to scene-linear RGB.</summary>
    public Vector3 WhiteBalanceGains;

    public uint LensDirtTextureIndex;

    /// <summary>Lower log2-luminance bound for false-color diagnostics.</summary>
    public float FalseColorMinimumEv;

    /// <summary>Upper log2-luminance bound for false-color diagnostics.</summary>
    public float FalseColorMaximumEv;

    /// <summary>Bindless texture index for the optional baked SDR display/view LUT.</summary>
    public uint PhysicalDisplayViewLutIndex;

    /// <summary>Bindless texture index for the physical-grade scene-linear LUT.</summary>
    public uint PhysicalGradeLutIndex;

}
