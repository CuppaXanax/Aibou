using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;

namespace Aibou.IntegrationTests;

internal static class PrismGpuFixture
{
    // Acceptance bounds are fixed before the first GPU run and must not be tuned to observed output.
    internal const double GrayCardRelativeTolerance = 0.12d;
    internal const double IdealLambertianRelativeTolerance = 0.05d;
    internal const double PointInverseSquareRelativeTolerance = 0.10d;
    internal const double DisplayStopRatioRelativeTolerance = 0.10d;
    internal const double EnvironmentRotationMinimumMeanAbsoluteDifference = 0.005d;
    internal const float EnvironmentHighlightMinimum = 1.01f;
    internal const float MotionChannelDeltaThreshold = 0.05f;
    internal const int MotionChangedPixelMinimum = 24;

    internal static (bool Available, string Detail) ProbeBackend(string backend)
    {
        if (backend == "d3d12" && !OperatingSystem.IsWindows())
        {
            return (false, "D3D12 requires Windows.");
        }
        if (backend == "vulkan")
        {
            return VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc
                ? (true, "Vulkan device and SPIR-V DXC probes passed.")
                : (false, "Vulkan runtime/device or SPIR-V DXC probe failed.");
        }

        if (backend != "d3d12")
        {
            throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown GPU backend.");
        }

        try
        {
            using var device = new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = 16,
                InitialHeight = 16,
                AdapterPreference = RhiAdapterPreference.Default
            });
            return (true, "A hardware-preferred D3D12 device probe passed.");
        }
        catch (Exception exception)
        {
            return (false, $"D3D12 device probe failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    internal static (bool Available, string Detail) ProbeMesaVulkanBackend()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return (false, "Vulkan runtime/device or SPIR-V DXC probe failed.");
        }

        try
        {
            using var device = new VulkanRhiDevice(new VulkanRhiOptions
            {
                InitialWidth = 16,
                InitialHeight = 16,
                AdapterPreference = RhiAdapterPreference.Software,
                EnableValidation = true
            });
            string name = device.Capabilities.AdapterName;
            bool mesaSoftware = name.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("lavapipe", StringComparison.OrdinalIgnoreCase);
            return mesaSoftware
                ? (true, $"Mesa software Vulkan adapter probe passed: {name}.")
                : (false, $"Software-preferred Vulkan selected '{name}', not Mesa llvmpipe/lavapipe.");
        }
        catch (Exception exception)
        {
            return (false, $"Mesa Vulkan probe failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    internal static IAibouHost CreateHost(string backend, uint width, uint height,
        Action<RendererOptions>? configure = null,
        Action<AibouHostBuilder>? configureBuilder = null,
        RhiAdapterPreference adapterPreference = RhiAdapterPreference.Default)
    {
        AibouHostBuilder builder = AibouHostBuilder.Create();
        configureBuilder?.Invoke(builder);
        if (backend == "d3d12")
        {
            builder.UseD3D12Rhi(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.AdapterPreference = adapterPreference;
            });
        }
        else if (backend == "vulkan")
        {
            builder.UseVulkanRhi(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.AdapterPreference = adapterPreference;
                options.EnableValidation = true;
            });
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown GPU backend.");
        }

        return builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = width;
                options.Height = height;
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = true;
                options.MaxShadowedSpotLights = 0;
                options.ClearColor = new Color4(0f, 0f, 0f, 1f);
                configure?.Invoke(options);
            })
            .Build();
    }

    internal static long MeasureAllocations(Action frameAction, int warmupFrames, int measuredFrames)
    {
        for (int i = 0; i < warmupFrames; i++)
        {
            frameAction();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Thread.Sleep(25);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measuredFrames; i++)
        {
            frameAction();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    internal static CameraState CreateCamera(
        uint width,
        uint height,
        Vector3 target,
        float distance = 3f)
    {
        CameraState camera = CameraState.CreateDefault(width, height);
        camera.Position = target + new Vector3(0f, 0f, distance);
        camera.Target = target;
        camera.Up = Vector3.UnitY;
        camera.Lens = new PhysicalLens(50d, 36d, 24d);
        camera.SensorFit = PhysicalSensorFit.Vertical;
        camera.UpdateMatrices(0, enableJitter: false);
        return camera;
    }

    internal static void ConfigureCamera(RendererSubsystem renderer, uint width, uint height, float distance = 3f)
    {
        renderer.Scene.Camera = CreateCamera(width, height, Vector3.Zero, distance);
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
    }

    internal static void ConfigurePhysicalImaging(RendererSubsystem renderer)
    {
        renderer.Scene.Imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
    }

    internal static void ConfigureGrayCardLight(RendererSubsystem renderer)
    {
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 100f,
            PhotometryMode = LightPhotometryMode.Physical,
            CastsShadows = false
        };
    }

    internal static AssetHandle<AibouMaterial> CreateGrayCardMaterial(ContentManager content) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = "PrismCalibratedGrayCard",
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 0f,
                [MaterialParameterNames.Roughness] = 1f
            },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.18f, 0.18f, 0.18f, 1f)
            }
        });

    internal static ReadOnlyMemory<Half> Capture(RendererSubsystem renderer, IAibouHost host)
    {
        renderer.RequestHdrCapture();
        host.RunFrames(1);
        ReadOnlyMemory<Half> pixels = renderer.CapturedHdrRgba;
        int expectedValues = checked(renderer.CapturedHdrWidth * renderer.CapturedHdrHeight * 4);
        Xunit.Assert.Equal(expectedValues, pixels.Length);
        Xunit.Assert.True(renderer.CapturedHdrWidth > 0);
        Xunit.Assert.True(renderer.CapturedHdrHeight > 0);
        return pixels;
    }

    internal static AibouMesh CreateSphere(float radius, int rings = 20, int slices = 28)
    {
        var vertices = new AibouVertex[(rings + 1) * (slices + 1)];
        var indices = new uint[rings * slices * 6];
        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = v * MathF.PI;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);
            for (int x = 0; x <= slices; x++)
            {
                float u = (float)x / slices;
                float theta = u * MathF.Tau;
                Vector3 normal = new(sinPhi * MathF.Cos(theta), cosPhi, sinPhi * MathF.Sin(theta));
                vertices[y * (slices + 1) + x] = new AibouVertex
                {
                    Position = normal * radius,
                    Normal = normal,
                    TexCoord = new Vector2(u, v),
                    Tangent = new Vector4(-MathF.Sin(theta), 0f, MathF.Cos(theta), 1f),
                    Color = Vector4.One
                };
            }
        }

        int index = 0;
        int stride = slices + 1;
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < slices; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = a + (uint)stride;
                uint d = c + 1;
                indices[index++] = a;
                indices[index++] = c;
                indices[index++] = b;
                indices[index++] = b;
                indices[index++] = c;
                indices[index++] = d;
            }
        }

        return new AibouMesh
        {
            Name = "PrismAcceptanceSphere",
            Vertices = vertices,
            Indices = indices,
            Bounds = new BoundingBox(new Vector3(-radius), new Vector3(radius))
        };
    }

    internal static double MeanAbsoluteRgbDifference(ReadOnlySpan<Half> left, ReadOnlySpan<Half> right)
    {
        Xunit.Assert.Equal(left.Length, right.Length);
        double total = 0d;
        int count = 0;
        for (int i = 0; i < left.Length; i += 4)
        {
            total += Math.Abs((float)left[i] - (float)right[i]);
            total += Math.Abs((float)left[i + 1] - (float)right[i + 1]);
            total += Math.Abs((float)left[i + 2] - (float)right[i + 2]);
            count += 3;
        }

        return total / count;
    }

    internal static double MeanCenterLuminance(ReadOnlySpan<Half> rgba, int width, int height)
    {
        int centerX = width / 2;
        int centerY = height / 2;
        double sum = 0d;
        int samples = 0;
        for (int y = centerY - 2; y <= centerY + 2; y++)
        {
            for (int x = centerX - 2; x <= centerX + 2; x++)
            {
                sum += Luminance(rgba, width, x, y);
                samples++;
            }
        }

        return sum / samples;
    }

    internal static double MeanLuminanceInRegion(
        ReadOnlySpan<Half> rgba,
        int width,
        int height,
        float centerXFraction,
        float centerYFraction)
    {
        int centerX = Math.Clamp((int)MathF.Round(centerXFraction * (width - 1)), 0, width - 1);
        int centerY = Math.Clamp((int)MathF.Round(centerYFraction * (height - 1)), 0, height - 1);
        int radius = Math.Max(2, Math.Min(width, height) / 24);
        double sum = 0d;
        int samples = 0;
        for (int y = Math.Max(0, centerY - radius); y <= Math.Min(height - 1, centerY + radius); y++)
        {
            for (int x = Math.Max(0, centerX - radius); x <= Math.Min(width - 1, centerX + radius); x++)
            {
                sum += Luminance(rgba, width, x, y);
                samples++;
            }
        }

        return samples == 0 ? 0d : sum / samples;
    }

    internal static float MaxRgb(ReadOnlySpan<Half> rgba)
    {
        float maximum = float.NegativeInfinity;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            maximum = Math.Max(maximum, Math.Max((float)rgba[i], Math.Max((float)rgba[i + 1], (float)rgba[i + 2])));
        }

        return maximum;
    }

    internal static int CountChangedPixels(ReadOnlySpan<Half> before, ReadOnlySpan<Half> after, float channelThreshold)
    {
        Xunit.Assert.Equal(before.Length, after.Length);
        int changed = 0;
        for (int i = 0; i < before.Length; i += 4)
        {
            float deltaR = Math.Abs((float)before[i] - (float)after[i]);
            float deltaG = Math.Abs((float)before[i + 1] - (float)after[i + 1]);
            float deltaB = Math.Abs((float)before[i + 2] - (float)after[i + 2]);
            if (Math.Max(deltaR, Math.Max(deltaG, deltaB)) >= channelThreshold)
            {
                changed++;
            }
        }

        return changed;
    }

    private static double Luminance(ReadOnlySpan<Half> rgba, int width, int x, int y)
    {
        int offset = checked((y * width + x) * 4);
        float red = (float)rgba[offset];
        float green = (float)rgba[offset + 1];
        float blue = (float)rgba[offset + 2];
        return 0.2126d * red + 0.7152d * green + 0.0722d * blue;
    }
}
