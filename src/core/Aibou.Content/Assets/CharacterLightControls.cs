using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Per-material or per-instance character lighting controls for rim, backlight, indirect balance, and shadow tint.</summary>
public struct CharacterLightControls
{
    private const float ChannelScale = byte.MaxValue;

    /// <summary>Linear RGB rim light tint.</summary>
    public Vector3 RimColor;

    /// <summary>Art-directed grazing rim boost in [0, 4]; zero disables extra rim.</summary>
    public float RimBoost;

    /// <summary>Back-lit transmission and halo boost in [0, 4]; zero keeps the physical baseline.</summary>
    public float BacklightBoost;

    /// <summary>Indirect irradiance multiplier in [0, 4]; 1 preserves physical indirect light.</summary>
    public float IndirectScale;

    /// <summary>Shadow tint RGB color blended into shadowed regions when <see cref="ShadowTintWeight"/> is positive.</summary>
    public Vector3 ShadowTint;

    /// <summary>Shadow tint blend weight in [0, 1]; zero disables shadow tinting.</summary>
    public float ShadowTintWeight;

    /// <summary>Neutral physical defaults that preserve unmodified lighting.</summary>
    public static CharacterLightControls Neutral => new()
    {
        RimColor = Vector3.One,
        RimBoost = 0f,
        BacklightBoost = 0f,
        IndirectScale = 1f,
        ShadowTint = Vector3.Zero,
        ShadowTintWeight = 0f
    };

    /// <summary>Returns <see langword="true"/> when all fields equal the neutral physical defaults.</summary>
    public readonly bool IsNeutral =>
        RimBoost <= 0f &&
        BacklightBoost <= 0f &&
        MathF.Abs(IndirectScale - 1f) < 1e-5f &&
        ShadowTintWeight <= 0f;

    /// <summary>Returns a copy with all fields clamped to safe, finite ranges.</summary>
    public readonly CharacterLightControls Sanitized() => new()
    {
        RimColor = new Vector3(
            ClampFinite(RimColor.X, 0f, 4f, 1f),
            ClampFinite(RimColor.Y, 0f, 4f, 1f),
            ClampFinite(RimColor.Z, 0f, 4f, 1f)),
        RimBoost = ClampFinite(RimBoost, 0f, 4f, 0f),
        BacklightBoost = ClampFinite(BacklightBoost, 0f, 4f, 0f),
        IndirectScale = ClampFinite(IndirectScale, 0f, 4f, 1f),
        ShadowTint = new Vector3(
            ClampFinite(ShadowTint.X, 0f, 1f, 0f),
            ClampFinite(ShadowTint.Y, 0f, 1f, 0f),
            ClampFinite(ShadowTint.Z, 0f, 1f, 0f)),
        ShadowTintWeight = ClampFinite(ShadowTintWeight, 0f, 1f, 0f)
    };

    /// <summary>Writes these character light controls into a material asset.</summary>
    public readonly void ApplyTo(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        CharacterLightControls c = Sanitized();
        material.SetVector(MaterialParameterNames.CharacterRimColor, new Vector4(c.RimColor, c.RimBoost));
        material.SetScalar(MaterialParameterNames.CharacterBacklightBoost, c.BacklightBoost);
        material.SetScalar(MaterialParameterNames.CharacterIndirectScale, c.IndirectScale);
        material.SetVector(MaterialParameterNames.CharacterShadowTint, new Vector4(c.ShadowTint, c.ShadowTintWeight));
    }

    /// <summary>Reads character light controls from a material asset.</summary>
    public static CharacterLightControls FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        CharacterLightControls c = Neutral;
        if (material.Vectors.TryGetValue(MaterialParameterNames.CharacterRimColor, out Vector4 rim))
        {
            c.RimColor = new Vector3(rim.X, rim.Y, rim.Z);
            c.RimBoost = rim.W;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.CharacterBacklightBoost, out float back))
        {
            c.BacklightBoost = back;
        }
        if (material.Scalars.TryGetValue(MaterialParameterNames.CharacterIndirectScale, out float indirect))
        {
            c.IndirectScale = indirect;
        }
        if (material.Vectors.TryGetValue(MaterialParameterNames.CharacterShadowTint, out Vector4 tint))
        {
            c.ShadowTint = new Vector3(tint.X, tint.Y, tint.Z);
            c.ShadowTintWeight = tint.W;
        }
        return c.Sanitized();
    }

    /// <summary>Packs <see cref="ShadowTint"/> and <see cref="ShadowTintWeight"/> into a 32-bit RGBA8 word; zero when disabled.</summary>
    public readonly uint PackShadowTintRgba8()
    {
        CharacterLightControls c = Sanitized();
        if (c.ShadowTintWeight <= 0f)
        {
            return 0u;
        }

        uint r = (uint)Math.Clamp((int)MathF.Round(c.ShadowTint.X * ChannelScale), 0, byte.MaxValue);
        uint g = (uint)Math.Clamp((int)MathF.Round(c.ShadowTint.Y * ChannelScale), 0, byte.MaxValue);
        uint b = (uint)Math.Clamp((int)MathF.Round(c.ShadowTint.Z * ChannelScale), 0, byte.MaxValue);
        uint a = (uint)Math.Clamp((int)MathF.Round(c.ShadowTintWeight * ChannelScale), 1, byte.MaxValue);
        return r | (g << 8) | (b << 16) | (a << 24);
    }

    private static float ClampFinite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
