using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Authorable fabric sheen, subsurface wrap, and thin-cloth transmission parameters.</summary>
public struct FabricMaterialProfile
{
    /// <summary>Linear RGB sheen tint.</summary>
    public Vector3 SheenColor;

    /// <summary>Sheen perceptual roughness in [0.1, 1].</summary>
    public float SheenRoughness;

    /// <summary>Subsurface terminator wrap for soft cloth in [0, 1].</summary>
    public float SubsurfaceWrap;

    /// <summary>Thin-cloth back-lit transmission strength in [0, 2].</summary>
    public float Transmission;

    /// <summary>Default woven fabric profile.</summary>
    public static FabricMaterialProfile Default => new()
    {
        SheenColor = new Vector3(0.95f, 0.93f, 0.90f),
        SheenRoughness = 0.55f,
        SubsurfaceWrap = 0.25f,
        Transmission = 0.15f
    };

    /// <summary>Returns a copy with all fields clamped to safe, finite ranges.</summary>
    public readonly FabricMaterialProfile Sanitized() => new()
    {
        SheenColor = new Vector3(
            ClampFinite(SheenColor.X, 0f, 2f, 0.95f),
            ClampFinite(SheenColor.Y, 0f, 2f, 0.93f),
            ClampFinite(SheenColor.Z, 0f, 2f, 0.90f)),
        SheenRoughness = ClampFinite(SheenRoughness, 0.1f, 1f, 0.55f),
        SubsurfaceWrap = ClampFinite(SubsurfaceWrap, 0f, 1f, 0.25f),
        Transmission = ClampFinite(Transmission, 0f, 2f, 0.15f)
    };

    /// <summary>Writes this fabric profile into a material asset.</summary>
    public readonly void ApplyTo(AibouMaterial material, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        FabricMaterialProfile f = Sanitized();
        material.SetScalar(MaterialParameterNames.PrincipledMode, 2f);
        material.SetScalar(MaterialParameterNames.PrincipledWeight, Math.Clamp(weight, 0f, 1f));
        material.SetVector(MaterialParameterNames.FabricSheenColor, new Vector4(f.SheenColor, 1f));
        material.SetScalar(MaterialParameterNames.FabricSheenRoughness, f.SheenRoughness);
        material.SetScalar(MaterialParameterNames.FabricSubsurfaceWrap, f.SubsurfaceWrap);
        material.SetScalar(MaterialParameterNames.FabricTransmission, f.Transmission);
    }

    /// <summary>Reads a fabric profile from a material asset.</summary>
    public static FabricMaterialProfile FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        FabricMaterialProfile f = Default;
        if (material.Vectors.TryGetValue(MaterialParameterNames.FabricSheenColor, out Vector4 sheen))
        {
            f.SheenColor = new Vector3(sheen.X, sheen.Y, sheen.Z);
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.FabricSheenRoughness, out float rough))
        {
            f.SheenRoughness = rough;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.FabricSubsurfaceWrap, out float wrap))
        {
            f.SubsurfaceWrap = wrap;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.FabricTransmission, out float trans))
        {
            f.Transmission = trans;
        }
        return f.Sanitized();
    }

    private static float ClampFinite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
