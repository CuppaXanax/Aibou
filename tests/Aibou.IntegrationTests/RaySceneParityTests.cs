using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RaySceneParityTests
{
    private const uint OpaqueInstanceId = 73;
    private const uint OpaquePrimitiveIndex = 11;
    private const uint OpaqueMaterialId = 202;
    private static readonly RayAlphaTexture OpaqueTexture = new(8, 8, Enumerable.Repeat(1f, 64).ToArray());

    [Fact]
    public void D3D12HardwareRayScene_MatchesIndependentReferenceAcrossRepeatedRefits()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Xunit.Sdk.SkipException.ForSkip("D3D12 ray-scene acceptance requires Windows.");
        }

        D3D12RhiDevice device;
        try
        {
            device = new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = 16,
                InitialHeight = 16
            });
        }
        catch (Exception exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"D3D12 device is unavailable: {exception.Message}");
        }

        using (device)
        {
            if (device.Capabilities.IsSoftwareAdapter)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"D3D12 selected software adapter '{device.Capabilities.AdapterName}'; hardware ray tracing is required.");
            }

            if (!device.Capabilities.SupportsRayTracing)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"D3D12 adapter '{device.Capabilities.AdapterName}' reports ray-tracing tier {device.Capabilities.RayTracingTier}.");
            }

            if (device is not IRhiRayTracingRefitCapability)
            {
                throw Xunit.Sdk.SkipException.ForSkip("D3D12 device does not expose bottom-level acceleration-structure refit.");
            }

            IShaderCompiler compiler;
            try
            {
                compiler = new DxcShaderCompiler();
            }
            catch (Exception exception)
            {
                throw Xunit.Sdk.SkipException.ForSkip($"D3D12 DXC compiler is unavailable: {exception.Message}");
            }

            RunAcceptance(device, compiler);
        }
    }

    [Fact]
    public void VulkanHardwareRayScene_MatchesIndependentReferenceAcrossRepeatedRefits()
    {
        VulkanRhiDevice device;
        try
        {
            device = new VulkanRhiDevice(new VulkanRhiOptions
            {
                EnableValidation = true,
                RequireValidation = false,
                InitialWidth = 16,
                InitialHeight = 16
            });
        }
        catch (Exception exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"Vulkan device is unavailable: {exception.Message}");
        }

        using (device)
        {
            if (device.Capabilities.IsSoftwareAdapter)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"Vulkan selected software adapter '{device.Capabilities.AdapterName}'; hardware ray tracing is required.");
            }

            if (!device.Capabilities.SupportsRayTracing)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"Vulkan adapter '{device.Capabilities.AdapterName}' does not support ray tracing.");
            }

            if (device is not IRhiRayTracingRefitCapability)
            {
                throw Xunit.Sdk.SkipException.ForSkip("Vulkan device does not expose bottom-level acceleration-structure refit.");
            }

            IShaderCompiler compiler;
            try
            {
                compiler = new SpirvDxcShaderCompiler();
            }
            catch (Exception exception)
            {
                throw Xunit.Sdk.SkipException.ForSkip($"Vulkan SPIR-V DXC compiler is unavailable: {exception.Message}");
            }

            RunAcceptance(device, compiler);
            Assert.True(device.ValidationErrorCount == 0, string.Join(Environment.NewLine, device.ValidationMessages));
        }
    }

    private static void RunAcceptance(IRhiDevice device, IShaderCompiler compiler)
    {
        RayTriangle[] initialTriangles = CreateMovingMesh(1f, 2f);
        using var cpu = new CpuRayScene(initialTriangles);
        using var hardware = new HardwareRayScene(device, compiler, initialTriangles);
        RaySegment hitRay = new(
            new Vector3(0f, 0f, 3f),
            -Vector3.UnitZ,
            0.001f,
            5f,
            ConeWidth: 1.5f);
        RaySegment missRay = new(
            new Vector3(5f, 0f, 3f),
            -Vector3.UnitZ,
            0.001f,
            5f,
            ConeWidth: 1.5f);

        AssertSceneParity(cpu, hardware, hitRay, missRay, rearDistance: 2f);

        // Each independently generated pose deforms the rear triangle while retaining its stable identity.
        (float depth, float size)[] poses =
        [
            (0.8f, 1.7f),
            (0.6f, 2.2f),
            (1.2f, 1.9f),
            (0.9f, 2.1f)
        ];
        foreach ((float depth, float size) in poses)
        {
            RayTriangle[] movingMeshReference = CreateMovingMesh(depth, size);
            cpu.Refit(movingMeshReference);
            hardware.Refit(movingMeshReference);
            AssertSceneParity(cpu, hardware, hitRay, missRay, rearDistance: 3f - depth);
        }
    }

    private static void AssertSceneParity(
        IRayScene cpu,
        IRayScene hardware,
        in RaySegment hitRay,
        in RaySegment missRay,
        float rearDistance)
    {
        bool cpuHit = cpu.Trace(in hitRay, out RayHit cpuResult);
        bool hardwareHit = hardware.Trace(in hitRay, out RayHit hardwareResult);
        Assert.True(cpuHit, "The independent reference ray should hit the opaque rear triangle.");
        Assert.True(hardwareHit, "The native acceleration structure should hit the opaque rear triangle.");

        AssertReferenceHit(cpuResult, rearDistance);
        AssertReferenceHit(hardwareResult, rearDistance);
        Assert.Equal(cpuResult.InstanceId, hardwareResult.InstanceId);
        Assert.Equal(cpuResult.PrimitiveIndex, hardwareResult.PrimitiveIndex);
        Assert.Equal(cpuResult.MaterialId, hardwareResult.MaterialId);
        Assert.InRange(MathF.Abs(cpuResult.Distance - hardwareResult.Distance), 0f, 1e-3f);
        Assert.InRange(Vector2.Distance(cpuResult.Barycentrics, hardwareResult.Barycentrics), 0f, 1e-3f);
        Assert.InRange(Vector2.Distance(cpuResult.TexCoord, hardwareResult.TexCoord), 0f, 1e-3f);
        Assert.InRange(Vector3.Distance(cpuResult.GeometricNormal, hardwareResult.GeometricNormal), 0f, 1e-3f);
        Assert.InRange(Vector3.Distance(cpuResult.Normal, hardwareResult.Normal), 0f, 1e-3f);
        Assert.InRange(MathF.Abs(cpuResult.TextureLod - hardwareResult.TextureLod), 0f, 0.05f);

        Assert.True(cpu.Occluded(in hitRay), "The accepted rear triangle should occlude the ray after the alpha reject.");
        Assert.True(hardware.Occluded(in hitRay), "Native occlusion should continue past the alpha-rejected front triangle.");
        Assert.False(cpu.Trace(in missRay, out _));
        Assert.False(hardware.Trace(in missRay, out _));
        Assert.False(cpu.Occluded(in missRay));
        Assert.False(hardware.Occluded(in missRay));
    }

    private static void AssertReferenceHit(in RayHit hit, float expectedDistance)
    {
        Assert.Equal(OpaqueInstanceId, hit.InstanceId);
        Assert.Equal(OpaquePrimitiveIndex, hit.PrimitiveIndex);
        Assert.Equal(OpaqueMaterialId, hit.MaterialId);
        Assert.InRange(MathF.Abs(hit.Distance - expectedDistance), 0f, 1e-3f);
        Assert.InRange(Vector2.Distance(hit.Barycentrics, new Vector2(0.25f, 0.5f)), 0f, 1e-3f);
        Assert.InRange(Vector3.Distance(hit.Position, new Vector3(0f, 0f, 3f - expectedDistance)), 0f, 1e-3f);
        Assert.True(hit.FrontFace);
        Assert.InRange(Vector3.Distance(hit.GeometricNormal, Vector3.UnitZ), 0f, 1e-3f);
        Vector3 expectedNormal = Vector3.Normalize(new Vector3(0f, 0.3f, 0.9f));
        Assert.InRange(Vector3.Distance(hit.Normal, expectedNormal), 0f, 1e-3f);
        Assert.InRange(Vector2.Distance(hit.TexCoord, new Vector2(0.5f, 0.5f)), 0f, 1e-3f);
        Assert.InRange(hit.TextureLod, 1.3f, 2f);
        Assert.Equal(1f, hit.Alpha);
    }

    private static RayTriangle[] CreateMovingMesh(float rearDepth, float size)
    {
        RayVertex Vertex(float x, float y, float z, Vector2 uv, Vector3 normal) =>
            new(
                new Vector3(x, y, z),
                normal,
                new Vector4(1f, 0f, 0f, 1f),
                uv,
                Vector4.One);

        RayVertex a = Vertex(-size, -size, rearDepth, Vector2.Zero, Vector3.UnitZ);
        RayVertex b = Vertex(size, -size, rearDepth, Vector2.UnitX, Vector3.UnitZ);
        RayVertex c = Vertex(0f, size, rearDepth, new Vector2(0.5f, 1f), Vector3.Normalize(new Vector3(0f, 0.6f, 0.8f)));

        RayTriangle alphaRejected = new(
            19,
            3,
            Vertex(-1f, -1f, 2f, Vector2.Zero, Vector3.UnitZ),
            Vertex(1f, -1f, 2f, Vector2.UnitX, Vector3.UnitZ),
            Vertex(0f, 1f, 2f, new Vector2(0.5f, 1f), Vector3.UnitZ),
            new RaySurface(101, Alpha: 0f, AlphaCutoff: 0.5f));
        RayTriangle opaqueRear = new(
            OpaqueInstanceId,
            OpaquePrimitiveIndex,
            a,
            b,
            c,
            new RaySurface(OpaqueMaterialId, Texture: OpaqueTexture));
        return [alphaRejected, opaqueRear];
    }
}
