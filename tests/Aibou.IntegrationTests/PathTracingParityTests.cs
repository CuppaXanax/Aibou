using System.Diagnostics;
using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class PathTracingParityTests(ITestOutputHelper output)
{
    private const int Width = 32;
    private const int Height = 24;
    private const int GpuSamples = 32;
    private const int ReferenceSamples = 256;
    private const uint Seed = 0xA1B0_2026;
    private const int MaxBounces = 4;

    [Fact]
    public void D3D12PathTracer_MatchesCpuReferenceAndResumesDeterministically()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Xunit.Sdk.SkipException.ForSkip("D3D12 path-tracing parity requires Windows.");
        }

        D3D12RhiDevice device;
        try
        {
            device = new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = Width,
                InitialHeight = Height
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
                    $"D3D12 selected software adapter '{device.Capabilities.AdapterName}'; hardware parity is required.");
            }

            if (!device.Capabilities.SupportsRayTracing)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"D3D12 adapter '{device.Capabilities.AdapterName}' reports ray-tracing tier {device.Capabilities.RayTracingTier}.");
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

            RunParity(device, compiler);
        }
    }

    [Fact]
    public void D3D12PathTracer_ReadsBackDenoiserAovsThroughGlassTransmission()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Xunit.Sdk.SkipException.ForSkip("D3D12 path-tracing AOV validation requires Windows.");
        }

        D3D12RhiDevice device;
        try
        {
            device = new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = Width,
                InitialHeight = Height
            });
        }
        catch (Exception exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"D3D12 device is unavailable: {exception.Message}");
        }

        using (device)
        {
            if (device.Capabilities.IsSoftwareAdapter || !device.Capabilities.SupportsRayTracing)
            {
                throw Xunit.Sdk.SkipException.ForSkip("D3D12 hardware inline ray queries are unavailable.");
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

            (PathScene scene, PathCamera camera) = CreateGlassScene();
            using var tracer = new PathTracer(device, compiler, scene, camera, Width, Height, maxBounces: 3, seed: Seed);
            PathFilm film = tracer.CreateFilm();
            for (int sample = 0; sample < 32; sample++)
            {
                Assert.Equal(Width * Height, tracer.RenderSample(film));
            }
            Assert.Contains(film.Depth.ToArray(), depth => depth > 0f);
            Assert.Contains(film.WorldNormal.ToArray(), normal => normal.LengthSquared() > 0.5f);
            Assert.Contains(film.Albedo.ToArray(), albedo => albedo.LengthSquared() > 0.01f);

            Vector3 averageRadiance = Vector3.Zero;
            for (int i = 0; i < film.Pixels.Length; i++)
            {
                averageRadiance += film.Pixels[i];
                Vector3 reconstructed = film.Direct[i] + film.Indirect[i];
                float tolerance = 0.05f * MathF.Max(1f, film.Pixels[i].Length());
                Assert.InRange(Vector3.Distance(film.Pixels[i], reconstructed), 0f, tolerance);
            }

            averageRadiance /= film.Pixels.Length;
            Assert.True(
                averageRadiance.X < averageRadiance.Y && averageRadiance.Y < averageRadiance.Z,
                $"Glass transmission did not apply Beer-Lambert tinting: {averageRadiance}.");
        }
    }

    [Fact]
    public void VulkanPathTracer_MatchesCpuReferenceAndResumesDeterministically()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Vulkan runtime or SPIR-V DXC compiler is unavailable.");
        }

        VulkanRhiDevice device;
        try
        {
            device = new VulkanRhiDevice(new VulkanRhiOptions
            {
                InitialWidth = Width,
                InitialHeight = Height,
                EnableValidation = true,
                RequireValidation = false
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
                    $"Vulkan selected software adapter '{device.Capabilities.AdapterName}'; hardware parity is required.");
            }

            if (!device.Capabilities.SupportsRayTracing)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    $"Vulkan adapter '{device.Capabilities.AdapterName}' does not support ray tracing.");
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

            RunParity(device, compiler);
            Assert.True(
                device.ValidationErrorCount == 0,
                string.Join(Environment.NewLine, device.ValidationMessages));
        }
    }

    private void RunParity(IRhiDevice device, IShaderCompiler compiler)
    {
        (PathScene scene, PathCamera camera) = CreateTestScene();

        using var cpu = new PathTracer(scene, camera, Width, Height, MaxBounces, Seed);
        var reference = cpu.CreateFilm();
        Stopwatch cpuTimer = Stopwatch.StartNew();
        Render(cpu, reference, ReferenceSamples);
        cpuTimer.Stop();

        using var gpu = new PathTracer(device, compiler, scene, camera, Width, Height, MaxBounces, Seed);
        var gpuFilm = gpu.CreateFilm();
        Stopwatch gpuTimer = Stopwatch.StartNew();
        Render(gpu, gpuFilm, 8);
        byte[] lowSampleCheckpoint = Save(gpuFilm);
        PathFilm lowSampleFilm = PathFilm.Load(
            new MemoryStream(lowSampleCheckpoint, writable: false),
            gpuFilm.Fingerprint);
        Render(gpu, gpuFilm, GpuSamples - 8);
        gpuTimer.Stop();

        ParityMetrics lowSampleMetrics = Compare(lowSampleFilm, reference);
        ParityMetrics finalMetrics = Compare(gpuFilm, reference);
        Assert.True(
            finalMetrics.RelativeRgbRms <= lowSampleMetrics.RelativeRgbRms * 1.1f,
            $"GPU estimate did not converge toward the CPU reference: 8-spp error={lowSampleMetrics.RelativeRgbRms:P2}, " +
            $"32-spp error={finalMetrics.RelativeRgbRms:P2}.");
        Assert.True(
            finalMetrics.RelativeEnergyError <= 0.12f,
            $"GPU and CPU mean linear energy differ by {finalMetrics.RelativeEnergyError:P2}.");
        Assert.True(
            finalMetrics.RelativeRgbRms <= 0.35f,
            $"GPU and CPU per-pixel linear radiance RMS error is too high: {finalMetrics.RelativeRgbRms:P2}.");

        var repeatFilm = gpu.CreateFilm();
        Stopwatch repeatTimer = Stopwatch.StartNew();
        Render(gpu, repeatFilm, GpuSamples);
        repeatTimer.Stop();
        float repeatError = MaxPixelDifference(gpuFilm, repeatFilm);
        Assert.True(repeatError <= 1e-5f, $"Repeated GPU render changed pixels by {repeatError:G6}.");

        var partialFilm = gpu.CreateFilm();
        Render(gpu, partialFilm, GpuSamples / 2);
        byte[] checkpoint = Save(partialFilm);
        PathFilm resumedFilm = PathFilm.Load(
            new MemoryStream(checkpoint, writable: false),
            partialFilm.Fingerprint);
        Stopwatch resumeTimer = Stopwatch.StartNew();
        Render(gpu, resumedFilm, GpuSamples / 2);
        resumeTimer.Stop();
        float resumeError = MaxPixelDifference(gpuFilm, resumedFilm);
        Assert.True(resumeError <= 1e-5f, $"Resumed GPU render changed pixels by {resumeError:G6}.");

        output.WriteLine(
            $"{device.GetType().Name} ({device.Capabilities.AdapterName}): {Width}x{Height}, " +
            $"CPU {ReferenceSamples} spp={cpuTimer.Elapsed.TotalMilliseconds:F1} ms, " +
            $"GPU {GpuSamples} spp={gpuTimer.Elapsed.TotalMilliseconds:F1} ms, " +
            $"repeat {repeatTimer.Elapsed.TotalMilliseconds:F1} ms, resume {resumeTimer.Elapsed.TotalMilliseconds:F1} ms.");
        output.WriteLine(
            $"Mean linear luminance CPU={finalMetrics.ReferenceEnergy:F6}, GPU={finalMetrics.RenderedEnergy:F6}; " +
            $"energy error={finalMetrics.RelativeEnergyError:P2}, RGB RMS={finalMetrics.RelativeRgbRms:P2}, " +
            $"8-spp RGB RMS={lowSampleMetrics.RelativeRgbRms:P2}, repeat max delta={repeatError:G6}, " +
            $"resume max delta={resumeError:G6}.");
    }

    private static (PathScene Scene, PathCamera Camera) CreateTestScene()
    {
        const uint floorId = 1;
        const uint roughId = 2;
        const uint metalId = 3;
        const uint wallId = 4;
        PathMaterial[] materials =
        [
            new(floorId, new Vector3(0.62f, 0.62f, 0.62f), Metallic: 0f, Roughness: 0.82f),
            new(roughId, new Vector3(0.78f, 0.28f, 0.09f), Metallic: 0f, Roughness: 0.68f),
            new(metalId, new Vector3(0.72f, 0.82f, 0.9f), Metallic: 0.92f, Roughness: 0.22f),
            new(wallId, new Vector3(0.54f, 0.6f, 0.68f), Metallic: 0f, Roughness: 0.9f)
        ];
        var triangles = new List<RayTriangle>();
        AddQuad(
            triangles,
            floorId,
            new Vector3(-4f, 0f, 3f),
            new Vector3(4f, 0f, 3f),
            new Vector3(4f, 0f, -3f),
            new Vector3(-4f, 0f, -3f),
            Vector3.UnitY,
            new Vector4(0.94f, 0.94f, 0.94f, 1f));
        AddQuad(
            triangles,
            wallId,
            new Vector3(-4f, 0f, -3f),
            new Vector3(4f, 0f, -3f),
            new Vector3(4f, 4f, -3f),
            new Vector3(-4f, 4f, -3f),
            Vector3.UnitZ,
            new Vector4(0.9f, 0.94f, 1f, 1f));
        AddSphere(triangles, roughId, new Vector3(-0.9f, 0.88f, 0f), 0.88f, 14, 20,
            new Vector4(1f, 0.94f, 0.9f, 1f));
        AddSphere(triangles, metalId, new Vector3(0.95f, 0.78f, -0.45f), 0.78f, 14, 20,
            new Vector4(0.9f, 0.96f, 1f, 1f));

        AreaLight softbox = AreaLight.CreateRectangle(
            new Vector3(0f, 3.5f, 0.1f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f),
            widthMeters: 2.6f,
            heightMeters: 1.7f,
            range: 12f,
            radianceNits: 900f,
            color: Vector3.One,
            sampleCount: 16);
        PathScene scene = PathSceneFactory.Create(
            triangles.ToArray(),
            materials,
            [softbox],
            new Vector3(0.025f, 0.03f, 0.04f));

        CameraState cameraState = CameraState.CreateDefault(Width, Height);
        cameraState.Position = new Vector3(0f, 1.8f, 5.8f);
        cameraState.Target = new Vector3(0f, 1.05f, -0.25f);
        cameraState.Up = Vector3.UnitY;
        cameraState.FovYRadians = MathF.PI / 3.2f;
        cameraState.NearPlane = 0.05f;
        cameraState.FarPlane = 30f;
        cameraState.ViewportWidth = Width;
        cameraState.ViewportHeight = Height;
        return (scene, new PathCamera(cameraState));
    }

    private static (PathScene Scene, PathCamera Camera) CreateGlassScene()
    {
        const uint glassId = 1;
        var glass = new PathMaterial(glassId, Vector3.One, Roughness: 0.04f)
        {
            Transmission = 1f,
            IndexOfRefraction = 1.5f,
            Absorption = new Vector3(4f, 0.5f, 0.1f)
        };
        RayTriangle[] shell =
        [
            GlassPlane(0f, downward: false, primitive: 0, glassId),
            GlassPlane(-1f, downward: true, primitive: 1, glassId)
        ];

        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = new Vector3(0f, 0f, 5f);
        camera.Target = Vector3.Zero;
        camera.Up = Vector3.UnitY;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 30f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return (new PathScene(shell, [glass], Vector3.One), new PathCamera(camera));
    }

    private static RayTriangle GlassPlane(float z, bool downward, uint primitive, uint materialId)
    {
        Vector3 normal = downward ? -Vector3.UnitZ : Vector3.UnitZ;
        Vector3 a = new(-100f, -100f, z);
        Vector3 b = new(100f, -100f, z);
        Vector3 c = new(0f, 100f, z);
        if (downward)
        {
            (b, c) = (c, b);
        }

        var tangent = new Vector4(Vector3.UnitX, 1f);
        return new RayTriangle(
            0,
            primitive,
            new RayVertex(a, normal, tangent, Vector2.Zero, Vector4.One),
            new RayVertex(b, normal, tangent, Vector2.Zero, Vector4.One),
            new RayVertex(c, normal, tangent, Vector2.Zero, Vector4.One),
            new RaySurface(materialId, TwoSided: true));
    }

    private static void AddQuad(
        List<RayTriangle> triangles,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        Vector4 color)
    {
        RayVertex va = Vertex(a, normal, color);
        RayVertex vb = Vertex(b, normal, color);
        RayVertex vc = Vertex(c, normal, color);
        RayVertex vd = Vertex(d, normal, color);
        triangles.Add(new RayTriangle(0, (uint)triangles.Count, va, vb, vc, new RaySurface(materialId, TwoSided: true)));
        triangles.Add(new RayTriangle(0, (uint)triangles.Count, va, vc, vd, new RaySurface(materialId, TwoSided: true)));
    }

    private static void AddSphere(
        List<RayTriangle> triangles,
        uint materialId,
        Vector3 center,
        float radius,
        int stacks,
        int slices,
        Vector4 color)
    {
        for (int stack = 0; stack < stacks; stack++)
        {
            float phi0 = MathF.PI * stack / stacks;
            float phi1 = MathF.PI * (stack + 1) / stacks;
            for (int slice = 0; slice < slices; slice++)
            {
                float theta0 = 2f * MathF.PI * slice / slices;
                float theta1 = 2f * MathF.PI * (slice + 1) / slices;
                Vector3 n00 = SphereNormal(phi0, theta0);
                Vector3 n01 = SphereNormal(phi0, theta1);
                Vector3 n10 = SphereNormal(phi1, theta0);
                Vector3 n11 = SphereNormal(phi1, theta1);
                AddTriangle(triangles, materialId, center, radius, n00, n10, n11, color);
                AddTriangle(triangles, materialId, center, radius, n00, n11, n01, color);
            }
        }
    }

    private static void AddTriangle(
        List<RayTriangle> triangles,
        uint materialId,
        Vector3 center,
        float radius,
        Vector3 na,
        Vector3 nb,
        Vector3 nc,
        Vector4 color) =>
        triangles.Add(new RayTriangle(
            0,
            (uint)triangles.Count,
            Vertex(center + (na * radius), na, color),
            Vertex(center + (nb * radius), nb, color),
            Vertex(center + (nc * radius), nc, color),
            new RaySurface(materialId, TwoSided: true)));

    private static Vector3 SphereNormal(float phi, float theta) =>
        new(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));

    private static RayVertex Vertex(Vector3 position, Vector3 normal, Vector4 color) =>
        new(position, normal, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, color);

    private static void Render(PathTracer tracer, PathFilm film, int samples)
    {
        for (int sample = 0; sample < samples; sample++)
        {
            tracer.RenderSample(film);
        }
    }

    private static byte[] Save(PathFilm film)
    {
        using var stream = new MemoryStream();
        film.Save(stream);
        return stream.ToArray();
    }

    private static ParityMetrics Compare(PathFilm rendered, PathFilm reference)
    {
        Assert.Equal(reference.Width, rendered.Width);
        Assert.Equal(reference.Height, rendered.Height);
        double squaredError = 0d;
        double squaredReference = 0d;
        double renderedEnergy = 0d;
        double referenceEnergy = 0d;
        ReadOnlySpan<Vector3> actualPixels = rendered.Pixels;
        ReadOnlySpan<Vector3> referencePixels = reference.Pixels;
        for (int i = 0; i < actualPixels.Length; i++)
        {
            Vector3 actual = actualPixels[i];
            Vector3 expected = referencePixels[i];
            Vector3 difference = actual - expected;
            squaredError += difference.LengthSquared();
            squaredReference += expected.LengthSquared();
            renderedEnergy += Luminance(actual);
            referenceEnergy += Luminance(expected);
        }

        double denominator = Math.Max(squaredReference, 1e-20d);
        double relativeRgbRms = Math.Sqrt(squaredError / denominator);
        double relativeEnergyError = Math.Abs(renderedEnergy - referenceEnergy)
            / Math.Max(referenceEnergy, 1e-20d);
        double pixelCount = actualPixels.Length;
        return new ParityMetrics(
            (float)(renderedEnergy / pixelCount),
            (float)(referenceEnergy / pixelCount),
            (float)relativeEnergyError,
            (float)relativeRgbRms);
    }

    private static float MaxPixelDifference(PathFilm left, PathFilm right)
    {
        Assert.Equal(left.Pixels.Length, right.Pixels.Length);
        float max = 0f;
        for (int i = 0; i < left.Pixels.Length; i++)
        {
            max = MathF.Max(max, Vector3.Distance(left.Pixels[i], right.Pixels[i]));
        }

        return max;
    }

    private static float Luminance(Vector3 color) =>
        (0.2126f * color.X) + (0.7152f * color.Y) + (0.0722f * color.Z);

    private readonly record struct ParityMetrics(
        float RenderedEnergy,
        float ReferenceEnergy,
        float RelativeEnergyError,
        float RelativeRgbRms);
}
