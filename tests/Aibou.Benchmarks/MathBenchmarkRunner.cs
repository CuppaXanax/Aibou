using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math.Simd;

namespace Aibou.Benchmarks;

public static class MathBenchmarkRunner
{
    private static readonly int[] BatchSizes = [16, 256, 4_096, 100_000, 1_000_000];

    public static void Run()
    {
        Console.WriteLine($"=== Aibou.Core.Math.Simd Benchmark Suite (.NET {Environment.Version}) ===");
        Console.WriteLine(
            $"Capabilities: ActiveWidth={SimdMath.ActiveVectorFloatWidth} floats | " +
            $"V128={SimdMath.IsVector128Accelerated} | V256={SimdMath.IsVector256Accelerated} | V512={SimdMath.IsVector512Accelerated}");
        Console.WriteLine("Note: Fast IEEE-754 portable SIMD (non-deterministic across ISAs). Allocations measured via GC.GetAllocatedBytesForCurrentThread().");
        Console.WriteLine();
        Console.WriteLine(
            $"{"Kernel",-18} | {"Count",9} | {"Scalar",10} | {"SIMD AoS",10} | {"SIMD SoA",10} | {"Best GB/s",9} | {"Speedup",8} | {"Alloc",6}");
        Console.WriteLine(new string('-', 101));

        foreach (int n in BatchSizes)
        {
            BenchmarkIntegrate(n);
            BenchmarkDistanceSquared(n);
            BenchmarkNormalizeSafe(n);
            BenchmarkTransformPoints(n);
            BenchmarkComputeBounds(n);
            BenchmarkQuantizeFloats(n);
        }
    }

    private static void BenchmarkIntegrate(int n)
    {
        Vector3[] pos = CreateRandomVectors(n, 1);
        Vector3[] vel = CreateRandomVectors(n, 2);
        SplitSoA(pos, out float[] px, out float[] py, out float[] pz);
        SplitSoA(vel, out float[] vx, out float[] vy, out float[] vz);
        const float dt = 1f / 60f;

        // 3 arrays read/write: pos R/W (24 B) + vel R (12 B) = 36 B per element
        long bytes = n * 36L;

        double scalarUs = MeasureUs(n, () =>
        {
            for (int i = 0; i < pos.Length; i++)
            {
                pos[i] += vel[i] * dt;
            }
        }, out _);

        double aosUs = MeasureUs(n, () => SimdMath.Integrate(pos, vel, dt), out long allocAos);
        double soaUs = MeasureUs(n, () => SimdMath.IntegrateSoA(px, py, pz, vx, vy, vz, dt), out long allocSoa);

        PrintRow("Integrate", n, scalarUs, aosUs, soaUs, bytes, allocAos + allocSoa);
    }

    private static void BenchmarkDistanceSquared(int n)
    {
        Vector3[] pos = CreateRandomVectors(n, 3);
        SplitSoA(pos, out float[] px, out float[] py, out float[] pz);
        float[] res = new float[n];
        Vector3 origin = new(1.5f, -2.5f, 3.5f);

        // pos R (12 B) + res W (4 B) = 16 B per element
        long bytes = n * 16L;

        double scalarUs = MeasureUs(n, () =>
        {
            for (int i = 0; i < pos.Length; i++)
            {
                float dx = pos[i].X - origin.X;
                float dy = pos[i].Y - origin.Y;
                float dz = pos[i].Z - origin.Z;
                res[i] = (dx * dx) + (dy * dy) + (dz * dz);
            }
        }, out _);

        double aosUs = MeasureUs(n, () => SimdMath.DistanceSquared(pos, origin, res), out long allocAos);
        double soaUs = MeasureUs(n, () => SimdMath.DistanceSquaredSoA(px, py, pz, origin, res), out long allocSoa);

        PrintRow("DistanceSquared", n, scalarUs, aosUs, soaUs, bytes, allocAos + allocSoa);
    }

    private static void BenchmarkNormalizeSafe(int n)
    {
        Vector3[] src = CreateRandomVectors(n, 4);
        Vector3[] dst = new Vector3[n];
        SplitSoA(src, out float[] sx, out float[] sy, out float[] sz);
        float[] dx = new float[n];
        float[] dy = new float[n];
        float[] dz = new float[n];

        // src R (12 B) + dst W (12 B) = 24 B per element
        long bytes = n * 24L;

        double scalarUs = MeasureUs(n, () =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                Vector3 v = src[i];
                float lenSq = (v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z);
                if (lenSq > 1e-12f)
                {
                    float inv = 1f / MathF.Sqrt(lenSq);
                    dst[i] = new Vector3(v.X * inv, v.Y * inv, v.Z * inv);
                }
                else
                {
                    dst[i] = Vector3.Zero;
                }
            }
        }, out _);

        double aosUs = MeasureUs(n, () => SimdMath.NormalizeSafe(src, dst), out long allocAos);
        double soaUs = MeasureUs(n, () => SimdMath.NormalizeSafeSoA(sx, sy, sz, dx, dy, dz), out long allocSoa);

        PrintRow("NormalizeSafe", n, scalarUs, aosUs, soaUs, bytes, allocAos + allocSoa);
    }

    private static void BenchmarkTransformPoints(int n)
    {
        Vector3[] src = CreateRandomVectors(n, 5);
        Vector3[] dst = new Vector3[n];
        SplitSoA(src, out float[] sx, out float[] sy, out float[] sz);
        float[] dx = new float[n];
        float[] dy = new float[n];
        float[] dz = new float[n];
        Matrix4x4 mat = Matrix4x4.CreateScale(1.5f, 0.75f, 2.0f) *
                        Matrix4x4.CreateRotationY(0.7f) *
                        Matrix4x4.CreateTranslation(3f, -2f, 5f);

        // src R (12 B) + dst W (12 B) = 24 B per element
        long bytes = n * 24L;

        double scalarUs = MeasureUs(n, () =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                Vector3 p = src[i];
                dst[i] = new Vector3(
                    (p.X * mat.M11) + (p.Y * mat.M21) + (p.Z * mat.M31) + mat.M41,
                    (p.X * mat.M12) + (p.Y * mat.M22) + (p.Z * mat.M32) + mat.M42,
                    (p.X * mat.M13) + (p.Y * mat.M23) + (p.Z * mat.M33) + mat.M43);
            }
        }, out _);

        double aosUs = MeasureUs(n, () => SimdMath.TransformPoints(src, in mat, dst), out long allocAos);
        double soaUs = MeasureUs(n, () => SimdMath.TransformPointsSoA(sx, sy, sz, in mat, dx, dy, dz), out long allocSoa);

        PrintRow("TransformPoints", n, scalarUs, aosUs, soaUs, bytes, allocAos + allocSoa);
    }

    private static void BenchmarkComputeBounds(int n)
    {
        Vector3[] pts = CreateRandomVectors(n, 6);
        SplitSoA(pts, out float[] px, out float[] py, out float[] pz);
        Vector3 sinkMin = default;
        Vector3 sinkMax = default;

        // pts R (12 B) per element
        long bytes = n * 12L;

        double scalarUs = MeasureUs(n, () =>
        {
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < pts.Length; i++)
            {
                Vector3 p = pts[i];
                if (p.X < minX)
                {
                    minX = p.X;
                }

                if (p.Y < minY)
                {
                    minY = p.Y;
                }

                if (p.Z < minZ)
                {
                    minZ = p.Z;
                }

                if (p.X > maxX)
                {
                    maxX = p.X;
                }

                if (p.Y > maxY)
                {
                    maxY = p.Y;
                }

                if (p.Z > maxZ)
                {
                    maxZ = p.Z;
                }
            }
            sinkMin = new Vector3(minX, minY, minZ);
            sinkMax = new Vector3(maxX, maxY, maxZ);
        }, out _);

        double aosUs = MeasureUs(n, () => SimdMath.ComputeBounds(pts, out sinkMin, out sinkMax), out long allocAos);
        double soaUs = MeasureUs(n, () => SimdMath.ComputeBoundsSoA(px, py, pz, out sinkMin, out sinkMax), out long allocSoa);

        KeepAlive(sinkMin + sinkMax);
        PrintRow("ComputeBounds", n, scalarUs, aosUs, soaUs, bytes, allocAos + allocSoa);
    }

    private static void BenchmarkQuantizeFloats(int n)
    {
        Random rng = new(7);
        float[] src = new float[n];
        uint[] dst = new uint[n];
        for (int i = 0; i < n; i++)
        {
            src[i] = (float)(rng.NextDouble() * 100.0 - 50.0);
        }

        // src R (4 B) + dst W (4 B) = 8 B per element
        long bytes = n * 8L;

        double scalarUs = MeasureUs(n, () =>
        {
            const float min = -50f;
            const float maxQ = 65535f;
            const float scale = maxQ / 100f;
            for (int i = 0; i < src.Length; i++)
            {
                float s = (src[i] - min) * scale;
                if (s < 0f)
                {
                    s = 0f;
                }
                else if (s > maxQ)
                {
                    s = maxQ;
                }

                dst[i] = (uint)(s + 0.5f);
            }
        }, out _);

        double simdUs = MeasureUs(n, () => SimdMath.QuantizeFloats(src, -50f, 50f, 16, dst), out long allocSimd);

        double gbPerSec = simdUs > 0.0 ? (bytes / (simdUs * 1e-6)) / 1e9 : 0.0;
        double speedup = simdUs > 0.0 ? scalarUs / simdUs : 1.0;
        Console.WriteLine(
            $"{"QuantizeFloats",-18} | {n,9:N0} | {FormatTime(scalarUs),10} | {"-",10} | {FormatTime(simdUs),10} | {gbPerSec,6:F2} GB/s | {speedup,7:F2}x | {allocSimd,4} B");
    }

    private static double MeasureUs(int n, Action action, out long allocatedBytes)
    {
        int iterations = n switch
        {
            <= 256 => 20_000,
            <= 4_096 => 4_000,
            <= 100_000 => 100,
            _ => 15
        };

        int warmup = Math.Max(4, iterations / 10);
        for (int i = 0; i < warmup; i++)
        {
            action();
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            action();
        }

        long end = Stopwatch.GetTimestamp();
        allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        double totalUs = (end - start) * 1_000_000.0 / Stopwatch.Frequency;
        return totalUs / iterations;
    }

    private static void PrintRow(string name, int n, double scalarUs, double aosUs, double soaUs, long bytes, long allocBytes)
    {
        double bestSimdUs = Math.Min(aosUs, soaUs);
        double gbPerSec = bestSimdUs > 0.0 ? (bytes / (bestSimdUs * 1e-6)) / 1e9 : 0.0;
        double speedup = bestSimdUs > 0.0 ? scalarUs / bestSimdUs : 1.0;
        Console.WriteLine(
            $"{name,-18} | {n,9:N0} | {FormatTime(scalarUs),10} | {FormatTime(aosUs),10} | {FormatTime(soaUs),10} | {gbPerSec,6:F2} GB/s | {speedup,7:F2}x | {allocBytes,4} B");
    }

    private static string FormatTime(double us) =>
        us >= 1000.0 ? $"{us / 1000.0:F3} ms" : $"{us:F2} us";

    private static Vector3[] CreateRandomVectors(int n, int seed)
    {
        Random rng = new(seed);
        Vector3[] arr = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            arr[i] = new Vector3(
                (float)(rng.NextDouble() * 20.0 - 10.0),
                (float)(rng.NextDouble() * 20.0 - 10.0),
                (float)(rng.NextDouble() * 20.0 - 10.0));
        }
        return arr;
    }

    private static void SplitSoA(Vector3[] src, out float[] x, out float[] y, out float[] z)
    {
        x = new float[src.Length];
        y = new float[src.Length];
        z = new float[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            x[i] = src[i].X;
            y[i] = src[i].Y;
            z[i] = src[i].Z;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void KeepAlive(Vector3 _)
    {
    }
}
