using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Animation.Curves;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Shaders;
using Aibou.VFX;

namespace Aibou.Benchmarks;

/// <summary>
/// CPU &amp; D3D12 GPU compute particle &amp; ribbon VFX throughput benchmark (1k -&gt; 100k CPU, 100k -&gt; 1,000,000 GPU particles)
/// verifying 0 B steady-state managed allocations.
/// </summary>
public static class VFXBenchmarkRunner
{
    public static void Run()
    {
        Console.WriteLine($"=== Aibou.VFX Particle & Ribbon Benchmark (.NET {Environment.Version}) ===");
        Console.WriteLine($"{"Scenario",-38} | {"Active",9} | {"Step ms",9} | {"M part/s",9} | {"Alloc",7}");
        Console.WriteLine(new string('-', 84));

        RunParticleTier("CPU Particles (curves+turb+bounce)", 1_000, steps: 200);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 10_000, steps: 120);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 50_000, steps: 60);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 100_000, steps: 40);
        RunRibbonTier("RibbonTrails (64 trails x 64 pts)", trailCount: 64, pointsPerTrail: 64, steps: 200);
        Console.WriteLine(new string('-', 84));
        RunGpuParticleBenchmarks();
    }

    private static void RunGpuParticleBenchmarks()
    {
        bool useWarp = Environment.GetEnvironmentVariable("AIBOU_VFX_WARP") == "1";
        using var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = 256;
                o.InitialHeight = 256;
                if (useWarp)
                {
                    o.AdapterPreference = RHIAdapterPreference.Software;
                    o.EnableDebugLayer = true;
                }
            })
            .Build();
        host.Start();

        var device = host.Services.GetRequiredService<IRHIDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        if (useWarp)
        {
            var request = VFXShaders.ParticleSim.CreateShaderCompileRequest(
                device, VFXShaders.ParticleSimEntry, "AibouVFXParticleSimCS");
            Console.WriteLine("--- Generated shader ---");
            Console.WriteLine(request.Source);
            Console.WriteLine("----------------------");
        }

        RHIPipelineHandle pipeline = ShaderPipelineFactory.CreateCompute(
            device, compiler, VFXShaders.ParticleSim, VFXShaders.ParticleSimProgram);

        const int maxParticles = 1_000_000;
        uint stride = (uint)Unsafe.SizeOf<VFXParticle>();
        RHIBufferHandle gpuParticles = device.CreateBuffer(new RHIBufferDesc(
            (ulong)maxParticles * stride,
            RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource,
            RHIHeapType.Default,
            stride,
            DebugName: "VFXBenchGpuParticles"));

        var seedData = new VFXParticle[maxParticles];
        for (int i = 0; i < maxParticles; i++)
        {
            float a = (i % 360) * (MathF.PI / 180f);
            seedData[i] = new VFXParticle
            {
                Position = new Vector3(MathF.Cos(a) * 2f, 1.5f + (i % 10) * 0.25f, MathF.Sin(a) * 2f),
                Age = 0f,
                Velocity = new Vector3(MathF.Cos(a) * 5f, 6f, MathF.Sin(a) * 5f),
                Lifetime = 10000f,
                Color = new Vector4(1f, 0.6f, 0.2f, 1f),
                Size = 0.15f,
                Rotation = 0f,
                AngularVelocity = 1.5f,
                Alive = 1u,
            };
        }
        device.UploadBufferData<VFXParticle>(gpuParticles, seedData);
        device.WaitIdle();

        bool transitioned = false;
        try
        {
            RunGpuTier(device, pipeline, gpuParticles, ref transitioned, "GPU Compute Particles (D3D12)", 100_000, frames: 60);
            RunGpuTier(device, pipeline, gpuParticles, ref transitioned, "GPU Compute Particles (D3D12)", 500_000, frames: 60);
            RunGpuTier(device, pipeline, gpuParticles, ref transitioned, "GPU Compute Particles (D3D12)", 1_000_000, frames: 60);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"GPU tier failed: {ex}");
            throw;
        }
        finally
        {
            try
            { device.WaitIdle(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"VFX benchmark GPU drain failed: {ex.Message}");
            }
            device.DestroyBuffer(gpuParticles);
            device.DestroyPipeline(pipeline);
        }
    }

    private static void RunGpuTier(IRHIDevice device, RHIPipelineHandle pipeline, RHIBufferHandle gpuParticles, ref bool transitioned, string label, int particleCount, int frames)
    {
        uint groups = ((uint)particleCount + 63u) / 64u;
        float simTime = 0f;
        bool localTransitioned = transitioned;

        void ExecuteOneFrame()
        {
            simTime += 1f / 60f;
            var constants = new GpuParticleSimConstants
            {
                GravityAndDeltaTime = new Float4(0f, -9.81f, 0f, 1f / 60f),
                DragFloorBounceAndTime = new Float4(0.2f, 0f, 0.55f, simTime),
                TurbulenceAndPad = new Float4(1.2f, 0f, 0f, 0f),
                ParticleCount = (uint)particleCount,
                EnableFloorCollision = 1u,
            };

            device.BeginFrame();
            IRHICommandList cmd = device.AcquireCommandList(RHIQueueType.Graphics);
            if (!localTransitioned)
            {
                Span<RHIResourceBarrier> initBarrier = [RHIResourceBarrier.Transition(gpuParticles, RHIResourceState.Common, RHIResourceState.UnorderedAccess)];
                cmd.ResourceBarrier(initBarrier);
                localTransitioned = true;
            }
            cmd.BeginProfileScope("VFXGpuSim");
            cmd.SetPipeline(pipeline);
            VFXShaders.BindParticleSim(cmd, in constants, gpuParticles);
            cmd.Dispatch(groups, 1u, 1u);
            Span<RHIResourceBarrier> uavBarrier = [RHIResourceBarrier.Transition(gpuParticles, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess)];
            cmd.ResourceBarrier(uavBarrier);
            cmd.EndProfileScope();
            device.Submit(cmd);
            device.EndFrame();
            device.Present();
        }

        // Warmup
        for (int w = 0; w < 10; w++)
        {
            ExecuteOneFrame();
        }

        device.WaitIdle();

        double totalGpuMs = 0.0;
        int gpuSamples = 0;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();

        for (int f = 0; f < frames; f++)
        {
            ExecuteOneFrame();
            ReadOnlySpan<GpuPassTiming> passTimings = device.GetLastGpuPassTimings();
            for (int p = 0; p < passTimings.Length; p++)
            {
                if (passTimings[p].Name == "VFXGpuSim")
                {
                    totalGpuMs += passTimings[p].DurationMs;
                    gpuSamples++;
                }
            }
        }
        device.WaitIdle();
        double wallMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        transitioned = localTransitioned;

        double gpuAvgMs = gpuSamples > 0 ? totalGpuMs / gpuSamples : 0.0;
        double wallAvgMs = wallMs / frames;
        double measuredMs = gpuSamples > 0 ? gpuAvgMs : wallAvgMs;
        double mPartPerSec = (particleCount / (measuredMs / 1000.0)) / 1e6;

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{label,-38} | {particleCount,9:N0} | {measuredMs,6:F3} ms | {mPartPerSec,9:F1} | {allocDelta,5} B  (gpu={gpuAvgMs:F3}ms [{gpuSamples}], wall={wallAvgMs:F3}ms)"));
    }

    private static void RunParticleTier(string label, int targetParticles, int steps)
    {
        var sizeCurve = new FloatCurve();
        sizeCurve.AddKey(0f, 0.25f);
        sizeCurve.AddKey(0.7f, 0.45f);
        sizeCurve.AddKey(1f, 0.02f);

        var colorCurve = new Vector4Curve();
        colorCurve.AddKey(0f, new Vector4(1f, 0.8f, 0.2f, 1f));
        colorCurve.AddKey(0.5f, new Vector4(1f, 0.3f, 0.05f, 0.9f));
        colorCurve.AddKey(1f, new Vector4(0.2f, 0.1f, 0.1f, 0f));

        var emitter = new ParticleEmitter(new VFXEmitterDescriptor
        {
            Name = "BenchEmitter",
            MaxParticles = targetParticles,
            EmissionRate = targetParticles / 1.5f,
            Shape = VFXEmitterShape.Cone,
            ConeAngleRadians = 0.5f,
            MinSpeed = 4f,
            MaxSpeed = 12f,
            MinLifetime = 1.2f,
            MaxLifetime = 2.0f,
            Gravity = new Vector3(0f, -9.81f, 0f),
            Drag = 0.2f,
            TurbulenceStrength = 1.2f,
            SizeOverLifetime = sizeCurve,
            ColorOverLifetime = colorCurve,
        }, seed: 42u)
        {
            EnableFloorCollision = true,
            FloorY = 0f,
            BounceRestitution = 0.55f,
        };

        // Pre-fill to steady-state active population.
        emitter.Emit(targetParticles);
        for (int w = 0; w < 20; w++)
        {
            emitter.Step(1f / 60f);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        long totalParticlesStepped = 0;
        for (int i = 0; i < steps; i++)
        {
            emitter.Step(1f / 60f);
            totalParticlesStepped += emitter.ActiveCount;
        }
        double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        double avgMs = elapsedMs / steps;
        double avgActive = (double)totalParticlesStepped / steps;
        double mPartPerSec = (totalParticlesStepped / (elapsedMs / 1000.0)) / 1e6;

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{label,-38} | {avgActive,8:N0} | {avgMs,6:F3} ms | {mPartPerSec,9:F2} | {allocDelta,5} B"));
    }

    private static void RunRibbonTier(string label, int trailCount, int pointsPerTrail, int steps)
    {
        var widthCurve = new FloatCurve();
        widthCurve.AddKey(0f, 0.35f);
        widthCurve.AddKey(1f, 0.02f);

        var trails = new RibbonTrail[trailCount];
        for (int i = 0; i < trailCount; i++)
        {
            trails[i] = new RibbonTrail(pointsPerTrail, lifetimeSeconds: 1.0f, baseWidth: 0.35f)
            {
                WidthOverLifetime = widthCurve,
            };
            for (int p = 0; p < pointsPerTrail; p++)
            {
                trails[i].PushPoint(new Vector3(i * 0.5f, MathF.Sin(p * 0.2f), p * 0.15f));
                trails[i].Update(1f / 60f);
            }
        }

        var verts = new RibbonVertex[pointsPerTrail * 2];
        var indices = new uint[pointsPerTrail * 6];
        Vector3 camPos = new(0f, 10f, -15f);

        // Warmup
        for (int w = 0; w < 20; w++)
        {
            for (int i = 0; i < trailCount; i++)
            {
                trails[i].BuildMesh(camPos, verts, indices, out _, out _);
            }
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        long totalVerts = 0;
        for (int s = 0; s < steps; s++)
        {
            for (int i = 0; i < trailCount; i++)
            {
                trails[i].PushPoint(new Vector3(i * 0.5f, MathF.Sin((s + i) * 0.1f), s * 0.15f));
                trails[i].Update(1f / 60f);
                trails[i].BuildMesh(camPos, verts, indices, out int vc, out _);
                totalVerts += vc;
            }
        }
        double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        double avgMs = elapsedMs / steps;
        double mVertsPerSec = (totalVerts / (elapsedMs / 1000.0)) / 1e6;

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{label,-38} | {trailCount * pointsPerTrail,8:N0} | {avgMs,6:F3} ms | {mVertsPerSec,9:F2} | {allocDelta,5} B"));
    }
}
