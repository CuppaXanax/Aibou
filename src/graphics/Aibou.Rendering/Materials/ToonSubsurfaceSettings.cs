using System.Numerics;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Artist controls of the toon subsurface modes, uploaded per object so live edits never touch the shared
/// 128-byte material block.
/// </summary>
/// <remarks>
/// <see cref="MaterialToonLighting.Subsurface"/> uses <see cref="Wrap"/>, <see cref="Thickness"/>, and the transmission
/// controls. <see cref="MaterialToonLighting.SubsurfaceProfile"/> instead derives a per-channel wrap from
/// <see cref="RadiusMillimeters"/> and screen-space curvature, and attenuates transmission per channel with
/// <c>exp(-Thickness * EntryDepth / radius)</c>. Neither mode blurs neighbouring pixels.
/// </remarks>
public struct ToonSubsurfaceSettings
{
    /// <summary>Tint of scattered light (linear RGB), multiplied with the surface base color.</summary>
    public Vector3 ScatterColor;

    /// <summary>Strength of the scattered terminator band, in [0, 4].</summary>
    public float Strength;

    /// <summary>Normalized thickness in [0, 1]; 1 blocks transmission in the wrap mode.</summary>
    public float Thickness;

    /// <summary>Terminator wrap width in [0, 1] of the wrap mode.</summary>
    public float Wrap;

    /// <summary>Strength of back-lit transmission, in [0, 4].</summary>
    public float Transmission;

    /// <summary>Exponent in [1, 64] focusing the transmission lobe around the light seen through the surface.</summary>
    public float TransmissionFocus;

    /// <summary>Bends the transmitted direction toward the surface normal, in [0, 1].</summary>
    public float TransmissionDistortion;

    /// <summary>World-space depth in metres toward the light where transmitted light enters and visibility is sampled.</summary>
    public float EntryDepth;

    /// <summary>Per-channel diffusion radii in millimetres used by the profile mode.</summary>
    public Vector3 RadiusMillimeters;

    /// <summary>Exponent in [0.25, 8] sharpening how quickly profile scattering fades into shadow.</summary>
    public float Falloff;

    /// <summary>Gets the default settings, equal to the <see cref="ToonDiffusionProfile.Skin"/> preset.</summary>
    public static ToonSubsurfaceSettings Default => FromProfile(ToonDiffusionProfile.Skin);

    /// <summary>Creates the settings of a diffusion profile preset.</summary>
    /// <param name="profile">The preset.</param>
    /// <returns>The preset settings.</returns>
    public static ToonSubsurfaceSettings FromProfile(ToonDiffusionProfile profile) => profile switch
    {
        ToonDiffusionProfile.Skin => Create(new(1f, .42f, .30f), .6f, .5f, .35f, .6f, 4f, .2f, .05f, new(36f, 14f, 7f), 1.5f),
        ToonDiffusionProfile.Wax => Create(new(1f, .85f, .6f), .5f, .4f, .5f, .5f, 3f, .3f, .04f, new(20f, 17f, 13f), 1.2f),
        ToonDiffusionProfile.Jade => Create(new(.45f, 1f, .6f), .5f, .3f, .4f, .7f, 3f, .2f, .04f, new(8f, 22f, 13f), 1.3f),
        ToonDiffusionProfile.Fur => Create(new(.55f, .68f, 1f), .55f, .7f, .3f, .35f, 6f, .15f, .03f, new(9f, 13f, 22f), 2f),
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown toon diffusion profile.")
    };

    internal readonly ToonSubsurfaceSettings Sanitized()
    {
        static float Finite(float value, float fallback) => float.IsFinite(value) ? value : fallback;
        static Vector3 Finite3(Vector3 value) => new(Finite(value.X, 0f), Finite(value.Y, 0f), Finite(value.Z, 0f));
        return new ToonSubsurfaceSettings
        {
            ScatterColor = Vector3.Max(Finite3(ScatterColor), Vector3.Zero),
            Strength = Math.Clamp(Finite(Strength, 0f), 0f, 4f),
            Thickness = Math.Clamp(Finite(Thickness, 1f), 0f, 1f),
            Wrap = Math.Clamp(Finite(Wrap, 0f), 0f, 1f),
            Transmission = Math.Clamp(Finite(Transmission, 0f), 0f, 4f),
            TransmissionFocus = Math.Clamp(Finite(TransmissionFocus, 4f), 1f, 64f),
            TransmissionDistortion = Math.Clamp(Finite(TransmissionDistortion, 0f), 0f, 1f),
            EntryDepth = Math.Clamp(Finite(EntryDepth, .05f), 0f, 1f),
            RadiusMillimeters = Vector3.Clamp(Finite3(RadiusMillimeters), new Vector3(.01f), new Vector3(1000f)),
            Falloff = Math.Clamp(Finite(Falloff, 1f), .25f, 8f)
        };
    }

    private static ToonSubsurfaceSettings Create(Vector3 scatter, float strength, float thickness, float wrap,
        float transmission, float focus, float distortion, float depth, Vector3 radius, float falloff) => new()
        {
            ScatterColor = scatter,
            Strength = strength,
            Thickness = thickness,
            Wrap = wrap,
            Transmission = transmission,
            TransmissionFocus = focus,
            TransmissionDistortion = distortion,
            EntryDepth = depth,
            RadiusMillimeters = radius,
            Falloff = falloff
        };
}
