using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicLightSamplerTests
{
    private static readonly Vector3 ReceiverColor = new(0.72f, 0.46f, 0.28f);
    private const float Roughness = 0.62f;

    [Fact]
    public void Direct_UnequalPointAndSpotLightsMatchesIndependentReference()
    {
        PathScene scene = CreateScene();
        PointLight[] points = new PointLight[32];
        for (int i = 0; i < points.Length; i++)
        {
            float x = (i - 15.5f) * 0.055f;
            float y = ((i % 5) - 2) * 0.08f;
            points[i] = PointLight.Create(
                new Vector3(x, y, 1.25f + (i % 4) * 0.2f),
                range: 30f,
                color: new Vector3(0.3f + i * 0.07f, 0.2f + (i % 3) * 0.2f, 0.8f),
                intensity: (i + 1) * (i + 1) * 0.35f);
        }

        points[7].PhotometryMode = LightPhotometryMode.Physical;
        points[7].CastShadows = true;
        points[7].SourceRadiusMeters = 0.04f;
        points[7].UseRangeAttenuation = true;
        SpotLight[] spots =
        [
            SpotLight.Create(
                new Vector3(0.15f, -0.1f, 1.7f),
                -Vector3.UnitZ,
                range: 20f,
                innerAngleRadians: 0.2f,
                outerAngleRadians: 0.55f,
                color: new Vector3(0.4f, 0.9f, 0.3f),
                intensity: 63f)
        ];
        spots[0].PhotometryMode = LightPhotometryMode.Physical;
        spots[0].SourceRadiusMeters = 0.03f;

        var sampler = new DynamicLightSampler(scene, points, spots);
        Vector3 expected = ReferencePointLights(points, spots);
        using var rays = new TestRayScene();
        Vector3 actual = sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 0x92a47u, samples: 65_536);
        Vector3 repeated = sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 0x92a47u, samples: 65_536);

        Assert.Equal(points.Length + spots.Length, sampler.Count);
        Assert.True(rays.OcclusionQueries > 0);
        Assert.Equal(actual, repeated);
        AssertRelativeClose(expected, actual, 0.015f);
    }

    [Fact]
    public void Direct_EmissiveTrianglesMatchIndependentAreaIntegral()
    {
        PathScene scene = CreateAreaLightScene();
        var sampler = new DynamicLightSampler(scene, ReadOnlySpan<PointLight>.Empty, ReadOnlySpan<SpotLight>.Empty);
        using var rays = new TestRayScene();
        Vector3 expected = IntegrateAreaReference();
        Vector3 actual = sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 0x17a5u, samples: 65_536);

        Assert.Equal(2, sampler.Count);
        AssertRelativeClose(expected, actual, 0.012f);
    }

    [Fact]
    public void Direct_OccludedSamplesContributeNothingAndEmissionIsNotAdded()
    {
        PathScene scene = CreateScene();
        PointLight[] points = [PointLight.Create(new Vector3(0f, 0f, 2f), 10f, Vector3.One, 4f)];
        points[0].CastShadows = true;
        var sampler = new DynamicLightSampler(scene, points, ReadOnlySpan<SpotLight>.Empty);
        using var blockedRays = new TestRayScene(blocked: true);

        Vector3 blocked = sampler.Direct(blockedRays, in ReceiverHit, Vector3.UnitZ, seed: 42u, samples: 128);
        Assert.Equal(Vector3.Zero, blocked);

        PathScene areaScene = CreateAreaLightScene();
        var areaSampler = new DynamicLightSampler(areaScene, points, ReadOnlySpan<SpotLight>.Empty);
        RayHit emissiveHit = new(
            2u,
            0u,
            2u,
            0f,
            Vector2.Zero,
            new Vector3(-0.9f, 0.7f, 2f),
            -Vector3.UnitZ,
            -Vector3.UnitZ,
            new Vector4(1f, 0f, 0f, 1f),
            Vector2.Zero,
            Vector4.One,
            true,
            0f,
            1f);
        using var rays = new TestRayScene();
        Vector3 reflected = areaSampler.Direct(
            rays,
            in emissiveHit,
            -Vector3.UnitZ,
            seed: 42u,
            samples: 128);
        Assert.InRange(reflected.Length(), 0f, 1e-7f);
    }

    [Fact]
    public void Constructor_CopiesLightArraysAndDirectAllocatesNothingAfterWarmup()
    {
        PathScene scene = CreateScene();
        PointLight[] points = [PointLight.Create(new Vector3(0f, 0f, 2f), 10f, Vector3.One, 4f)];
        var sampler = new DynamicLightSampler(scene, points, ReadOnlySpan<SpotLight>.Empty);
        points[0] = PointLight.Create(new Vector3(0f, 0f, -3f), 10f, Vector3.One, 100f);
        using var rays = new TestRayScene();
        _ = sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 11u, samples: 16);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++)
        {
            _ = sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: (uint)i, samples: 16);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.True(sampler.Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 11u, samples: 2_048).X > 0f);
    }

    [Fact]
    public void Direct_LightLinkingFollowsReceiverMask()
    {
        PathScene scene = CreateScene();
        RayTriangle receiver = scene.Triangles[0];
        PathScene linked = new(
            [receiver with { Surface = receiver.Surface with { LightLinkMask = 2 } }],
            [new PathMaterial(1u, ReceiverColor, Roughness: Roughness)],
            Vector3.Zero);
        PointLight light = PointLight.Create(Vector3.UnitZ, 5f, Vector3.One);
        light.LightLinkMask = 1;
        Vector3 Shade(PathScene target)
        {
            using var rays = new CpuRayScene(target.Triangles);
            return new DynamicLightSampler(target, [light], ReadOnlySpan<SpotLight>.Empty)
                .Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 1u, samples: 4);
        }

        Assert.Equal(Vector3.Zero, Shade(linked));
        light.LightLinkMask = 3;
        Assert.True(Shade(linked).X > 0f);
        light.LightLinkMask = 0;
        Assert.True(Shade(linked).X > 0f);
    }

    [Fact]
    public void Direct_LocalLightHonorsProfileTemperatureAndShadowFlag()
    {
        PathScene scene = CreateScene();
        using var rays = new CpuRayScene(scene.Triangles);
        SpotLight light = SpotLight.Create(Vector3.UnitZ, -Vector3.UnitZ, 5f, 0.4f, 0.7f, Vector3.One);
        Vector3 Shade() => new DynamicLightSampler(scene, ReadOnlySpan<PointLight>.Empty, [light])
            .Direct(rays, in ReceiverHit, Vector3.UnitZ, seed: 1u, samples: 4);

        Vector3 plain = Shade();
        light.Cookie = new LightProfile(1, 1, [0f]);
        Assert.Equal(Vector3.Zero, Shade());
        light.Cookie = null;
        light.PhotometryMode = LightPhotometryMode.Physical;
        light.SourceRadiusMeters = 0.03f;
        light.ColorTemperatureKelvin = 2_500f;
        Vector3 warm = Shade();
        Assert.True(plain.X > 0f);
        Assert.True(warm.X > warm.Z * 1.5f, $"Expected a warm light, got {warm}.");
        using var blocked = new TestRayScene(blocked: true);
        Vector3 WithBlocker() => new DynamicLightSampler(scene, ReadOnlySpan<PointLight>.Empty, [light])
            .Direct(blocked, in ReceiverHit, Vector3.UnitZ, seed: 1u, samples: 4);
        Assert.Equal(warm, WithBlocker());
        light.CastShadows = true;
        Assert.Equal(Vector3.Zero, WithBlocker());
    }

    private static PathScene CreateScene()
    {
        RayTriangle receiver = CreateTriangle(
            1u,
            1u,
            new Vector3(-5f, -5f, 0f),
            new Vector3(5f, -5f, 0f),
            new Vector3(0f, 5f, 0f),
            Vector3.UnitZ,
            0u);
        return new PathScene(
            [receiver],
            [
                new PathMaterial(1u, ReceiverColor, Roughness: Roughness),
                new PathMaterial(2u, Vector3.Zero, Emission: new Vector3(3f, 2f, 1f))
            ],
            Vector3.Zero);
    }

    private static PathScene CreateAreaLightScene()
    {
        RayTriangle receiver = CreateTriangle(
            1u,
            1u,
            new Vector3(-5f, -5f, 0f),
            new Vector3(5f, -5f, 0f),
            new Vector3(0f, 5f, 0f),
            Vector3.UnitZ,
            0u);
        RayTriangle emitterA = CreateTriangle(
            2u,
            2u,
            new Vector3(-0.9f, 0.7f, 2f),
            new Vector3(0.9f, 0.7f, 2f),
            new Vector3(0.9f, -0.7f, 2f),
            -Vector3.UnitZ,
            0u);
        RayTriangle emitterB = CreateTriangle(
            2u,
            2u,
            new Vector3(-0.9f, 0.7f, 2f),
            new Vector3(0.9f, -0.7f, 2f),
            new Vector3(-0.9f, -0.7f, 2f),
            -Vector3.UnitZ,
            1u);
        return new PathScene(
            [receiver, emitterA, emitterB],
            [
                new PathMaterial(1u, ReceiverColor, Roughness: Roughness),
                new PathMaterial(2u, Vector3.Zero, Emission: new Vector3(6f, 4f, 2f))
            ],
            Vector3.Zero);
    }

    private static RayTriangle CreateTriangle(
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 normal,
        uint primitiveIndex) =>
        new(
            instanceId,
            primitiveIndex,
            Vertex(a, normal),
            Vertex(b, normal),
            Vertex(c, normal),
            new RaySurface(materialId, TwoSided: true));

    private static RayVertex Vertex(Vector3 position, Vector3 normal) =>
        new(position, normal, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

    private static readonly RayHit ReceiverHit = new(
        1u,
        0u,
        1u,
        1f,
        Vector2.Zero,
        Vector3.Zero,
        Vector3.UnitZ,
        Vector3.UnitZ,
        new Vector4(1f, 0f, 0f, 1f),
        Vector2.Zero,
        Vector4.One,
        true,
        0f,
        1f);

    private static Vector3 ReferencePointLights(PointLight[] points, SpotLight[] spots)
    {
        Vector3 result = Vector3.Zero;
        foreach (PointLight light in points)
        {
            Vector3 delta = light.Position;
            float distance = delta.Length();
            Vector3 direction = delta / distance;
            float attenuation = light.PhotometryMode == LightPhotometryMode.Physical
                ? 1f / MathF.Pow(MathF.Max(distance, light.SourceRadiusMeters), 2f)
                : MathF.Pow(1f - MathF.Pow(distance / light.Range, 2f), 2f) / (distance * distance + 1f);
            if (light.UseRangeAttenuation)
            {
                attenuation *= MathF.Pow(1f - MathF.Pow(distance / light.Range, 2f), 2f);
            }

            Vector3 color = light.PhotometryMode == LightPhotometryMode.Physical
                ? NormalizeColor(light.Color)
                : light.Color;
            result += ReferenceBrdf(direction) * color * (light.Intensity * attenuation * direction.Z);
        }

        foreach (SpotLight light in spots)
        {
            Vector3 delta = light.Position;
            float distance = delta.Length();
            Vector3 direction = delta / distance;
            float coneCosine = Vector3.Dot(-direction, Vector3.Normalize(light.Direction));
            float coneT = Math.Clamp(
                (coneCosine - light.OuterCosAngle) / (light.InnerCosAngle - light.OuterCosAngle),
                0f,
                1f);
            float cone = coneT * coneT * (3f - 2f * coneT);
            float attenuation = light.PhotometryMode == LightPhotometryMode.Physical
                ? 1f / MathF.Pow(MathF.Max(distance, light.SourceRadiusMeters), 2f)
                : MathF.Pow(1f - MathF.Pow(distance / light.Range, 2f), 2f) / (distance * distance + 1f);
            Vector3 color = light.PhotometryMode == LightPhotometryMode.Physical
                ? NormalizeColor(light.Color)
                : light.Color;
            result += ReferenceBrdf(direction) * color *
                (light.Intensity * attenuation * cone * direction.Z);
        }

        return result;
    }

    private static Vector3 IntegrateAreaReference()
    {
        const int subdivisions = 512;
        const float width = 1.8f;
        const float height = 1.4f;
        const float z = 2f;
        Vector3 sum = Vector3.Zero;
        float cellArea = width * height / (subdivisions * subdivisions);
        for (int yIndex = 0; yIndex < subdivisions; yIndex++)
        {
            float y = -height * 0.5f + (yIndex + 0.5f) * height / subdivisions;
            for (int xIndex = 0; xIndex < subdivisions; xIndex++)
            {
                float x = -width * 0.5f + (xIndex + 0.5f) * width / subdivisions;
                Vector3 point = new(x, y, z);
                Vector3 delta = point;
                float distanceSquared = delta.LengthSquared();
                float distance = MathF.Sqrt(distanceSquared);
                Vector3 direction = delta / distance;
                float cosine = direction.Z;
                Vector3 emission = new(6f, 4f, 2f);
                sum += emission * ReferenceBrdf(direction) *
                    (cosine * cosine * cellArea / distanceSquared);
            }
        }

        return sum;
    }

    private static Vector3 ReferenceBrdf(Vector3 direction)
    {
        Vector3 normal = Vector3.UnitZ;
        Vector3 view = Vector3.UnitZ;
        float nDotL = Vector3.Dot(normal, direction);
        Vector3 half = Vector3.Normalize(view + direction);
        float nDotH = Vector3.Dot(normal, half);
        float vDotH = Vector3.Dot(view, half);
        float roughnessSquared = Roughness * Roughness;
        float alphaSquared = roughnessSquared * roughnessSquared;
        float denominator = nDotH * nDotH * (alphaSquared - 1f) + 1f;
        float distribution = alphaSquared / (MathF.PI * denominator * denominator);
        float geometryView = 2f / (1f + MathF.Sqrt(alphaSquared + (1f - alphaSquared)));
        float geometryLight = 2f * nDotL /
            (nDotL + MathF.Sqrt(alphaSquared + (1f - alphaSquared) * nDotL * nDotL));
        float fresnelWeight = MathF.Pow(1f - vDotH, 5f);
        Vector3 f0 = new(0.04f);
        Vector3 fresnel = f0 + (Vector3.One - f0) * fresnelWeight;
        Vector3 diffuse = ReceiverColor * (Vector3.One - fresnel) / MathF.PI;
        Vector3 specular = fresnel *
            (distribution * geometryView * geometryLight / (4f * nDotL));
        return diffuse + specular;
    }

    private static Vector3 NormalizeColor(Vector3 color)
    {
        float luminance = Vector3.Dot(color, new Vector3(0.2126f, 0.7152f, 0.0722f));
        return color / luminance;
    }

    private static void AssertRelativeClose(Vector3 expected, Vector3 actual, float tolerance)
    {
        Vector3 difference = Vector3.Abs(expected - actual);
        float error = MathF.Max(
            difference.X / MathF.Abs(expected.X),
            MathF.Max(difference.Y / MathF.Abs(expected.Y), difference.Z / MathF.Abs(expected.Z)));
        Assert.InRange(error, 0f, tolerance);
    }

    private sealed class TestRayScene(bool blocked = false) : IRayScene
    {
        internal int OcclusionQueries { get; private set; }

        public bool Trace(in RaySegment ray, out RayHit hit)
        {
            hit = default;
            return false;
        }

        public bool Occluded(in RaySegment ray)
        {
            OcclusionQueries++;
            return blocked;
        }

        public void Refit(ReadOnlySpan<RayTriangle> triangles) { }

        public void Dispose() { }
    }
}
