using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Shaders.Modules.Lighting;

namespace Aibou.Rendering.Outdoors;

/// <summary>Immutable raster water recipe. Pair its material with tiles built from the same recipe.</summary>
public sealed record WaterSurface
{
    private float Strength { get; init; } = 0.35f;
    private float Speed { get; init; } = 1f;
    private Vector3 Shallow { get; init; } = new(0.21f, 0.65f, 0.56f);
    private Vector3 Deep { get; init; } = new(0.01f, 0.09f, 0.16f);
    private float Extinction { get; init; } = 0.65f;
    private float Roughness { get; init; } = 0.22f;
    private float FoamDepth { get; init; } = 0.45f;
    private Vector3 Foam { get; init; } = new(0.92f, 0.97f, 1f);
    private Vector2 Flow { get; init; }

    /// <summary>Sets the two-swell amplitude scale (0.9 m peak per unit) and time multiplier.</summary>
    public WaterSurface WithWaves(float strength, float speed = 1f) => this with
    {
        Strength = Range(strength, 0f, 10f, nameof(strength)),
        Speed = Range(speed, 0f, 10f, nameof(speed))
    };

    /// <summary>Sets linear bed and deep radiance, extinction per metre and glint roughness.</summary>
    public WaterSurface WithOptics(Vector3 shallow, Vector3 deep, float extinction, float roughness = 0.22f) => this with
    {
        Shallow = Color(shallow, nameof(shallow)),
        Deep = Color(deep, nameof(deep)),
        Extinction = Range(extinction, 0.0001f, 100f, nameof(extinction)),
        Roughness = Range(roughness, 0.04f, 1f, nameof(roughness))
    };

    /// <summary>Sets the depth in metres at which shoreline foam disappears (zero disables it).</summary>
    public WaterSurface WithFoam(float depth, Vector3 color) => this with
    {
        FoamDepth = Range(depth, 0f, 100f, nameof(depth)),
        Foam = Color(color, nameof(color))
    };

    /// <summary>Sets horizontal current velocity in metres per second.</summary>
    public WaterSurface WithFlow(Vector2 flow)
    {
        if (!float.IsFinite(flow.X) || !float.IsFinite(flow.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(flow));
        }

        return this with { Flow = flow };
    }

    /// <summary>Samples vertical offset in metres and the unit surface normal at global coordinates.</summary>
    public (float Height, Vector3 Normal) Sample(double x, double z, float seconds)
    {
        if (!double.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if (!double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(z));
        }
        float time = Range(seconds * Speed, -1e30f, 1e30f, nameof(seconds));
        var phase = WaterOpticsPhase.FromGlobalAnchor(x, z);
        var normal = WaterOptics.WaterNormal(default, phase, time, Strength);
        return (WaterOptics.WaterHeight(default, phase, time, Strength), new(normal.x, normal.y, normal.z));
    }

    /// <summary>Returns world water height, matching shader normal, flow, shoreline foam and underwater blend.</summary>
    public WaterSurfaceSample SampleWaterSurface(double x, double z, float seconds, float? level = null,
        float depth = 1000f, WaterBodyDescriptor? body = null, float? cameraHeight = null)
    {
        if (level.HasValue && !float.IsFinite(level.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }

        if (!(float.IsFinite(depth) || float.IsPositiveInfinity(depth)) || depth < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(depth));
        }
        if (cameraHeight.HasValue && !float.IsFinite(cameraHeight.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(cameraHeight));
        }
        float waterLevel = level ?? body?.Level ?? 0f;
        if (body is not null && !body.Contains(x, z))
        {
            return new(waterLevel, Vector3.UnitY, Vector3.Zero, 0f, 0f);
        }

        (float height, Vector3 normal) = Sample(x, z, seconds);
        float time = seconds * Speed;
        var phase = WaterOpticsPhase.FromGlobalAnchor(x, z);
        float angleA = phase.x + time * 1.1f;
        float angleB = phase.y - time * 0.83f;
        float verticalVelocity = Strength * (0.55f * MathF.Cos(angleA) * 1.1f +
            0.35f * MathF.Cos(angleB) * 0.83f) * Speed;
        Vector2 flow = body?.Flow ?? Flow;
        float surfaceHeight = waterLevel + height;
        float underwaterBlend = 0f;
        if (cameraHeight is float cameraY)
        {
            float t = Math.Clamp((surfaceHeight - cameraY + 0.2f) / 0.4f, 0f, 1f);
            underwaterBlend = t * t * (3f - 2f * t);
        }
        return new(surfaceHeight, normal, new Vector3(flow.X, verticalVelocity, flow.Y),
            WaterOptics.WaterFoam(depth, FoamDepth), underwaterBlend);
    }

    /// <summary>Creates the opaque PBR water material for this recipe.</summary>
    public AibouMaterial CreateMaterial(string name) => new()
    {
        Name = name,
        ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
        Vectors =
        {
            [MaterialParameterNames.BaseColor] = new Vector4(Deep, 1f),
            [MaterialParameterNames.Custom0] = new Vector4(Shallow, FoamDepth),
            [MaterialParameterNames.Custom1] = new Vector4(Foam, 1f)
        },
        Scalars =
        {
            ["roughness"] = Roughness,
            ["waterWaveStrength"] = Strength,
            ["waterExtinction"] = Extinction,
            ["waterSpeed"] = Speed
        }
    };

    /// <summary>Creates a translation-only tile at absolute height level. Samples global bed elevations into UVs.</summary>
    public AibouMesh CreateTile(double x, double z, float size, int segments, float level, Func<double, double, float> bed)
    {
        if (!float.IsFinite(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }
        var grid = OutdoorTerrain.CreateTile(x, z, size, segments, bed);
        foreach (ref var vertex in grid.Vertices.AsSpan())
        {
            float depth = level - vertex.Position.Y;
            if (!float.IsFinite(depth))
            {
                throw new ArgumentOutOfRangeException(nameof(level));
            }
            vertex.TexCoord = new Vector2(depth, 0f);
            vertex.TexCoord1 = new Vector2(-vertex.Normal.X, -vertex.Normal.Z) / MathF.Max(vertex.Normal.Y, 0.001f);
            vertex.Position.Y = level;
            vertex.Normal = Vector3.UnitY;
            vertex.Tangent = new Vector4(1f, 0f, 0f, -1f);
        }

        float excursion = 0.9f * Strength;
        return new AibouMesh
        {
            Name = "Water tile",
            Vertices = grid.Vertices,
            Indices = grid.Indices,
            Lods = grid.Lods,
            Bounds = new BoundingBox(new(0f, level - excursion, 0f), new(size, level + excursion, size))
        };
    }

    private static float Range(float value, float min, float max, string name) =>
        value >= min && value <= max ? value : throw new ArgumentOutOfRangeException(name);

    private static Vector3 Color(Vector3 value, string name) => new(
        Range(value.X, 0f, 1f, name), Range(value.Y, 0f, 1f, name), Range(value.Z, 0f, 1f, name));
}
