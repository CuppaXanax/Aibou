using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Authorable eye and cornea optics parameters (refraction, iris recession, limbus darkening, corneal specular).</summary>
public struct EyeOpticsProfile
{
    /// <summary>Corneal index of refraction (human cornea ~1.376).</summary>
    public float CorneaIor;

    /// <summary>Normalized recessed depth of the iris behind the cornea in [0, 1].</summary>
    public float IrisDepth;

    /// <summary>Darkening of the limbus transition ring around the iris in [0, 1].</summary>
    public float LimbusDarkening;

    /// <summary>Wet corneal surface perceptual roughness in [0.02, 0.5].</summary>
    public float CorneaRoughness;

    /// <summary>Linear RGB iris pigment tint.</summary>
    public Vector3 IrisColor;

    /// <summary>Internal corneal caustic focus strength on the opposite side of the iris in [0, 2].</summary>
    public float CausticsStrength;

    /// <summary>Default human anatomical eye optics.</summary>
    public static EyeOpticsProfile Default => new()
    {
        CorneaIor = 1.376f,
        IrisDepth = 0.24f,
        LimbusDarkening = 0.35f,
        CorneaRoughness = 0.04f,
        IrisColor = new Vector3(0.26f, 0.38f, 0.52f),
        CausticsStrength = 0.65f
    };

    /// <summary>Returns a copy with all fields clamped to safe, finite optical ranges.</summary>
    public readonly EyeOpticsProfile Sanitized() => new()
    {
        CorneaIor = ClampFinite(CorneaIor, 1.0f, 2.0f, 1.376f),
        IrisDepth = ClampFinite(IrisDepth, 0f, 1f, 0.24f),
        LimbusDarkening = ClampFinite(LimbusDarkening, 0f, 1f, 0.35f),
        CorneaRoughness = ClampFinite(CorneaRoughness, 0.02f, 0.5f, 0.04f),
        IrisColor = new Vector3(
            ClampFinite(IrisColor.X, 0f, 2f, 0.26f),
            ClampFinite(IrisColor.Y, 0f, 2f, 0.38f),
            ClampFinite(IrisColor.Z, 0f, 2f, 0.52f)),
        CausticsStrength = ClampFinite(CausticsStrength, 0f, 2f, 0.65f)
    };

    /// <summary>Writes this eye optics profile into a material asset.</summary>
    public readonly void ApplyTo(AibouMaterial material, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        EyeOpticsProfile e = Sanitized();
        material.SetScalar(MaterialParameterNames.PrincipledMode, 7f);
        material.SetScalar(MaterialParameterNames.PrincipledWeight, Math.Clamp(weight, 0f, 1f));
        material.SetScalar(MaterialParameterNames.EyeCorneaIor, e.CorneaIor);
        material.SetScalar(MaterialParameterNames.EyeIrisDepth, e.IrisDepth);
        material.SetScalar(MaterialParameterNames.EyeLimbusDarkening, e.LimbusDarkening);
        material.SetScalar(MaterialParameterNames.EyeCorneaRoughness, e.CorneaRoughness);
        material.SetVector(MaterialParameterNames.EyeIrisColor, new Vector4(e.IrisColor, e.CausticsStrength));
    }

    /// <summary>Reads an eye optics profile from a material asset.</summary>
    public static EyeOpticsProfile FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        EyeOpticsProfile e = Default;
        if (material.Scalars.TryGetValue(MaterialParameterNames.EyeCorneaIor, out float ior))
        {
            e.CorneaIor = ior;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.EyeIrisDepth, out float depth))
        {
            e.IrisDepth = depth;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.EyeLimbusDarkening, out float limbus))
        {
            e.LimbusDarkening = limbus;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.EyeCorneaRoughness, out float rough))
        {
            e.CorneaRoughness = rough;
        }
        if (material.Vectors.TryGetValue(MaterialParameterNames.EyeIrisColor, out Vector4 iris))
        {
            e.IrisColor = new Vector3(iris.X, iris.Y, iris.Z);
            if (iris.W >= 0f)
            {
                e.CausticsStrength = iris.W;
            }
        }
        return e.Sanitized();
    }

    private static float ClampFinite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
