using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>Describes a directional light's direction, color, intensity, shadow setting, and light-space projection.</summary>
public struct DirectionalLight
{
    /// <summary>The direction toward the scene; physical mode requires a finite non-zero vector.</summary>
    public Vector3 Direction;
    /// <summary>The linear RGB color, used as chromaticity and normalized to unit Y in physical mode.</summary>
    public Vector3 Color;
    /// <summary>The intensity; lux in physical mode and the existing artistic scale in legacy mode.</summary>
    public float Intensity;
    /// <summary>The photometric profile; legacy preserves the historical artistic intensity scale.</summary>
    public LightPhotometryMode PhotometryMode;
    /// <summary>Color temperature from 1000 K through 25000 K; zero uses <see cref="Color"/> as the chromaticity input.</summary>
    public float ColorTemperatureKelvin;
    /// <summary>The casts shadows.</summary>
    public bool CastsShadows;
    /// <summary>The light view projection.</summary>
    public Matrix4x4 LightViewProjection;

    /// <summary>Creates default.</summary>
    public static DirectionalLight CreateDefault()
    {
        var dir = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        var view = Matrix4x4.CreateLookAt(-dir * 12f, Vector3.Zero, Vector3.UnitY);
        var proj = Matrix4x4.CreateOrthographic(12f, 12f, 0.5f, 30f);
        return new DirectionalLight
        {
            Direction = dir,
            Color = new Vector3(1.0f, 0.96f, 0.90f),
            Intensity = 2.4f,
            CastsShadows = true,
            LightViewProjection = view * proj
        };
    }
}
