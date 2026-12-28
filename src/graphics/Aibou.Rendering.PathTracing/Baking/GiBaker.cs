using System.Numerics;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Baking;

/// <summary>
/// Deterministic offline GI baker producing multi-bounce SH-L1 irradiance probe volumes
/// and dilated 2D UV2 lightmaps for low-cost targets.
/// </summary>
public static class GiBaker
{
    private const float SurfaceBias = 1e-3f;
    private const float MaxRayDistance = 1e6f;
    private const float Y00 = 0.28209479f;
    private const float Y1 = 0.48860251f;

    /// <summary>Bakes a multi-bounce SH-L1 irradiance probe volume in <see cref="IrradianceVolumeLayout"/> format.</summary>
    public static BakedProbeVolume BakeProbeVolume(
        PathScene scene,
        IrradianceVolumeDesc volume,
        GiBakeOptions options = default,
        ReadOnlySpan<PointLight> pointLights = default,
        ReadOnlySpan<SpotLight> spotLights = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (options.SamplesPerProbe == 0)
        {
            options = new GiBakeOptions();
        }
        options.Validate();

        (int dimX, int dimY, int dimZ) = IrradianceVolumeLayout.ComputeDimensions(volume);
        (uint atlasW, uint atlasH) = IrradianceVolumeLayout.AtlasSize(dimX, dimY, dimZ);
        Vector4[] atlas = new Vector4[checked((int)(atlasW * atlasH))];
        float spacing = MathF.Max(0.1f, volume.Spacing);

        using var world = new DynamicWorld(scene, pointLights.ToArray(), spotLights.ToArray(), [], options.SunLight);
        float weight = 4f * MathF.PI / options.SamplesPerProbe;

        for (int k = 0; k < dimZ; k++)
        {
            for (int j = 0; j < dimY; j++)
            {
                for (int i = 0; i < dimX; i++)
                {
                    Vector3 origin = volume.Min + new Vector3(i * spacing, j * spacing, k * spacing);
                    Vector4 shR = Vector4.Zero;
                    Vector4 shG = Vector4.Zero;
                    Vector4 shB = Vector4.Zero;

                    for (int s = 0; s < options.SamplesPerProbe; s++)
                    {
                        uint seed = PathRandom.Mix(
                            options.Seed ^
                            unchecked((uint)(i * 73856093 ^ j * 19349663 ^ k * 83492791)) ^
                            unchecked((uint)s * 0x9e3779b9u));
                        Vector3 dir = FibonacciSphereDirection(s, options.SamplesPerProbe);
                        Vector3 radiance = TraceRadiance(world, origin, dir, options.MaxBounces, seed);
                        Vector4 basis = new(Y00, Y1 * dir.Y, Y1 * dir.Z, Y1 * dir.X);
                        shR += basis * (radiance.X * weight);
                        shG += basis * (radiance.Y * weight);
                        shB += basis * (radiance.Z * weight);
                    }

                    WriteProbeChannel(atlas, (int)atlasW, dimY, i, j, k, 0, shR);
                    WriteProbeChannel(atlas, (int)atlasW, dimY, i, j, k, 1, shG);
                    WriteProbeChannel(atlas, (int)atlasW, dimY, i, j, k, 2, shB);
                }
            }
        }

        return new BakedProbeVolume(volume, dimX, dimY, dimZ, atlas);
    }

    /// <summary>Bakes a multi-bounce 2D UV2 irradiance lightmap with seam dilation.</summary>
    public static BakedLightmap BakeLightmap(
        PathScene scene,
        LightmapChartDesc chart,
        GiBakeOptions options = default,
        ReadOnlySpan<PointLight> pointLights = default,
        ReadOnlySpan<SpotLight> spotLights = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (options.SamplesPerTexel == 0)
        {
            options = new GiBakeOptions();
        }
        options.Validate();
        chart.Validate(scene.Triangles.Length);

        int width = chart.Width;
        int height = chart.Height;
        int count = checked(width * height);
        Vector3[] irradiance = new Vector3[count];
        byte[] valid = new byte[count];

        using var world = new DynamicWorld(scene, pointLights.ToArray(), spotLights.ToArray(), [], options.SunLight);
        ReadOnlySpan<RayTriangle> triangles = scene.Triangles;

        for (int t = 0; t < triangles.Length; t++)
        {
            Vector2 uvA = chart.TriangleUvs[t * 3];
            Vector2 uvB = chart.TriangleUvs[t * 3 + 1];
            Vector2 uvC = chart.TriangleUvs[t * 3 + 2];

            Vector2 pA = new(uvA.X * width, uvA.Y * height);
            Vector2 pB = new(uvB.X * width, uvB.Y * height);
            Vector2 pC = new(uvC.X * width, uvC.Y * height);

            int minX = Math.Clamp((int)MathF.Floor(MathF.Min(pA.X, MathF.Min(pB.X, pC.X))), 0, width - 1);
            int maxX = Math.Clamp((int)MathF.Ceiling(MathF.Max(pA.X, MathF.Max(pB.X, pC.X))), 0, width - 1);
            int minY = Math.Clamp((int)MathF.Floor(MathF.Min(pA.Y, MathF.Min(pB.Y, pC.Y))), 0, height - 1);
            int maxY = Math.Clamp((int)MathF.Ceiling(MathF.Max(pA.Y, MathF.Max(pB.Y, pC.Y))), 0, height - 1);

            float area = EdgeFunction(pA, pB, pC);
            if (MathF.Abs(area) <= 1e-8f)
            {
                continue;
            }

            RayTriangle tri = triangles[t];
            Vector3 geoNormal = Vector3.Cross(tri.B.Position - tri.A.Position, tri.C.Position - tri.A.Position);
            if (geoNormal.LengthSquared() <= 1e-12f)
            {
                continue;
            }
            geoNormal = Vector3.Normalize(geoNormal);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    Vector2 p = new(x + 0.5f, y + 0.5f);
                    float w0 = EdgeFunction(pB, pC, p) / area;
                    float w1 = EdgeFunction(pC, pA, p) / area;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f)
                    {
                        continue;
                    }

                    Vector3 worldPos = tri.A.Position * w0 + tri.B.Position * w1 + tri.C.Position * w2;
                    Vector3 interpNormal = tri.A.Normal * w0 + tri.B.Normal * w1 + tri.C.Normal * w2;
                    Vector3 normal = interpNormal.LengthSquared() > 1e-8f
                        ? Vector3.Normalize(interpNormal)
                        : geoNormal;

                    uint baseSeed = PathRandom.Mix(
                        options.Seed ^ unchecked((uint)(t * 16777619 ^ y * width + x)));
                    Vector3 sum = Vector3.Zero;
                    for (int s = 0; s < options.SamplesPerTexel; s++)
                    {
                        uint sampleSeed = PathRandom.Mix(baseSeed ^ unchecked((uint)s * 0x9e3779b9u));
                        float u1 = PathRandom.Value(sampleSeed, 0u);
                        float u2 = PathRandom.Value(sampleSeed, 1u);
                        Vector3 dir = SampleCosineHemisphere(normal, u1, u2);
                        sum += TraceRadiance(world, worldPos + normal * SurfaceBias, dir, options.MaxBounces, sampleSeed);
                    }

                    // Cosine-weighted hemisphere average equals E / PI; multiply by PI for irradiance E.
                    int texel = y * width + x;
                    irradiance[texel] = sum * (MathF.PI / options.SamplesPerTexel);
                    valid[texel] = 1;
                }
            }
        }

        if (options.DilationPasses > 0)
        {
            Dilate(width, height, irradiance, valid, options.DilationPasses);
        }

        return new BakedLightmap(width, height, irradiance, valid);
    }

    private static Vector3 TraceRadiance(
        DynamicWorld world,
        Vector3 origin,
        Vector3 direction,
        int maxBounces,
        uint seed)
    {
        Vector3 throughput = Vector3.One;
        Vector3 radiance = Vector3.Zero;
        Vector3 rayOrigin = origin;
        Vector3 rayDir = direction;

        for (int bounce = 0; bounce < maxBounces; bounce++)
        {
            var ray = new RaySegment(rayOrigin, rayDir, SurfaceBias, MaxRayDistance);
            if (!world.Rays.Trace(in ray, out RayHit hit))
            {
                radiance += throughput * world.Scene.Environment;
                break;
            }

            PathMaterial mat = world.Material(hit);
            Vector3 normal = hit.Normal.LengthSquared() > 1e-8f ? Vector3.Normalize(hit.Normal) : -rayDir;
            if (Vector3.Dot(normal, -rayDir) < 0f)
            {
                normal = -normal;
            }

            radiance += throughput * mat.Emission;
            uint bounceSeed = PathRandom.Mix(seed ^ unchecked((uint)bounce * 0x85ebca6bu));
            Vector3 direct = world.Lights.Direct(world.Rays, hit, -rayDir, bounceSeed, 2);
            radiance += throughput * direct;

            if (bounce + 1 >= maxBounces)
            {
                break;
            }

            Vector3 albedo = Vector3.Clamp(
                mat.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z) * (1f - mat.Metallic),
                Vector3.Zero,
                new Vector3(0.95f));
            if (albedo.LengthSquared() <= 1e-6f)
            {
                break;
            }

            float u1 = PathRandom.Value(bounceSeed, 4u);
            float u2 = PathRandom.Value(bounceSeed, 5u);
            rayOrigin = hit.Position + normal * SurfaceBias;
            rayDir = SampleCosineHemisphere(normal, u1, u2);
            throughput *= albedo;
        }

        return Vector3.Max(radiance, Vector3.Zero);
    }

    private static void Dilate(int width, int height, Vector3[] irradiance, byte[] valid, int passes)
    {
        Vector3[] nextIrradiance = new Vector3[irradiance.Length];
        byte[] nextValid = new byte[valid.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            irradiance.CopyTo(nextIrradiance, 0);
            valid.CopyTo(nextValid, 0);
            bool changed = false;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = y * width + x;
                    if (valid[idx] != 0)
                    {
                        continue;
                    }

                    Vector3 sum = Vector3.Zero;
                    int count = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if ((uint)ny >= (uint)height)
                        {
                            continue;
                        }

                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if ((uint)nx >= (uint)width || (dx == 0 && dy == 0))
                            {
                                continue;
                            }

                            int nIdx = ny * width + nx;
                            if (valid[nIdx] != 0)
                            {
                                sum += irradiance[nIdx];
                                count++;
                            }
                        }
                    }

                    if (count > 0)
                    {
                        nextIrradiance[idx] = sum / count;
                        nextValid[idx] = 1;
                        changed = true;
                    }
                }
            }

            nextIrradiance.CopyTo(irradiance, 0);
            nextValid.CopyTo(valid, 0);
            if (!changed)
            {
                break;
            }
        }
    }

    private static void WriteProbeChannel(
        Vector4[] atlas, int atlasWidth, int dimY, int i, int j, int k, int ch, Vector4 value)
    {
        (int tx, int ty) = IrradianceVolumeLayout.ProbeTexel(i, j, k, ch, dimY);
        atlas[ty * atlasWidth + tx] = value;
    }

    private static float EdgeFunction(Vector2 a, Vector2 b, Vector2 c) =>
        (c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X);

    private static Vector3 FibonacciSphereDirection(int index, int count)
    {
        const float goldenRatio = 1.61803398875f;
        float y = 1f - 2f * (index + 0.5f) / count;
        float radius = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
        float theta = 2f * MathF.PI * index / goldenRatio;
        return new Vector3(MathF.Cos(theta) * radius, y, MathF.Sin(theta) * radius);
    }

    private static Vector3 SampleCosineHemisphere(Vector3 normal, float u1, float u2)
    {
        float r = MathF.Sqrt(Math.Clamp(u1, 0f, 1f));
        float phi = 2f * MathF.PI * u2;
        float x = r * MathF.Cos(phi);
        float y = r * MathF.Sin(phi);
        float z = MathF.Sqrt(MathF.Max(0f, 1f - r * r));

        Vector3 up = MathF.Abs(normal.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
        Vector3 tangent = Vector3.Normalize(Vector3.Cross(up, normal));
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        return Vector3.Normalize(tangent * x + bitangent * y + normal * z);
    }
}
