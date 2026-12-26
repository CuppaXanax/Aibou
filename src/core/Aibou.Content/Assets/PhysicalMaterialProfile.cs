using System.Numerics;
using static Aibou.Content.Assets.MaterialParameterNames;

namespace Aibou.Content.Assets;

/// <summary>Stackable physical layers for Standard PBR. Use <see cref="Default"/> as a starting point.</summary>
public struct PhysicalMaterialProfile
{
    /// <summary>Dielectric coat coverage.</summary>
    public float Coat;
    /// <summary>Perceptual coat roughness.</summary>
    public float CoatRoughness;
    /// <summary>Coating index of refraction.</summary>
    public float CoatIor;
    /// <summary>Signed GGX anisotropy. Negative values exchange the axes.</summary>
    public float Anisotropy;
    /// <summary>Brushing angle about the normal in radians.</summary>
    public float Rotation;
    /// <summary>Charlie sheen weight.</summary>
    public float Sheen;
    /// <summary>Linear sheen tint.</summary>
    public Vector3 SheenColor;
    /// <summary>Perceptual sheen roughness.</summary>
    public float SheenRoughness;
    /// <summary>Fraction of dielectric diffuse energy transmitted through the sheet.</summary>
    public float Transmission;
    /// <summary>Linear RGB absorption coefficients in inverse metres.</summary>
    public Vector3 Absorption;
    /// <summary>Thin film coverage.</summary>
    public float Iridescence;
    /// <summary>Film index of refraction.</summary>
    public float FilmIor;

    /// <summary>Uncoated substrate with all optional lobes disabled.</summary>
    public static PhysicalMaterialProfile Default => new()
    {
        CoatRoughness = 0.2f, CoatIor = 1.5f, FilmIor = 1.45f,
        SheenColor = Vector3.One, SheenRoughness = 0.55f
    };

    /// <summary>Clamps live edits and substitutes defaults for non-finite inputs.</summary>
    public readonly PhysicalMaterialProfile Sanitized() => new()
    {
        Coat = Bound(Coat),
        CoatRoughness = Bound(CoatRoughness, 0.04f, 1f, 0.2f),
        CoatIor = Bound(CoatIor, 1f, 3f, 1.5f),
        Anisotropy = Bound(Anisotropy, -0.99f, 0.99f),
        Rotation = Bound(Rotation, -MathF.Tau, MathF.Tau),
        Sheen = Bound(Sheen),
        SheenColor = ClampColor(SheenColor, 1f, 1f),
        SheenRoughness = Bound(SheenRoughness, 0.1f, 1f, 0.55f),
        Transmission = Bound(Transmission),
        Absorption = ClampColor(Absorption, 10000f, 0f),
        Iridescence = Bound(Iridescence),
        FilmIor = Bound(FilmIor, 1f, 3f, 1.45f)
    };

    /// <summary>Enables layered PBR without changing the substrate, optical thickness or film thickness.</summary>
    public readonly void ApplyTo(AibouMaterial material, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        PhysicalMaterialProfile p = Sanitized();
        material.SetScalar(PrincipledMode, 11f);
        material.SetScalar(PrincipledWeight, Bound(weight));
        material.SetScalar(PhysicalCoat, p.Coat);
        material.SetScalar(PhysicalCoatRoughness, p.CoatRoughness);
        material.SetScalar(PhysicalCoatIor, p.CoatIor);
        material.SetScalar(PhysicalAnisotropy, p.Anisotropy);
        material.SetScalar(PhysicalRotation, p.Rotation);
        material.SetScalar(PhysicalSheen, p.Sheen);
        material.SetVector(FabricSheenColor, new Vector4(p.SheenColor, 1f));
        material.SetScalar(FabricSheenRoughness, p.SheenRoughness);
        material.SetScalar(PhysicalTransmission, p.Transmission);
        material.SetVector(PhysicalAbsorption, new Vector4(p.Absorption, 0f));
        material.SetScalar(PhysicalIridescence, p.Iridescence);
        material.SetScalar(PhysicalFilmIor, p.FilmIor);
    }

    /// <summary>Reads the layered controls from a material.</summary>
    public static PhysicalMaterialProfile FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Vector4 tint = material.GetVector(FabricSheenColor, Vector4.One);
        Vector4 sigma = material.GetVector(PhysicalAbsorption);
        return new PhysicalMaterialProfile
        {
            Coat = material.GetScalar(PhysicalCoat),
            CoatRoughness = material.GetScalar(PhysicalCoatRoughness, 0.2f),
            CoatIor = material.GetScalar(PhysicalCoatIor, 1.5f),
            Anisotropy = material.GetScalar(PhysicalAnisotropy),
            Rotation = material.GetScalar(PhysicalRotation),
            Sheen = material.GetScalar(PhysicalSheen),
            SheenColor = new Vector3(tint.X, tint.Y, tint.Z),
            SheenRoughness = material.GetScalar(FabricSheenRoughness, 0.55f),
            Transmission = material.GetScalar(PhysicalTransmission),
            Absorption = new Vector3(sigma.X, sigma.Y, sigma.Z),
            Iridescence = material.GetScalar(PhysicalIridescence),
            FilmIor = material.GetScalar(PhysicalFilmIor, 1.45f)
        }.Sanitized();
    }

    private static Vector3 ClampColor(Vector3 c, float max, float fallback) =>
        new(Bound(c.X, 0f, max, fallback), Bound(c.Y, 0f, max, fallback), Bound(c.Z, 0f, max, fallback));

    private static float Bound(float value, float min = 0f, float max = 1f, float fallback = 0f) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
