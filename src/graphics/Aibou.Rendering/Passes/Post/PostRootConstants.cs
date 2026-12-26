using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for the post-process tone-mapping pass (48 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PostRootConstants
{
    internal const int WordCount = 48;

    /// <summary>Bindless texture index of the HDR color buffer.</summary>
    public uint HdrTextureIndex;

    /// <summary>Linear exposure scale applied before tone mapping.</summary>
    public float Exposure;

    /// <summary>Vignette darkening strength.</summary>
    public float VignetteStrength;

    /// <summary>Elapsed application time in seconds.</summary>
    public float TimeSeconds;

    /// <summary>Post-process flags (bit 0 = debug bypass; bits 2-5 = retro effects).</summary>
    public uint Flags;

    /// <summary>Tone mapping operator (<see cref="Aibou.Rendering.TonemapMode"/>).</summary>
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
    /// <summary>Constant buffer padding.</summary>
    public uint Padding2;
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
    /// <summary>Alignment padding before the tint vector.</summary>
    public uint TonemapPadding;
    /// <summary>Post-tone-map RGB tint.</summary>
    public Vector3 TonemapTint;
    /// <summary>Trailing constant buffer alignment padding.</summary>
    public uint TonemapTailPadding;

    /// <summary>Physical imaging flags (bit 0 = enabled, bit 1 = luminance false color).</summary>
    public uint ImagingFlags;

    /// <summary>Physical exposure gain, used instead of the legacy exposure when imaging is enabled.</summary>
    public float PhysicalExposure;

    /// <summary>Local exposure strength in [0, 1].</summary>
    public float LocalExposureStrength;

    /// <summary>Local exposure neighborhood half-width in pixels.</summary>
    public float LocalExposureRadiusPixels;

    /// <summary>Linear white-balance gains applied to scene-linear RGB.</summary>
    public Vector3 WhiteBalanceGains;

    /// <summary>Physical display transform selection.</summary>
    public uint PhysicalDisplayTransform;

    /// <summary>Lower log2-luminance bound for false-color diagnostics.</summary>
    public float FalseColorMinimumEv;

    /// <summary>Upper log2-luminance bound for false-color diagnostics.</summary>
    public float FalseColorMaximumEv;

    /// <summary>Physical luminance unit displayed by diagnostics.</summary>
    public uint PhysicalLuminanceUnit;

    /// <summary>Bindless texture index for the physical-grade scene-linear LUT.</summary>
    public uint PhysicalGradeLutIndex;

    /// <summary>Animated procedural film-grain amount.</summary>
    public float FilmGrainIntensity;

    /// <summary>Screen-edge chromatic aberration in pixel units.</summary>
    public float ChromaticAberration;

    /// <summary>Radial lens distortion in normalized screen coordinates.</summary>
    public float LensDistortion;

    /// <summary>Procedural lens flare intensity.</summary>
    public float LensFlareIntensity;

    /// <summary>Lens-dirt modulation intensity.</summary>
    public float LensDirtIntensity;

    /// <summary>Bindless lens-dirt texture index, or uint.MaxValue.</summary>
    public uint LensDirtTextureIndex;

    /// <summary>Bindless texture index for the optional baked SDR display/view LUT.</summary>
    public uint PhysicalDisplayViewLutIndex;

    /// <summary>Trailing constant-buffer alignment padding.</summary>
    public uint EffectsPadding1;
}
