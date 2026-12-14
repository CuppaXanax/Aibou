using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Vfx;

namespace Aibou.Benchmarks;

/// <summary>
/// CPU particle &amp; ribbon VFX throughput benchmark (1k -&gt; 100k active particles with curves, turbulence &amp; floor bounce)
/// verifying 0 B steady-state managed allocations.
/// </summary>
public static class VfxBenchmarkRunner
{
    public static void Run()
    {
        Console.WriteLine($"=== Aibou.Vfx Particle & Ribbon Benchmark (.NET {Environment.Version}) ===");
        Console.WriteLine($"{"Scenario",-38} | {"Active",8} | {"Step ms",9} | {"M part/s",9} | {"Alloc",7}");
        Console.WriteLine(new string('-', 83));

        RunParticleTier("CPU Particles (curves+turb+bounce)", 1_000, steps: 200);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 10_000, steps: 120);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 50_000, steps: 60);
        RunParticleTier("CPU Particles (curves+turb+bounce)", 100_000, steps: 40);
        RunRibbonTier("RibbonTrails (64 trails x 64 pts)", trailCount: 64, pointsPerTrail: 64, steps: 200);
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

        var emitter = new ParticleEmitter(new VfxEmitterDescriptor
        {
            Name = "BenchEmitter",
            MaxParticles = targetParticles,
            EmissionRate = targetParticles / 1.5f,
            Shape = VfxEmitterShape.Cone,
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
            emitter.Step(1f / 60f);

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
                trails[i].BuildMesh(camPos, verts, indices, out _, out _);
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
