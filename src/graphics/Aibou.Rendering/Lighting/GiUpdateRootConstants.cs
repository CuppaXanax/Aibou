using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the RSM-injected probe GI atlas update pass (8 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GiUpdateRootConstants
{
    /// <summary>Bindless texture index of the previous frame's probe atlas.</summary>
    public uint PrevAtlasIdx;

    /// <summary>Current frame index for stratified RSM jitter.</summary>
    public uint FrameIndex;

    /// <summary>Number of RSM virtual point light samples per probe texel (64).</summary>
    public uint SamplesPerProbe;

    /// <summary>Packed sun color * intensity scale or flags (bit 0 = first frame reset).</summary>
    public uint Flags;

    /// <summary>Temporal blend factor (0.1 for steady-state hysteresis, 1.0 on first frame).</summary>
    public float Hysteresis;

    /// <summary>World-space area represented by one RSM texel.</summary>
    public float TexelArea;

    /// <summary>Minimum squared distance clamp (<c>spacing * spacing</c>) to prevent VPL singularities.</summary>
    public float MinDist2;

    /// <summary>Sun direct irradiance scale (<c>SunLight.Intensity</c>).</summary>
    public float SunIntensity;
}
