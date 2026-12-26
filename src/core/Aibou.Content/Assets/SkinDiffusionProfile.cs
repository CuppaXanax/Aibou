using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Authorable physical skin diffusion profile and dual-lobe specular settings.</summary>
public struct SkinDiffusionProfile
{
    /// <summary>Per-channel diffusion radii in millimetres (RGB); longer red radius warms the shadow terminator.</summary>
    public Vector3 DiffusionRadiusMillimeters;

    /// <summary>Falloff exponent shaping diffusion decay across the terminator.</summary>
    public float Falloff;

    /// <summary>Linear RGB subsurface scatter tint.</summary>
    public Vector3 ScatterColor;

    /// <summary>Subsurface scatter strength in [0, 4].</summary>
    public float ScatterStrength;

    /// <summary>Perceptual roughness of the secondary broad/pore GGX specular lobe.</summary>
    public float DualLobeRoughness;

    /// <summary>Blend weight of the secondary broad specular lobe in [0, 1].</summary>
    public float DualLobeWeight;

    /// <summary>Back-lit Beer-Lambert transmission strength in [0, 4].</summary>
    public float Transmission;

    /// <summary>Optical thickness in metres for back-lit transmission attenuation.</summary>
    public float ThicknessMeters;

    /// <summary>Default balanced skin diffusion profile.</summary>
    public static SkinDiffusionProfile Default => FromPreset(SkinDiffusionPreset.Default);

    /// <summary>Returns a physically motivated skin diffusion preset.</summary>
    public static SkinDiffusionProfile FromPreset(SkinDiffusionPreset preset) => preset switch
    {
        SkinDiffusionPreset.Caucasian => new SkinDiffusionProfile
        {
            DiffusionRadiusMillimeters = new Vector3(3.67f, 1.37f, 0.68f),
            Falloff = 1.2f,
            ScatterColor = new Vector3(1.0f, 0.28f, 0.14f),
            ScatterStrength = 0.65f,
            DualLobeRoughness = 0.72f,
            DualLobeWeight = 0.28f,
            Transmission = 0.55f,
            ThicknessMeters = 0.012f
        },
        SkinDiffusionPreset.Warm => new SkinDiffusionProfile
        {
            DiffusionRadiusMillimeters = new Vector3(2.90f, 1.10f, 0.52f),
            Falloff = 1.35f,
            ScatterColor = new Vector3(0.95f, 0.24f, 0.10f),
            ScatterStrength = 0.55f,
            DualLobeRoughness = 0.68f,
            DualLobeWeight = 0.30f,
            Transmission = 0.45f,
            ThicknessMeters = 0.015f
        },
        SkinDiffusionPreset.Deep => new SkinDiffusionProfile
        {
            DiffusionRadiusMillimeters = new Vector3(1.65f, 0.65f, 0.32f),
            Falloff = 1.6f,
            ScatterColor = new Vector3(0.75f, 0.18f, 0.08f),
            ScatterStrength = 0.40f,
            DualLobeRoughness = 0.62f,
            DualLobeWeight = 0.38f,
            Transmission = 0.28f,
            ThicknessMeters = 0.018f
        },
        SkinDiffusionPreset.Stylized => new SkinDiffusionProfile
        {
            DiffusionRadiusMillimeters = new Vector3(4.50f, 1.90f, 0.90f),
            Falloff = 1.0f,
            ScatterColor = new Vector3(1.0f, 0.34f, 0.20f),
            ScatterStrength = 0.80f,
            DualLobeRoughness = 0.78f,
            DualLobeWeight = 0.20f,
            Transmission = 0.65f,
            ThicknessMeters = 0.010f
        },
        _ => new SkinDiffusionProfile
        {
            DiffusionRadiusMillimeters = new Vector3(3.20f, 1.25f, 0.60f),
            Falloff = 1.25f,
            ScatterColor = new Vector3(1.0f, 0.24f, 0.12f),
            ScatterStrength = 0.55f,
            DualLobeRoughness = 0.70f,
            DualLobeWeight = 0.25f,
            Transmission = 0.45f,
            ThicknessMeters = 0.014f
        }
    };

    /// <summary>Returns a copy with all fields clamped to safe, finite physical ranges.</summary>
    public readonly SkinDiffusionProfile Sanitized() => new()
    {
        DiffusionRadiusMillimeters = new Vector3(
            ClampFinite(DiffusionRadiusMillimeters.X, 0.05f, 25f, 3.2f),
            ClampFinite(DiffusionRadiusMillimeters.Y, 0.05f, 25f, 1.25f),
            ClampFinite(DiffusionRadiusMillimeters.Z, 0.05f, 25f, 0.6f)),
        Falloff = ClampFinite(Falloff, 0.25f, 8f, 1.25f),
        ScatterColor = new Vector3(
            ClampFinite(ScatterColor.X, 0f, 4f, 1f),
            ClampFinite(ScatterColor.Y, 0f, 4f, 0.24f),
            ClampFinite(ScatterColor.Z, 0f, 4f, 0.12f)),
        ScatterStrength = ClampFinite(ScatterStrength, 0f, 4f, 0.55f),
        DualLobeRoughness = ClampFinite(DualLobeRoughness, 0.04f, 1f, 0.70f),
        DualLobeWeight = ClampFinite(DualLobeWeight, 0f, 1f, 0.25f),
        Transmission = ClampFinite(Transmission, 0f, 4f, 0.45f),
        ThicknessMeters = ClampFinite(ThicknessMeters, 0.001f, 1f, 0.014f)
    };

    /// <summary>Writes this skin diffusion profile into a material asset for serialization and rendering.</summary>
    public readonly void ApplyTo(AibouMaterial material, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        SkinDiffusionProfile s = Sanitized();
        material.SetScalar(MaterialParameterNames.PrincipledMode, 6f);
        material.SetScalar(MaterialParameterNames.PrincipledWeight, Math.Clamp(weight, 0f, 1f));
        material.SetScalar(MaterialParameterNames.PrincipledThickness, s.ThicknessMeters);
        material.SetVector(MaterialParameterNames.SkinDiffusionRadius, new Vector4(s.DiffusionRadiusMillimeters, s.Falloff));
        material.SetVector(MaterialParameterNames.SkinScatterColor, new Vector4(s.ScatterColor, s.ScatterStrength));
        material.SetScalar(MaterialParameterNames.SkinDualLobeRoughness, s.DualLobeRoughness);
        material.SetScalar(MaterialParameterNames.SkinDualLobeWeight, s.DualLobeWeight);
        material.SetScalar(MaterialParameterNames.SkinTransmission, s.Transmission);
    }

    /// <summary>Reads a skin diffusion profile from a material asset, applying preset and explicit overrides.</summary>
    public static SkinDiffusionProfile FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        SkinDiffusionProfile profile = material.Scalars.TryGetValue(MaterialParameterNames.SkinProfile, out float preset)
            ? FromPreset((SkinDiffusionPreset)Math.Clamp((int)preset, 0, (int)SkinDiffusionPreset.Stylized))
            : Default;

        if (material.Vectors.TryGetValue(MaterialParameterNames.SkinDiffusionRadius, out Vector4 radius))
        {
            profile.DiffusionRadiusMillimeters = new Vector3(radius.X, radius.Y, radius.Z);
            if (radius.W > 0f)
            {
                profile.Falloff = radius.W;
            }
        }
        if (material.Vectors.TryGetValue(MaterialParameterNames.SkinScatterColor, out Vector4 scatter))
        {
            profile.ScatterColor = new Vector3(scatter.X, scatter.Y, scatter.Z);
            if (scatter.W >= 0f)
            {
                profile.ScatterStrength = scatter.W;
            }
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.SkinDualLobeRoughness, out float dualRough))
        {
            profile.DualLobeRoughness = dualRough;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.SkinDualLobeWeight, out float dualWeight))
        {
            profile.DualLobeWeight = dualWeight;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.SkinTransmission, out float transmission))
        {
            profile.Transmission = transmission;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.PrincipledThickness, out float thickness))
        {
            profile.ThicknessMeters = thickness;
        }

        return profile.Sanitized();
    }

    private static float ClampFinite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
