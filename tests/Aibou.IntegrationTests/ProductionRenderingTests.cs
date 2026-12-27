using System.Numerics;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class ProductionRenderingTests(ITestOutputHelper output)
{
    private const int Width = 1920;
    private const int Height = 1080;

    [Theory]
    [InlineData("d3d12", false, false)]
    [InlineData("vulkan", false, false)]
    [InlineData("d3d12", true, false)]
    [InlineData("vulkan", true, false)]
    [InlineData("d3d12", true, true)]
    [InlineData("vulkan", true, true)]
    public void MovingCameraRevealsLitInstancesBehindOccluder(string backend, bool depthPrePass, bool hiZ)
        => RunScene(backend, depthPrePass, hiZ, readback: false);

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ShutterChangesGpuVisibilitySurvivorCount(string backend)
        => RunScene(backend, depthPrePass: true, hiZ: true, readback: true);

    private void RunScene(string backend, bool depthPrePass, bool hiZ, bool readback)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }
        using var host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableDepthPrePass = depthPrePass;
            options.ForceDepthOnlyBaselineForTests = depthPrePass && !hiZ;
            options.EnableGpuSceneVisibilityReadback = readback;
            options.MaxShadowedPointLights = 1;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        if (device.Capabilities.IsSoftwareAdapter)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Requires a native GPU.");
        }
        var content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, distance: 12);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        var scene = renderer.Scene;
        scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitZ, Intensity = 0, CastsShadows = false };
        var material = PrismGpuFixture.CreateGrayCardMaterial(content);
        var mesh = content.RegisterMesh(LightingTestMeshes.CreateBox(.23f, .23f, .23f));
        for (int y = -16; y <= 16; y++)
        {
            for (int x = -32; x <= 32; x++)
            {
                scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(.26f * x, .26f * y, 0));
            }
        }
        var shutter = content.RegisterMesh(LightingTestMeshes.CreateBox(3, 4, .2f));
        uint door = scene.AddInstance(shutter, material, Matrix4x4.CreateTranslation(0, 0, 2));

        // Only a subset overlaps the receiver; the strongest contributor is beyond the inline list.
        for (int i = 0; i < 900; i++)
        {
            scene.PointLights[i] = new PointLight
            {
                Position = i < 144 ? new Vector3((i % 12 - 6) * .12f, (i / 12 - 6) * .12f, .8f)
                    : new Vector3(100 + i, 0, 0),
                Color = Vector3.UnitX,
                Intensity = .01f,
                Range = 1.6f
            };
        }
        scene.PointLights[900] = new PointLight
        {
            Position = Vector3.UnitZ, Color = Vector3.UnitY, Intensity = 30, Range = 2,
            CastShadows = true, ShadowBias = .002f
        };
        scene.PointLightCount = 901;
        scene.AreaLights[0] = AreaLight.CreateRectangle(new(2, 2, 4),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI), 2, 1, 10, 12, Vector3.UnitZ, 4);
        scene.AreaLightCount = 1;
        host.RunFrames(8);
        double closed = CenterGreen(Capture());
        int closedCount = renderer.GpuSceneVisibleObjectsLastFrame;
        Assert.True(scene.TeleportInstance(door, Matrix4x4.CreateTranslation(7, 0, 2)));
        double green = CenterGreen(Capture());
        Assert.True(green > closed + .01, $"Opening did not reveal the green key: {green}.");
        if (readback)
        {
            host.RunFrames(device.FrameLatency + 1);
            int openCount = renderer.GpuSceneVisibleObjectsLastFrame;
            int candidates = renderer.GpuSceneVisibilityCandidatesLastFrame;
            output.WriteLine($"{backend}: {closedCount} closed, {openCount} open, {candidates} candidates; " +
                $"{renderer.GpuSceneHiZDispatchesLastFrame} Hi-Z dispatches, {renderer.GpuSceneIndirectDrawsLastFrame} batches, " +
                $"{renderer.ParallelPassesLastFrame} parallel passes.");
            Assert.InRange(renderer.GpuSceneHiZDispatchesLastFrame, 1, 6);
            Assert.Equal(33 * 65 + 1, candidates);
            Assert.InRange(renderer.GpuSceneIndirectDrawsLastFrame, 1, 2);
            Assert.InRange(closedCount, 1, openCount - 1);
            Assert.InRange(openCount, closedCount + 1, candidates - 1);
            if (device is VulkanRHIDevice diagnosticVk)
            {
                Assert.Equal(0, diagnosticVk.ValidationErrorCount);
            }
            return;
        }
        Assert.Equal(-1, closedCount);
        if (!hiZ)
        {
            Assert.Equal(0, renderer.GpuSceneHiZDispatchesLastFrame);
            Assert.Equal(0, renderer.GpuSceneIndirectDrawsLastFrame);
        }
        scene.PointLights[900].Intensity = 0;
        Assert.True(green > CenterGreen(Capture()) + .01, "Light 900 did not affect the newly visible surface.");
        scene.PointLights[900].Intensity = 30;

        Sweep();
        var full = Capture().ToArray();
        Assert.InRange(CenterGreen(full) / green, .98, 1.02);
        scene.PointLights[144] = scene.PointLights[900];
        scene.PointLightCount = 145;
        Sweep();
        double difference = PrismGpuFixture.MeanAbsoluteRgbDifference(full, Capture());
        Assert.InRange(difference, 0, .0001);
        Assert.True(scene.TeleportInstance(door, Matrix4x4.CreateTranslation(0, 0, 2)));
        Assert.InRange(CenterGreen(Capture()), 0, closed + .01);
        if (device is VulkanRHIDevice vk)
        {
            Assert.Equal(0, vk.ValidationErrorCount);
        }

        void Sweep()
        {
            const int frames = 100;
            var cpu = new double[frames];
            var gpu = new double[frames];
            var metrics = renderer.RendererMetrics;
            host.RunFrames(8);
            for (int i = 0; i < frames; i++)
            {
                scene.Camera.Position.X = 2 * MathF.Sin(MathF.Tau * (i + 1) / frames);
                scene.Camera.UpdateMatrices((uint)i, enableJitter: false);
                host.Tick(1d / 60);
                cpu[i] = metrics.CpuFrameMilliseconds;
                gpu[i] = metrics.GpuFrameMilliseconds;
            }
            Array.Sort(cpu);
            Array.Sort(gpu);
            if (hiZ)
            {
                Assert.InRange(renderer.GpuSceneHiZDispatchesLastFrame, 1, 6);
                Assert.InRange(renderer.GpuSceneIndirectDrawsLastFrame, 1, 2);
            }
            output.WriteLine($"{backend} depth={depthPrePass} Hi-Z={hiZ} {device.Capabilities.AdapterName}, {Width}x{Height}, {scene.PointLightCount} points: " +
                $"{renderer.GpuSceneHiZDispatchesLastFrame} pyramid dispatches, {renderer.GpuSceneIndirectDrawsLastFrame} indirect batches, " +
                $"CPU p50/p95/p99 ms {cpu[49]:F3}/{cpu[94]:F3}/{cpu[98]:F3}, " +
                $"GPU p50/p95/p99 ms {gpu[49]:F3}/{gpu[94]:F3}/{gpu[98]:F3}, " +
                $"last frame {metrics.DrawCallsLastFrame} draws, {metrics.ManagedAllocatedBytesLastFrame} managed bytes, " +
                $"{device.LastFrameUploadBytes} upload bytes, center green {green:F4}.");
            scene.Camera.Position.X = 0;
            scene.Camera.UpdateMatrices(0, enableJitter: false);
        }

        ReadOnlySpan<Half> Capture()
        {
            var image = PrismGpuFixture.Capture(renderer, host);
            Assert.Equal(Width * Height * 4, image.Length);
            return image.Span;
        }
    }

    private static double CenterGreen(ReadOnlySpan<Half> image)
    {
        double sum = 0;
        for (int y = Height / 2 - 32; y < Height / 2 + 32; y++)
        {
            for (int x = Width / 2 - 32; x < Width / 2 + 32; x++)
            {
                sum += (double)image[(y * Width + x) * 4 + 1];
            }
        }
        return sum / 4096;
    }
}
