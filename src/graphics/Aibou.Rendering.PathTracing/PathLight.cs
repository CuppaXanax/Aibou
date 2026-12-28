using System.Numerics;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;
using Aibou.Shaders;

namespace Aibou.Rendering.Dynamic;

/// <summary>A point or spot light resolved the way raster lighting resolves it, for CPU transport and GPU upload.</summary>
internal readonly record struct PathLight(
    Vector3 Position,
    float Range,
    Vector3 Color,
    float Intensity,
    Vector3 Direction,
    float Type,
    float InnerCosine,
    float OuterCosine,
    float SourceRadius,
    bool CastShadows,
    ushort LinkMask,
    LightProfile? Cookie,
    LightProfile? Ies)
{
    internal const int ProfileSize = 64;
    internal const int ProfileVectors = ProfileSize * ProfileSize / 4;

    internal bool IsSpot => PathLightModule.IsSpot(Type);

    internal static PathLight From(in PointLight light)
    {
        bool physical = light.PhotometryMode == LightPhotometryMode.Physical;
        return new PathLight(
            light.Position,
            light.Range,
            physical && light.Intensity > 0f
                ? Photometry.ValidatePhysicalLocal(light.Position, Vector3.Zero, light.Range, light.Intensity, light.Color,
                    light.ColorTemperatureKelvin, light.SourceRadiusMeters, false, 0f, 0f)
                : light.Color,
            light.Intensity,
            Vector3.Zero,
            !physical ? PathLightModule.LegacyPoint
                : light.UseRangeAttenuation ? PathLightModule.RangedPhysicalPoint : PathLightModule.PhysicalPoint,
            1f,
            -1f,
            light.SourceRadiusMeters,
            light.CastShadows,
            light.LightLinkMask,
            null,
            light.IesProfile);
    }

    internal static PathLight From(in SpotLight light)
    {
        bool physical = light.PhotometryMode == LightPhotometryMode.Physical;
        return new PathLight(
            light.Position,
            light.Range,
            physical && light.Intensity > 0f
                ? Photometry.ValidatePhysicalLocal(light.Position, light.Direction, light.Range, light.Intensity, light.Color,
                    light.ColorTemperatureKelvin, light.SourceRadiusMeters, true, light.InnerCosAngle, light.OuterCosAngle)
                : light.Color,
            light.Intensity,
            Vector3.Normalize(light.Direction),
            !physical ? PathLightModule.LegacySpot
                : light.UseRangeAttenuation ? PathLightModule.RangedPhysicalSpot : PathLightModule.PhysicalSpot,
            light.InnerCosAngle,
            light.OuterCosAngle,
            light.SourceRadiusMeters,
            light.CastShadows,
            light.LightLinkMask,
            light.Cookie,
            light.IesProfile);
    }

    /// <summary>Returns whether light linking lets this light reach a receiver.</summary>
    internal bool Reaches(uint objectMask) => PathLightModule.Reaches(LinkMask, objectMask);

    /// <summary>Returns unshadowed irradiance on a surface facing the light.</summary>
    /// <param name="direction">The unit direction from the receiver to the light.</param>
    /// <param name="distance">The distance to the light.</param>
    internal Vector3 Irradiance(Vector3 direction, float distance)
    {
        float scale = PathLightModule.DistanceAttenuation(Type, distance, Range, SourceRadius);
        if (!(scale > 0f))
        {
            return Vector3.Zero;
        }

        Float3 l = new(direction.X, direction.Y, direction.Z);
        Float3 axis = new(Direction.X, Direction.Y, Direction.Z);
        if (IsSpot)
        {
            scale *= ShaderMath.Smoothstep(OuterCosine, InnerCosine, Vector3.Dot(-direction, Direction));
            if (scale > 0f && Cookie is not null)
            {
                Float3 uv = LightProfileMappingModule.CookieCoordinates(axis, OuterCosine, l);
                scale *= uv.z > 0f ? Cookie.Sample(uv.x, uv.y) : 0f;
            }
        }
        if (scale > 0f && Ies is not null)
        {
            Float2 uv = LightProfileMappingModule.IesCoordinates(IsSpot, axis, l);
            scale *= Ies.Sample(uv.x, uv.y);
        }
        return Color * (Intensity * scale);
    }

    /// <summary>Writes the GPU form. Profile slots are absolute vector offsets in the data buffer; zero means none.</summary>
    internal void Pack(Span<Vector4> data, int cookieSlot, int iesSlot)
    {
        data[0] = new Vector4(Position, Range);
        data[1] = new Vector4(Color, Intensity);
        data[2] = new Vector4(Direction, Type);
        data[3] = new Vector4(InnerCosine, OuterCosine, SourceRadius, CastShadows ? 1f : 0f);
        data[4] = new Vector4(LinkMask, cookieSlot, iesSlot, 0f);
    }

    /// <summary>Bakes a profile at the raster resolution, four samples per vector.</summary>
    internal static void PackProfile(Span<Vector4> data, LightProfile profile)
    {
        profile.Bake(System.Runtime.InteropServices.MemoryMarshal.Cast<Vector4, float>(data[..ProfileVectors]), ProfileSize, ProfileSize);
    }
}