using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathTransportTests
{
    private const float SoftboxWidth = 2f;
    private const float SoftboxHeight = 1.4f;
    private const float SoftboxZ = 2f;

    [Fact]
    public void LayeredSheet_TransportsBacklitEmitterAndInvalidatesFilmAfterAbsorptionEdit()
    {
        RayTriangle[] triangles =
        [
            CreateTriangle(1, 1, new(-2, -2, 0), new(2, -2, 0), new(0, 2, 0), Vector3.UnitZ),
            CreateTriangle(2, 2, new(-1, -1, -1), new(1, -1, -1), new(0, 1, -1), Vector3.UnitZ)
        ];
        PathScene Scene(float absorption)
        {
            var asset = new AibouMaterial { Name = "Sheet" };
            var layers = PhysicalMaterialProfile.Default with
            {
                Transmission = 1f, Absorption = new Vector3(0f, absorption, 0f)
            };
            layers.ApplyTo(asset);
            PathMaterial receiver = new(1, Vector3.One) { CharacterSurface = CharacterSurfaceTransportDescriptor.FromMaterial(asset) };
            return new PathScene(triangles, [receiver, new PathMaterial(2, Vector3.Zero, Emission: Vector3.One)], Vector3.Zero);
        }

        PathScene clear = Scene(0f);
        PathScene dyed = Scene(2f);
        Assert.NotEqual(clear.Fingerprint, dyed.Fingerprint);
        using var integrator = new CpuPathIntegrator(dyed);
        Vector3 radiance = integrator.Trace(CreatePrimaryRay(), 42u, 1);
        Assert.True(radiance.X > 0f);
        Assert.InRange(radiance.Y / radiance.X, 0.13f, 0.14f);
    }

    [Fact]
    public void ReceiverMaskAndSampledSoftboxAreIndependent()
    {
        using var integrator = new CpuPathIntegrator(CreateSoftboxScene());
        RaySegment ray = CreatePrimaryRay();
        var radiance = integrator.Trace(ray, 42, 1, 2, 1, 1, out var layers);
        Assert.True(radiance.X > 0);
        Assert.Equal(radiance, layers.LightGroup);
        Assert.Equal(1f, layers.Mask);
        Assert.Equal(new Vector3(.72f, .46f, .28f), layers.Albedo);
        Assert.Equal(radiance, integrator.Trace(ray, 42, 1, 1, 2, 2, out var excluded));
        Assert.Equal(Vector3.Zero, excluded.LightGroup);
        Assert.Equal(0f, excluded.Mask);
    }

    [Fact]
    public void Trace_OneBounceMatchesIndependentSoftboxIrradianceReference()
    {
        PathScene scene = CreateSoftboxScene();
        using var integrator = new CpuPathIntegrator(scene);
        RaySegment primary = CreatePrimaryRay();
        Vector3 expected = IntegrateSoftboxReference(
            SoftboxWidth,
            SoftboxHeight,
            SoftboxZ,
            new Vector3(0.72f, 0.46f, 0.28f),
            new Vector3(8f, 6f, 4f),
            roughness: 0.82f,
            metallic: 0f);
        Vector3 actual = Average(integrator, in primary, sampleCount: 16_384, maxBounces: 1);

        AssertRelativeClose(expected, actual, 0.025f);
    }

    [Fact]
    public void Trace_FixedSeedEstimateConvergesAsSampleCountIncreases()
    {
        PathScene scene = CreateSoftboxScene();
        using var integrator = new CpuPathIntegrator(scene);
        RaySegment primary = CreatePrimaryRay();
        Vector3 expected = IntegrateSoftboxReference(
            SoftboxWidth,
            SoftboxHeight,
            SoftboxZ,
            new Vector3(0.72f, 0.46f, 0.28f),
            new Vector3(8f, 6f, 4f),
            roughness: 0.82f,
            metallic: 0f);
        Vector3 lowSpp = Average(integrator, in primary, sampleCount: 32, maxBounces: 1);
        Vector3 highSpp = Average(integrator, in primary, sampleCount: 4_096, maxBounces: 1);

        float lowError = RelativeError(expected, lowSpp);
        float highError = RelativeError(expected, highSpp);
        Assert.True(highError < lowError, $"Higher SPP error ({highError:P2}) did not improve on low SPP ({lowError:P2}).");
        Assert.True(highError < 0.025f, $"High SPP estimate differs from the reference by {highError:P2}.");
    }

    [Fact]
    public void Trace_MultipleBounceMisAgreesWithDirectOnlyEnergy()
    {
        PathScene scene = CreateSoftboxScene();
        using var integrator = new CpuPathIntegrator(scene);
        RaySegment primary = CreatePrimaryRay();
        Vector3 directOnly = Average(integrator, in primary, sampleCount: 12_288, maxBounces: 1);
        Vector3 withAdditionalBounces = Average(integrator, in primary, sampleCount: 12_288, maxBounces: 4);

        AssertRelativeClose(directOnly, withAdditionalBounces, 0.04f);
    }

    [Fact]
    public void Trace_OccluderReducesDirectSoftboxContributionWithoutBlockingPrimaryRay()
    {
        PathScene clearScene = CreateSoftboxScene();
        PathScene blockedScene = CreateSoftboxScene(includeOccluder: true);
        using var clearIntegrator = new CpuPathIntegrator(clearScene);
        using var blockedIntegrator = new CpuPathIntegrator(blockedScene);
        RaySegment primary = CreatePrimaryRay();
        Vector3 clear = Average(clearIntegrator, in primary, sampleCount: 4_096, maxBounces: 1);
        Vector3 blocked = Average(blockedIntegrator, in primary, sampleCount: 4_096, maxBounces: 1);

        Assert.True(clear.X > 0f && clear.Y > 0f && clear.Z > 0f);
        Assert.True(blocked.X > 0f && blocked.X < clear.X * 0.75f);
        Assert.InRange(blocked.Y / clear.Y, 0.25f, 0.75f);
        Assert.InRange(blocked.Z / clear.Z, 0.25f, 0.75f);
    }

    [Fact]
    public void Trace_PrimaryEmissiveHitReturnsMaterialEmission()
    {
        Vector3 emission = new(3f, 2f, 0.5f);
        RayTriangle[] triangles =
        [
            CreateTriangle(
                instanceId: 1u,
                materialId: 7u,
                new Vector3(-2f, -2f, 0f),
                new Vector3(2f, -2f, 0f),
                new Vector3(2f, 2f, 0f),
                Vector3.UnitZ,
                primitiveIndex: 0u),
            CreateTriangle(
                instanceId: 1u,
                materialId: 7u,
                new Vector3(-2f, -2f, 0f),
                new Vector3(2f, 2f, 0f),
                new Vector3(-2f, 2f, 0f),
                Vector3.UnitZ,
                primitiveIndex: 1u)
        ];
        PathMaterial[] materials = [new PathMaterial(7u, Vector3.Zero, Emission: emission)];
        var scene = new PathScene(triangles, materials, new Vector3(20f));
        using var integrator = new CpuPathIntegrator(scene);
        RaySegment primary = new(new Vector3(0f, 0f, 1f), -Vector3.UnitZ, 0f, 10f);

        Assert.Equal(emission, integrator.Trace(in primary, seed: 1234u, maxBounces: 1));
    }

    private static PathScene CreateSoftboxScene(bool includeOccluder = false)
    {
        const uint diffuseId = 1u;
        const uint emitterId = 2u;
        const uint occluderId = 3u;
        List<RayTriangle> triangles =
        [
            CreateTriangle(
                1u,
                diffuseId,
                new Vector3(-20f, -20f, 0f),
                new Vector3(20f, -20f, 0f),
                new Vector3(20f, 20f, 0f),
                Vector3.UnitZ,
                primitiveIndex: 0u),
            CreateTriangle(
                1u,
                diffuseId,
                new Vector3(-20f, -20f, 0f),
                new Vector3(20f, 20f, 0f),
                new Vector3(-20f, 20f, 0f),
                Vector3.UnitZ,
                primitiveIndex: 1u)
        ];

        AddQuad(
            triangles,
            instanceId: 2u,
            materialId: emitterId,
            new Vector3(-SoftboxWidth * 0.5f, SoftboxHeight * 0.5f, SoftboxZ),
            new Vector3(SoftboxWidth * 0.5f, SoftboxHeight * 0.5f, SoftboxZ),
            new Vector3(SoftboxWidth * 0.5f, -SoftboxHeight * 0.5f, SoftboxZ),
            new Vector3(-SoftboxWidth * 0.5f, -SoftboxHeight * 0.5f, SoftboxZ),
            -Vector3.UnitZ);

        if (includeOccluder)
        {
            const float x = 0.1f;
            AddQuad(
                triangles,
                instanceId: 3u,
                materialId: occluderId,
                new Vector3(x, -2f, 0f),
                new Vector3(x, 2f, 0f),
                new Vector3(x, 2f, 2.2f),
                new Vector3(x, -2f, 2.2f),
                Vector3.UnitX);
        }

        PathMaterial[] materials = includeOccluder
            ?
            [
                new PathMaterial(diffuseId, new Vector3(0.72f, 0.46f, 0.28f), Metallic: 0f, Roughness: 0.82f),
                new PathMaterial(emitterId, Vector3.Zero, Emission: new Vector3(8f, 6f, 4f)),
                new PathMaterial(occluderId, Vector3.Zero)
            ]
            :
            [
                new PathMaterial(diffuseId, new Vector3(0.72f, 0.46f, 0.28f), Metallic: 0f, Roughness: 0.82f),
                new PathMaterial(emitterId, Vector3.Zero, Emission: new Vector3(8f, 6f, 4f))
            ];

        return new PathScene(triangles.ToArray(), materials, Vector3.Zero);
    }

    private static void AddQuad(
        List<RayTriangle> triangles,
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal)
    {
        triangles.Add(CreateTriangle(instanceId, materialId, a, b, c, normal, primitiveIndex: 0u));
        triangles.Add(CreateTriangle(instanceId, materialId, a, c, d, normal, primitiveIndex: 1u));
    }

    private static RayTriangle CreateTriangle(
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 normal,
        uint primitiveIndex = 0u)
    {
        RayVertex Vertex(Vector3 position) =>
            new(position, normal, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

        return new RayTriangle(
            instanceId,
            primitiveIndex,
            Vertex(a),
            Vertex(b),
            Vertex(c),
            new RaySurface(materialId, TwoSided: true));
    }

    private static RaySegment CreatePrimaryRay() =>
        new(new Vector3(0f, 0f, 1f), -Vector3.UnitZ, 0f, 10f);

    private static Vector3 Average(
        CpuPathIntegrator integrator,
        in RaySegment primary,
        int sampleCount,
        int maxBounces)
    {
        Vector3 sum = Vector3.Zero;
        for (int i = 0; i < sampleCount; i++)
        {
            sum += integrator.Trace(in primary, (uint)(0x41C64E6Du + i), maxBounces);
        }

        return sum / sampleCount;
    }

    private static Vector3 IntegrateSoftboxReference(
        float width,
        float height,
        float distance,
        Vector3 albedo,
        Vector3 emittedRadiance,
        float roughness,
        float metallic)
    {
        const int subdivisionsPerAxis = 512;
        Vector3 accumulatedRadiance = Vector3.Zero;
        float alpha = roughness * roughness;
        float alphaSquared = alpha * alpha;
        Vector3 fresnelAtNormal = Vector3.Lerp(new Vector3(0.04f), albedo, metallic);
        double cellArea = (double)width * height / (subdivisionsPerAxis * subdivisionsPerAxis);
        for (int yIndex = 0; yIndex < subdivisionsPerAxis; yIndex++)
        {
            double y = -height * 0.5d + (yIndex + 0.5d) * height / subdivisionsPerAxis;
            for (int xIndex = 0; xIndex < subdivisionsPerAxis; xIndex++)
            {
                double x = -width * 0.5d + (xIndex + 0.5d) * width / subdivisionsPerAxis;
                double distanceSquared = x * x + y * y + distance * distance;
                double cosineAtReceiver = distance / Math.Sqrt(distanceSquared);
                double cosineAtEmitter = cosineAtReceiver;
                double halfVectorCosine = Math.Sqrt((1d + cosineAtReceiver) * 0.5d);
                double halfVectorCosineSquared = halfVectorCosine * halfVectorCosine;
                double distributionDenominator = halfVectorCosineSquared * (alphaSquared - 1d) + 1d;
                double distribution = alphaSquared / (Math.PI * distributionDenominator * distributionDenominator);
                double smithRoot = Math.Sqrt(alphaSquared
                    + (1d - alphaSquared) * cosineAtReceiver * cosineAtReceiver);
                double geometryLight = 2d * cosineAtReceiver / (cosineAtReceiver + smithRoot);
                double fresnelWeight = Math.Pow(1d - halfVectorCosine, 5d);
                Vector3 fresnel = fresnelAtNormal
                    + (Vector3.One - fresnelAtNormal) * (float)fresnelWeight;
                Vector3 diffuse = albedo * ((1f - metallic) / MathF.PI) * (Vector3.One - fresnel);
                Vector3 specular = fresnel * (float)(distribution * geometryLight / (4d * cosineAtReceiver));
                float geometry = (float)(cosineAtReceiver * cosineAtEmitter / distanceSquared * cellArea);
                accumulatedRadiance += (diffuse + specular) * emittedRadiance * geometry;
            }
        }

        return accumulatedRadiance;
    }

    private static void AssertRelativeClose(Vector3 expected, Vector3 actual, float tolerance)
    {
        Assert.InRange(RelativeError(expected, actual), 0f, tolerance);
    }

    private static float RelativeError(Vector3 expected, Vector3 actual)
    {
        Vector3 difference = Vector3.Abs(expected - actual);
        return MathF.Max(
            difference.X / MathF.Abs(expected.X),
            MathF.Max(difference.Y / MathF.Abs(expected.Y), difference.Z / MathF.Abs(expected.Z)));
    }
}
