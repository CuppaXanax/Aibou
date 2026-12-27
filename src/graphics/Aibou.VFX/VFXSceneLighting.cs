using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering;

namespace Aibou.VFX;

/// <summary>Compact scene-lighting snapshot for VFX renderers.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VFXSceneLighting
{
    private const int MaximumPointLights = 4;
    /// <summary>Direction toward the directional sun.</summary>
    public Vector3 SunDirection;
    /// <summary>Directional sun radiance.</summary>
    public Vector3 SunColor;
    /// <summary>Ambient diffuse radiance from scene IBL and ground bounce.</summary>
    public Vector3 Ambient;
    /// <summary>Active point-light count copied from the scene.</summary>
    public int PointLightCount;
    /// <summary>Fixed-size point-light prefix, bounded to four lights.</summary>
    public VFXPointLightData Point0, Point1, Point2, Point3;

    /// <summary>Copies the active sun, ambient approximation and first four point lights from a render scene.</summary>
    public static VFXSceneLighting FromScene(RenderScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        DirectionalLight sun = scene.SunLight;
        Vector3 sunDirection = sun.Direction.LengthSquared() > 1e-8f ? Vector3.Normalize(-sun.Direction) : Vector3.UnitY;
        var result = new VFXSceneLighting
        {
            SunDirection = sunDirection,
            SunColor = Vector3.Max(Vector3.Zero, sun.Color) * MathF.Max(0f, sun.Intensity),
            Ambient = Vector3.Max(Vector3.Zero, scene.Sky.GroundAlbedo) * MathF.Max(0f, scene.Sky.IblIntensity),
            PointLightCount = Math.Clamp(scene.PointLightCount, 0, Math.Min(scene.PointLights.Length, MaximumPointLights))
        };
        for (int i = 0; i < result.PointLightCount; i++)
        {
            PointLight light = scene.PointLights[i];
            VFXPointLightData data = new(light.Position, MathF.Max(0f, light.Range),
                Vector3.Max(Vector3.Zero, light.Color) * MathF.Max(0f, light.Intensity));
            switch (i)
            {
                case 0:
                    result.Point0 = data;
                    break;
                case 1:
                    result.Point1 = data;
                    break;
                case 2:
                    result.Point2 = data;
                    break;
                case 3:
                    result.Point3 = data;
                    break;
            }
        }
        return result;
    }
}
