using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Authorable fiber scattering and transmission parameters for hair cards and strands.</summary>
public struct HairFiberProfile
{
    /// <summary>Cuticle scale tilt shift in radians (typical human hair ~0.05..0.10 rad).</summary>
    public float CuticleShiftRadians;

    /// <summary>Forward transmission (TT) strength in backlit views, in [0, 4].</summary>
    public float Transmission;

    /// <summary>Secondary internal reflection (TRT) color tint.</summary>
    public Vector3 SecondaryTint;

    /// <summary>Dual-scattering / clump self-shadowing strength in [0, 1].</summary>
    public float SelfShadowStrength;

    /// <summary>Longitudinal roughness along the fiber axis in [0.04, 1].</summary>
    public float LongitudinalRoughness;

    /// <summary>Azimuthal roughness around the fiber cross-section in [0.04, 1].</summary>
    public float AzimuthalRoughness;

    /// <summary>Default natural hair fiber profile.</summary>
    public static HairFiberProfile Default => new()
    {
        CuticleShiftRadians = 0.08f,
        Transmission = 0.85f,
        SecondaryTint = new Vector3(0.82f, 0.58f, 0.36f),
        SelfShadowStrength = 0.55f,
        LongitudinalRoughness = 0.28f,
        AzimuthalRoughness = 0.38f
    };

    /// <summary>Returns a copy with all fields clamped to safe, finite ranges.</summary>
    public readonly HairFiberProfile Sanitized() => new()
    {
        CuticleShiftRadians = ClampFinite(CuticleShiftRadians, -0.35f, 0.35f, 0.08f),
        Transmission = ClampFinite(Transmission, 0f, 4f, 0.85f),
        SecondaryTint = new Vector3(
            ClampFinite(SecondaryTint.X, 0f, 2f, 0.82f),
            ClampFinite(SecondaryTint.Y, 0f, 2f, 0.58f),
            ClampFinite(SecondaryTint.Z, 0f, 2f, 0.36f)),
        SelfShadowStrength = ClampFinite(SelfShadowStrength, 0f, 1f, 0.55f),
        LongitudinalRoughness = ClampFinite(LongitudinalRoughness, 0.04f, 1f, 0.28f),
        AzimuthalRoughness = ClampFinite(AzimuthalRoughness, 0.04f, 1f, 0.38f)
    };

    /// <summary>Writes this hair fiber profile into a material asset.</summary>
    public readonly void ApplyTo(AibouMaterial material, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        HairFiberProfile h = Sanitized();
        material.SetScalar(MaterialParameterNames.PrincipledMode, 8f);
        material.SetScalar(MaterialParameterNames.PrincipledWeight, Math.Clamp(weight, 0f, 1f));
        material.SetScalar(MaterialParameterNames.HairCuticleShift, h.CuticleShiftRadians);
        material.SetScalar(MaterialParameterNames.HairTransmission, h.Transmission);
        material.SetVector(MaterialParameterNames.HairSecondaryTint, new Vector4(h.SecondaryTint, 1f));
        material.SetScalar(MaterialParameterNames.HairSelfShadowStrength, h.SelfShadowStrength);
        material.SetScalar(MaterialParameterNames.HairLongitudinalRoughness, h.LongitudinalRoughness);
        material.SetScalar(MaterialParameterNames.HairAzimuthalRoughness, h.AzimuthalRoughness);
    }

    /// <summary>Reads a hair fiber profile from a material asset.</summary>
    public static HairFiberProfile FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        HairFiberProfile h = Default;
        if (material.Scalars.TryGetValue(MaterialParameterNames.HairCuticleShift, out float shift))
        {
            h.CuticleShiftRadians = shift;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.HairTransmission, out float tt))
        {
            h.Transmission = tt;
        }
        if (material.Vectors.TryGetValue(MaterialParameterNames.HairSecondaryTint, out Vector4 tint))
        {
            h.SecondaryTint = new Vector3(tint.X, tint.Y, tint.Z);
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.HairSelfShadowStrength, out float shadow))
        {
            h.SelfShadowStrength = shadow;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.HairLongitudinalRoughness, out float longRough))
        {
            h.LongitudinalRoughness = longRough;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.HairAzimuthalRoughness, out float azRough))
        {
            h.AzimuthalRoughness = azRough;
        }
        return h.Sanitized();
    }

    private static float ClampFinite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
