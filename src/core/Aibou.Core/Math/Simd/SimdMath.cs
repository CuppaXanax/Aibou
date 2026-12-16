using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Aibou.Core.Math.Simd;

/// <summary>
/// Provides portable, zero-allocation SIMD batch math kernels over contiguous spans using
/// <see cref="Vector512{T}"/>, <see cref="Vector256{T}"/>, and <see cref="Vector128{T}"/> with scalar tail fallbacks.
/// </summary>
/// <remarks>
/// <para>
/// All kernels follow Aibou's right-handed Y-up (<c>-Z</c> forward, <c>+X</c> right), row-vector <see cref="Matrix4x4"/>,
/// and radian conventions.
/// </para>
/// <para>
/// <b>Determinism note:</b> <see cref="SimdMath"/> is fast IEEE-754 floating-point math and is <b>not</b>
/// cross-platform bit-exact deterministic across ISAs or vector widths. Deterministic lockstep simulation
/// uses <c>Aibou.Networking.Lockstep.Fix64</c>.
/// </para>
/// </remarks>
public static class SimdMath
{
    private const float LengthSquaredEpsilon = 1e-12f;

    /// <summary>Gets a value indicating whether 128-bit SIMD vectors are hardware-accelerated on the current platform.</summary>
    public static bool IsVector128Accelerated => Vector128.IsHardwareAccelerated;

    /// <summary>Gets a value indicating whether 256-bit SIMD vectors are hardware-accelerated on the current platform.</summary>
    public static bool IsVector256Accelerated => Vector256.IsHardwareAccelerated;

    /// <summary>Gets a value indicating whether 512-bit SIMD vectors are hardware-accelerated on the current platform.</summary>
    public static bool IsVector512Accelerated => Vector512.IsHardwareAccelerated;

    /// <summary>Gets the active hardware-accelerated SIMD lane width in single-precision floats (16, 8, 4, or 1).</summary>
    public static int ActiveVectorFloatWidth =>
        Vector512.IsHardwareAccelerated ? Vector512<float>.Count :
        Vector256.IsHardwareAccelerated ? Vector256<float>.Count :
        Vector128.IsHardwareAccelerated ? Vector128<float>.Count :
        1;

    /// <summary>
    /// Integrates AoS positions in-place (<c>positions[i] += velocities[i] * deltaTime</c>).
    /// </summary>
    public static void Integrate(Span<Vector3> positions, ReadOnlySpan<Vector3> velocities, float deltaTime)
    {
        if (velocities.Length != positions.Length)
        {
            throw new ArgumentException("Span lengths must match.", nameof(velocities));
        }

        if (positions.IsEmpty)
        {
            return;
        }

        Span<float> posFloats = MemoryMarshal.Cast<Vector3, float>(positions);
        ReadOnlySpan<float> velFloats = MemoryMarshal.Cast<Vector3, float>(velocities);
        MultiplyAdd(posFloats, velFloats, deltaTime, posFloats);
    }

    /// <summary>
    /// Integrates SoA positions in-place (<c>pos[i] += vel[i] * deltaTime</c>) for X, Y, and Z channels.
    /// </summary>
    public static void IntegrateSoA(
        Span<float> posX,
        Span<float> posY,
        Span<float> posZ,
        ReadOnlySpan<float> velX,
        ReadOnlySpan<float> velY,
        ReadOnlySpan<float> velZ,
        float deltaTime)
    {
        int count = posX.Length;
        if (posY.Length != count || posZ.Length != count ||
            velX.Length != count || velY.Length != count || velZ.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            return;
        }

        MultiplyAdd(posX, velX, deltaTime, posX);
        MultiplyAdd(posY, velY, deltaTime, posY);
        MultiplyAdd(posZ, velZ, deltaTime, posZ);
    }

    /// <summary>
    /// Computes <c>dst[i] = a[i] + b[i] * scalar</c> across contiguous single-precision float spans.
    /// </summary>
    public static void MultiplyAdd(
        ReadOnlySpan<float> a,
        ReadOnlySpan<float> b,
        float scalar,
        Span<float> dst)
    {
        int count = a.Length;
        if (b.Length != count)
        {
            throw new ArgumentException("Span lengths must match.", nameof(b));
        }

        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        ref float aRef = ref MemoryMarshal.GetReference(a);
        ref float bRef = ref MemoryMarshal.GetReference(b);
        ref float dstRef = ref MemoryMarshal.GetReference(dst);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> vScalar = Vector512.Create(scalar);
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> va = Vector512.LoadUnsafe(ref aRef, (nuint)i);
                Vector512<float> vb = Vector512.LoadUnsafe(ref bRef, (nuint)i);
                Vector512.StoreUnsafe(va + (vb * vScalar), ref dstRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            Vector256<float> vScalar = Vector256.Create(scalar);
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> va = Vector256.LoadUnsafe(ref aRef, (nuint)i);
                Vector256<float> vb = Vector256.LoadUnsafe(ref bRef, (nuint)i);
                Vector256.StoreUnsafe(va + (vb * vScalar), ref dstRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            Vector128<float> vScalar = Vector128.Create(scalar);
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> va = Vector128.LoadUnsafe(ref aRef, (nuint)i);
                Vector128<float> vb = Vector128.LoadUnsafe(ref bRef, (nuint)i);
                Vector128.StoreUnsafe(va + (vb * vScalar), ref dstRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            Unsafe.Add(ref dstRef, i) = Unsafe.Add(ref aRef, i) + (Unsafe.Add(ref bRef, i) * scalar);
        }
    }

    /// <summary>
    /// Computes squared Euclidean distance from <paramref name="origin"/> to each AoS position in <paramref name="positions"/>.
    /// </summary>
    public static void DistanceSquared(
        ReadOnlySpan<Vector3> positions,
        Vector3 origin,
        Span<float> results)
    {
        int count = positions.Length;
        if (results.Length != count)
        {
            throw new ArgumentException("Results span length must match positions.", nameof(results));
        }

        if (count == 0)
        {
            return;
        }

        ref Vector3 posRef = ref MemoryMarshal.GetReference(positions);
        ref float resRef = ref MemoryMarshal.GetReference(results);
        int i = 0;

        int unrolledLimit = count - 4;
        for (; i <= unrolledLimit; i += 4)
        {
            Vector3 d0 = Unsafe.Add(ref posRef, i) - origin;
            Vector3 d1 = Unsafe.Add(ref posRef, i + 1) - origin;
            Vector3 d2 = Unsafe.Add(ref posRef, i + 2) - origin;
            Vector3 d3 = Unsafe.Add(ref posRef, i + 3) - origin;

            Unsafe.Add(ref resRef, i) = d0.LengthSquared();
            Unsafe.Add(ref resRef, i + 1) = d1.LengthSquared();
            Unsafe.Add(ref resRef, i + 2) = d2.LengthSquared();
            Unsafe.Add(ref resRef, i + 3) = d3.LengthSquared();
        }

        for (; i < count; i++)
        {
            Vector3 d = Unsafe.Add(ref posRef, i) - origin;
            Unsafe.Add(ref resRef, i) = d.LengthSquared();
        }
    }

    /// <summary>
    /// Computes squared Euclidean distance from <paramref name="origin"/> to each SoA position <c>(px[i], py[i], pz[i])</c>.
    /// </summary>
    public static void DistanceSquaredSoA(
        ReadOnlySpan<float> px,
        ReadOnlySpan<float> py,
        ReadOnlySpan<float> pz,
        Vector3 origin,
        Span<float> results)
    {
        int count = px.Length;
        if (py.Length != count || pz.Length != count || results.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            return;
        }

        ref float xRef = ref MemoryMarshal.GetReference(px);
        ref float yRef = ref MemoryMarshal.GetReference(py);
        ref float zRef = ref MemoryMarshal.GetReference(pz);
        ref float resRef = ref MemoryMarshal.GetReference(results);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> ox = Vector512.Create(origin.X);
            Vector512<float> oy = Vector512.Create(origin.Y);
            Vector512<float> oz = Vector512.Create(origin.Z);
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> dx = Vector512.LoadUnsafe(ref xRef, (nuint)i) - ox;
                Vector512<float> dy = Vector512.LoadUnsafe(ref yRef, (nuint)i) - oy;
                Vector512<float> dz = Vector512.LoadUnsafe(ref zRef, (nuint)i) - oz;
                Vector512.StoreUnsafe((dx * dx) + (dy * dy) + (dz * dz), ref resRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            Vector256<float> ox = Vector256.Create(origin.X);
            Vector256<float> oy = Vector256.Create(origin.Y);
            Vector256<float> oz = Vector256.Create(origin.Z);
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> dx = Vector256.LoadUnsafe(ref xRef, (nuint)i) - ox;
                Vector256<float> dy = Vector256.LoadUnsafe(ref yRef, (nuint)i) - oy;
                Vector256<float> dz = Vector256.LoadUnsafe(ref zRef, (nuint)i) - oz;
                Vector256.StoreUnsafe((dx * dx) + (dy * dy) + (dz * dz), ref resRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            Vector128<float> ox = Vector128.Create(origin.X);
            Vector128<float> oy = Vector128.Create(origin.Y);
            Vector128<float> oz = Vector128.Create(origin.Z);
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> dx = Vector128.LoadUnsafe(ref xRef, (nuint)i) - ox;
                Vector128<float> dy = Vector128.LoadUnsafe(ref yRef, (nuint)i) - oy;
                Vector128<float> dz = Vector128.LoadUnsafe(ref zRef, (nuint)i) - oz;
                Vector128.StoreUnsafe((dx * dx) + (dy * dy) + (dz * dz), ref resRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float dx = Unsafe.Add(ref xRef, i) - origin.X;
            float dy = Unsafe.Add(ref yRef, i) - origin.Y;
            float dz = Unsafe.Add(ref zRef, i) - origin.Z;
            Unsafe.Add(ref resRef, i) = (dx * dx) + (dy * dy) + (dz * dz);
        }
    }

    /// <summary>Computes element-wise AoS 3D dot products <c>results[i] = Dot(a[i], b[i])</c>.</summary>
    public static void Dot(ReadOnlySpan<Vector3> a, ReadOnlySpan<Vector3> b, Span<float> results)
    {
        int count = a.Length;
        if (b.Length != count)
        {
            throw new ArgumentException("Span lengths must match.", nameof(b));
        }

        if (results.Length != count)
        {
            throw new ArgumentException("Results span length must match source.", nameof(results));
        }

        if (count == 0)
        {
            return;
        }

        ref Vector3 aRef = ref MemoryMarshal.GetReference(a);
        ref Vector3 bRef = ref MemoryMarshal.GetReference(b);
        ref float resRef = ref MemoryMarshal.GetReference(results);
        int i = 0;

        int unrolledLimit = count - 4;
        for (; i <= unrolledLimit; i += 4)
        {
            Unsafe.Add(ref resRef, i) = Vector3.Dot(Unsafe.Add(ref aRef, i), Unsafe.Add(ref bRef, i));
            Unsafe.Add(ref resRef, i + 1) = Vector3.Dot(Unsafe.Add(ref aRef, i + 1), Unsafe.Add(ref bRef, i + 1));
            Unsafe.Add(ref resRef, i + 2) = Vector3.Dot(Unsafe.Add(ref aRef, i + 2), Unsafe.Add(ref bRef, i + 2));
            Unsafe.Add(ref resRef, i + 3) = Vector3.Dot(Unsafe.Add(ref aRef, i + 3), Unsafe.Add(ref bRef, i + 3));
        }

        for (; i < count; i++)
        {
            Unsafe.Add(ref resRef, i) = Vector3.Dot(Unsafe.Add(ref aRef, i), Unsafe.Add(ref bRef, i));
        }
    }

    /// <summary>Computes element-wise SoA 3D dot products <c>results[i] = ax[i]*bx[i] + ay[i]*by[i] + az[i]*bz[i]</c>.</summary>
    public static void DotSoA(
        ReadOnlySpan<float> ax,
        ReadOnlySpan<float> ay,
        ReadOnlySpan<float> az,
        ReadOnlySpan<float> bx,
        ReadOnlySpan<float> by,
        ReadOnlySpan<float> bz,
        Span<float> results)
    {
        int count = ax.Length;
        if (ay.Length != count || az.Length != count ||
            bx.Length != count || by.Length != count || bz.Length != count ||
            results.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            return;
        }

        ref float axRef = ref MemoryMarshal.GetReference(ax);
        ref float ayRef = ref MemoryMarshal.GetReference(ay);
        ref float azRef = ref MemoryMarshal.GetReference(az);
        ref float bxRef = ref MemoryMarshal.GetReference(bx);
        ref float byRef = ref MemoryMarshal.GetReference(by);
        ref float bzRef = ref MemoryMarshal.GetReference(bz);
        ref float resRef = ref MemoryMarshal.GetReference(results);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> d =
                    (Vector512.LoadUnsafe(ref axRef, (nuint)i) * Vector512.LoadUnsafe(ref bxRef, (nuint)i)) +
                    (Vector512.LoadUnsafe(ref ayRef, (nuint)i) * Vector512.LoadUnsafe(ref byRef, (nuint)i)) +
                    (Vector512.LoadUnsafe(ref azRef, (nuint)i) * Vector512.LoadUnsafe(ref bzRef, (nuint)i));
                Vector512.StoreUnsafe(d, ref resRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> d =
                    (Vector256.LoadUnsafe(ref axRef, (nuint)i) * Vector256.LoadUnsafe(ref bxRef, (nuint)i)) +
                    (Vector256.LoadUnsafe(ref ayRef, (nuint)i) * Vector256.LoadUnsafe(ref byRef, (nuint)i)) +
                    (Vector256.LoadUnsafe(ref azRef, (nuint)i) * Vector256.LoadUnsafe(ref bzRef, (nuint)i));
                Vector256.StoreUnsafe(d, ref resRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> d =
                    (Vector128.LoadUnsafe(ref axRef, (nuint)i) * Vector128.LoadUnsafe(ref bxRef, (nuint)i)) +
                    (Vector128.LoadUnsafe(ref ayRef, (nuint)i) * Vector128.LoadUnsafe(ref byRef, (nuint)i)) +
                    (Vector128.LoadUnsafe(ref azRef, (nuint)i) * Vector128.LoadUnsafe(ref bzRef, (nuint)i));
                Vector128.StoreUnsafe(d, ref resRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            Unsafe.Add(ref resRef, i) =
                (Unsafe.Add(ref axRef, i) * Unsafe.Add(ref bxRef, i)) +
                (Unsafe.Add(ref ayRef, i) * Unsafe.Add(ref byRef, i)) +
                (Unsafe.Add(ref azRef, i) * Unsafe.Add(ref bzRef, i));
        }
    }

    /// <summary>
    /// Safely normalizes AoS vectors into <paramref name="dst"/>, writing <see cref="Vector3.Zero"/> for near-zero or non-finite inputs.
    /// </summary>
    public static void NormalizeSafe(ReadOnlySpan<Vector3> src, Span<Vector3> dst)
    {
        int count = src.Length;
        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        ref Vector3 srcRef = ref MemoryMarshal.GetReference(src);
        ref Vector3 dstRef = ref MemoryMarshal.GetReference(dst);
        for (int i = 0; i < count; i++)
        {
            Vector3 v = Unsafe.Add(ref srcRef, i);
            float lenSq = v.LengthSquared();
            Unsafe.Add(ref dstRef, i) = (lenSq > LengthSquaredEpsilon && float.IsFinite(lenSq))
                ? v / MathF.Sqrt(lenSq)
                : Vector3.Zero;
        }
    }

    /// <summary>
    /// Safely normalizes SoA vectors into <c>(dstX, dstY, dstZ)</c>, writing zero for near-zero inputs.
    /// </summary>
    public static void NormalizeSafeSoA(
        ReadOnlySpan<float> srcX,
        ReadOnlySpan<float> srcY,
        ReadOnlySpan<float> srcZ,
        Span<float> dstX,
        Span<float> dstY,
        Span<float> dstZ)
    {
        int count = srcX.Length;
        if (srcY.Length != count || srcZ.Length != count ||
            dstX.Length != count || dstY.Length != count || dstZ.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            return;
        }

        ref float sxRef = ref MemoryMarshal.GetReference(srcX);
        ref float syRef = ref MemoryMarshal.GetReference(srcY);
        ref float szRef = ref MemoryMarshal.GetReference(srcZ);
        ref float dxRef = ref MemoryMarshal.GetReference(dstX);
        ref float dyRef = ref MemoryMarshal.GetReference(dstY);
        ref float dzRef = ref MemoryMarshal.GetReference(dstZ);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> eps = Vector512.Create(LengthSquaredEpsilon);
            Vector512<float> one = Vector512<float>.One;
            Vector512<float> zero = Vector512<float>.Zero;
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> x = Vector512.LoadUnsafe(ref sxRef, (nuint)i);
                Vector512<float> y = Vector512.LoadUnsafe(ref syRef, (nuint)i);
                Vector512<float> z = Vector512.LoadUnsafe(ref szRef, (nuint)i);
                Vector512<float> lenSq = (x * x) + (y * y) + (z * z);
                Vector512<float> valid = Vector512.GreaterThan(lenSq, eps);
                Vector512<float> safeLenSq = Vector512.ConditionalSelect(valid, lenSq, one);
                Vector512<float> invLen = Vector512.ConditionalSelect(valid, one / Vector512.Sqrt(safeLenSq), zero);
                Vector512.StoreUnsafe(x * invLen, ref dxRef, (nuint)i);
                Vector512.StoreUnsafe(y * invLen, ref dyRef, (nuint)i);
                Vector512.StoreUnsafe(z * invLen, ref dzRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            Vector256<float> eps = Vector256.Create(LengthSquaredEpsilon);
            Vector256<float> one = Vector256<float>.One;
            Vector256<float> zero = Vector256<float>.Zero;
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> x = Vector256.LoadUnsafe(ref sxRef, (nuint)i);
                Vector256<float> y = Vector256.LoadUnsafe(ref syRef, (nuint)i);
                Vector256<float> z = Vector256.LoadUnsafe(ref szRef, (nuint)i);
                Vector256<float> lenSq = (x * x) + (y * y) + (z * z);
                Vector256<float> valid = Vector256.GreaterThan(lenSq, eps);
                Vector256<float> safeLenSq = Vector256.ConditionalSelect(valid, lenSq, one);
                Vector256<float> invLen = Vector256.ConditionalSelect(valid, one / Vector256.Sqrt(safeLenSq), zero);
                Vector256.StoreUnsafe(x * invLen, ref dxRef, (nuint)i);
                Vector256.StoreUnsafe(y * invLen, ref dyRef, (nuint)i);
                Vector256.StoreUnsafe(z * invLen, ref dzRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            Vector128<float> eps = Vector128.Create(LengthSquaredEpsilon);
            Vector128<float> one = Vector128<float>.One;
            Vector128<float> zero = Vector128<float>.Zero;
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> x = Vector128.LoadUnsafe(ref sxRef, (nuint)i);
                Vector128<float> y = Vector128.LoadUnsafe(ref syRef, (nuint)i);
                Vector128<float> z = Vector128.LoadUnsafe(ref szRef, (nuint)i);
                Vector128<float> lenSq = (x * x) + (y * y) + (z * z);
                Vector128<float> valid = Vector128.GreaterThan(lenSq, eps);
                Vector128<float> safeLenSq = Vector128.ConditionalSelect(valid, lenSq, one);
                Vector128<float> invLen = Vector128.ConditionalSelect(valid, one / Vector128.Sqrt(safeLenSq), zero);
                Vector128.StoreUnsafe(x * invLen, ref dxRef, (nuint)i);
                Vector128.StoreUnsafe(y * invLen, ref dyRef, (nuint)i);
                Vector128.StoreUnsafe(z * invLen, ref dzRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float x = Unsafe.Add(ref sxRef, i);
            float y = Unsafe.Add(ref syRef, i);
            float z = Unsafe.Add(ref szRef, i);
            float lenSq = (x * x) + (y * y) + (z * z);
            if (lenSq > LengthSquaredEpsilon && float.IsFinite(lenSq))
            {
                float invLen = 1f / MathF.Sqrt(lenSq);
                Unsafe.Add(ref dxRef, i) = x * invLen;
                Unsafe.Add(ref dyRef, i) = y * invLen;
                Unsafe.Add(ref dzRef, i) = z * invLen;
            }
            else
            {
                Unsafe.Add(ref dxRef, i) = 0f;
                Unsafe.Add(ref dyRef, i) = 0f;
                Unsafe.Add(ref dzRef, i) = 0f;
            }
        }
    }

    /// <summary>Linearly interpolates AoS vectors: <c>dst[i] = a[i] + (b[i] - a[i]) * t</c>.</summary>
    public static void Lerp(ReadOnlySpan<Vector3> a, ReadOnlySpan<Vector3> b, float t, Span<Vector3> dst)
    {
        if (b.Length != a.Length)
        {
            throw new ArgumentException("Span lengths must match.", nameof(b));
        }

        if (dst.Length != a.Length)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (a.IsEmpty)
        {
            return;
        }

        Lerp(
            MemoryMarshal.Cast<Vector3, float>(a),
            MemoryMarshal.Cast<Vector3, float>(b),
            t,
            MemoryMarshal.Cast<Vector3, float>(dst));
    }

    /// <summary>Linearly interpolates single-precision float spans: <c>dst[i] = a[i] + (b[i] - a[i]) * t</c>.</summary>
    public static void Lerp(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float t, Span<float> dst)
    {
        int count = a.Length;
        if (b.Length != count)
        {
            throw new ArgumentException("Span lengths must match.", nameof(b));
        }

        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        ref float aRef = ref MemoryMarshal.GetReference(a);
        ref float bRef = ref MemoryMarshal.GetReference(b);
        ref float dstRef = ref MemoryMarshal.GetReference(dst);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> vt = Vector512.Create(t);
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> va = Vector512.LoadUnsafe(ref aRef, (nuint)i);
                Vector512<float> vb = Vector512.LoadUnsafe(ref bRef, (nuint)i);
                Vector512.StoreUnsafe(va + ((vb - va) * vt), ref dstRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            Vector256<float> vt = Vector256.Create(t);
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> va = Vector256.LoadUnsafe(ref aRef, (nuint)i);
                Vector256<float> vb = Vector256.LoadUnsafe(ref bRef, (nuint)i);
                Vector256.StoreUnsafe(va + ((vb - va) * vt), ref dstRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            Vector128<float> vt = Vector128.Create(t);
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> va = Vector128.LoadUnsafe(ref aRef, (nuint)i);
                Vector128<float> vb = Vector128.LoadUnsafe(ref bRef, (nuint)i);
                Vector128.StoreUnsafe(va + ((vb - va) * vt), ref dstRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float va = Unsafe.Add(ref aRef, i);
            float vb = Unsafe.Add(ref bRef, i);
            Unsafe.Add(ref dstRef, i) = va + ((vb - va) * t);
        }
    }

    /// <summary>
    /// Transforms AoS 3D points by row-vector affine <paramref name="matrix"/> (<c>dst[i] = Vector3.Transform(src[i], matrix)</c>).
    /// </summary>
    public static void TransformPoints(ReadOnlySpan<Vector3> src, in Matrix4x4 matrix, Span<Vector3> dst)
    {
        int count = src.Length;
        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        Vector3 row1 = new(matrix.M11, matrix.M12, matrix.M13);
        Vector3 row2 = new(matrix.M21, matrix.M22, matrix.M23);
        Vector3 row3 = new(matrix.M31, matrix.M32, matrix.M33);
        Vector3 row4 = new(matrix.M41, matrix.M42, matrix.M43);

        ref Vector3 srcRef = ref MemoryMarshal.GetReference(src);
        ref Vector3 dstRef = ref MemoryMarshal.GetReference(dst);
        int i = 0;

        int unrolledLimit = count - 4;
        for (; i <= unrolledLimit; i += 4)
        {
            Vector3 p0 = Unsafe.Add(ref srcRef, i);
            Vector3 p1 = Unsafe.Add(ref srcRef, i + 1);
            Vector3 p2 = Unsafe.Add(ref srcRef, i + 2);
            Vector3 p3 = Unsafe.Add(ref srcRef, i + 3);

            Unsafe.Add(ref dstRef, i) = (row1 * p0.X) + (row2 * p0.Y) + (row3 * p0.Z) + row4;
            Unsafe.Add(ref dstRef, i + 1) = (row1 * p1.X) + (row2 * p1.Y) + (row3 * p1.Z) + row4;
            Unsafe.Add(ref dstRef, i + 2) = (row1 * p2.X) + (row2 * p2.Y) + (row3 * p2.Z) + row4;
            Unsafe.Add(ref dstRef, i + 3) = (row1 * p3.X) + (row2 * p3.Y) + (row3 * p3.Z) + row4;
        }

        for (; i < count; i++)
        {
            Vector3 p = Unsafe.Add(ref srcRef, i);
            Unsafe.Add(ref dstRef, i) = (row1 * p.X) + (row2 * p.Y) + (row3 * p.Z) + row4;
        }
    }

    /// <summary>
    /// Transforms SoA 3D points by row-vector affine <paramref name="matrix"/> across X, Y, and Z channels.
    /// </summary>
    public static void TransformPointsSoA(
        ReadOnlySpan<float> srcX,
        ReadOnlySpan<float> srcY,
        ReadOnlySpan<float> srcZ,
        in Matrix4x4 matrix,
        Span<float> dstX,
        Span<float> dstY,
        Span<float> dstZ)
    {
        int count = srcX.Length;
        if (srcY.Length != count || srcZ.Length != count ||
            dstX.Length != count || dstY.Length != count || dstZ.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            return;
        }

        ref float sxRef = ref MemoryMarshal.GetReference(srcX);
        ref float syRef = ref MemoryMarshal.GetReference(srcY);
        ref float szRef = ref MemoryMarshal.GetReference(srcZ);
        ref float dxRef = ref MemoryMarshal.GetReference(dstX);
        ref float dyRef = ref MemoryMarshal.GetReference(dstY);
        ref float dzRef = ref MemoryMarshal.GetReference(dstZ);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> m11 = Vector512.Create(matrix.M11);
            Vector512<float> m12 = Vector512.Create(matrix.M12);
            Vector512<float> m13 = Vector512.Create(matrix.M13);
            Vector512<float> m21 = Vector512.Create(matrix.M21);
            Vector512<float> m22 = Vector512.Create(matrix.M22);
            Vector512<float> m23 = Vector512.Create(matrix.M23);
            Vector512<float> m31 = Vector512.Create(matrix.M31);
            Vector512<float> m32 = Vector512.Create(matrix.M32);
            Vector512<float> m33 = Vector512.Create(matrix.M33);
            Vector512<float> m41 = Vector512.Create(matrix.M41);
            Vector512<float> m42 = Vector512.Create(matrix.M42);
            Vector512<float> m43 = Vector512.Create(matrix.M43);

            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> x = Vector512.LoadUnsafe(ref sxRef, (nuint)i);
                Vector512<float> y = Vector512.LoadUnsafe(ref syRef, (nuint)i);
                Vector512<float> z = Vector512.LoadUnsafe(ref szRef, (nuint)i);

                Vector512.StoreUnsafe((x * m11) + (y * m21) + (z * m31) + m41, ref dxRef, (nuint)i);
                Vector512.StoreUnsafe((x * m12) + (y * m22) + (z * m32) + m42, ref dyRef, (nuint)i);
                Vector512.StoreUnsafe((x * m13) + (y * m23) + (z * m33) + m43, ref dzRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
        {
            Vector256<float> m11 = Vector256.Create(matrix.M11);
            Vector256<float> m12 = Vector256.Create(matrix.M12);
            Vector256<float> m13 = Vector256.Create(matrix.M13);
            Vector256<float> m21 = Vector256.Create(matrix.M21);
            Vector256<float> m22 = Vector256.Create(matrix.M22);
            Vector256<float> m23 = Vector256.Create(matrix.M23);
            Vector256<float> m31 = Vector256.Create(matrix.M31);
            Vector256<float> m32 = Vector256.Create(matrix.M32);
            Vector256<float> m33 = Vector256.Create(matrix.M33);
            Vector256<float> m41 = Vector256.Create(matrix.M41);
            Vector256<float> m42 = Vector256.Create(matrix.M42);
            Vector256<float> m43 = Vector256.Create(matrix.M43);

            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> x = Vector256.LoadUnsafe(ref sxRef, (nuint)i);
                Vector256<float> y = Vector256.LoadUnsafe(ref syRef, (nuint)i);
                Vector256<float> z = Vector256.LoadUnsafe(ref szRef, (nuint)i);

                Vector256.StoreUnsafe((x * m11) + (y * m21) + (z * m31) + m41, ref dxRef, (nuint)i);
                Vector256.StoreUnsafe((x * m12) + (y * m22) + (z * m32) + m42, ref dyRef, (nuint)i);
                Vector256.StoreUnsafe((x * m13) + (y * m23) + (z * m33) + m43, ref dzRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
        {
            Vector128<float> m11 = Vector128.Create(matrix.M11);
            Vector128<float> m12 = Vector128.Create(matrix.M12);
            Vector128<float> m13 = Vector128.Create(matrix.M13);
            Vector128<float> m21 = Vector128.Create(matrix.M21);
            Vector128<float> m22 = Vector128.Create(matrix.M22);
            Vector128<float> m23 = Vector128.Create(matrix.M23);
            Vector128<float> m31 = Vector128.Create(matrix.M31);
            Vector128<float> m32 = Vector128.Create(matrix.M32);
            Vector128<float> m33 = Vector128.Create(matrix.M33);
            Vector128<float> m41 = Vector128.Create(matrix.M41);
            Vector128<float> m42 = Vector128.Create(matrix.M42);
            Vector128<float> m43 = Vector128.Create(matrix.M43);

            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> x = Vector128.LoadUnsafe(ref sxRef, (nuint)i);
                Vector128<float> y = Vector128.LoadUnsafe(ref syRef, (nuint)i);
                Vector128<float> z = Vector128.LoadUnsafe(ref szRef, (nuint)i);

                Vector128.StoreUnsafe((x * m11) + (y * m21) + (z * m31) + m41, ref dxRef, (nuint)i);
                Vector128.StoreUnsafe((x * m12) + (y * m22) + (z * m32) + m42, ref dyRef, (nuint)i);
                Vector128.StoreUnsafe((x * m13) + (y * m23) + (z * m33) + m43, ref dzRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float x = Unsafe.Add(ref sxRef, i);
            float y = Unsafe.Add(ref syRef, i);
            float z = Unsafe.Add(ref szRef, i);
            Unsafe.Add(ref dxRef, i) = (x * matrix.M11) + (y * matrix.M21) + (z * matrix.M31) + matrix.M41;
            Unsafe.Add(ref dyRef, i) = (x * matrix.M12) + (y * matrix.M22) + (z * matrix.M32) + matrix.M42;
            Unsafe.Add(ref dzRef, i) = (x * matrix.M13) + (y * matrix.M23) + (z * matrix.M33) + matrix.M43;
        }
    }

    /// <summary>
    /// Performs shortest-path normalized linear interpolation (NLERP) between quaternion spans <paramref name="a"/> and <paramref name="b"/>.
    /// Automatically flips the hemisphere of <paramref name="b"/> when <c>Dot(a, b) &lt; 0</c> and normalizes each result.
    /// </summary>
    public static void NlerpQuaternions(
        ReadOnlySpan<Quaternion> a,
        ReadOnlySpan<Quaternion> b,
        float t,
        Span<Quaternion> dst)
    {
        int count = a.Length;
        if (b.Length != count)
        {
            throw new ArgumentException("Span lengths must match.", nameof(b));
        }

        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        ref Quaternion aRef = ref MemoryMarshal.GetReference(a);
        ref Quaternion bRef = ref MemoryMarshal.GetReference(b);
        ref Quaternion dstRef = ref MemoryMarshal.GetReference(dst);
        Vector128<float> vt = Vector128.Create(t);

        for (int i = 0; i < count; i++)
        {
            Vector128<float> qa = Unsafe.As<Quaternion, Vector128<float>>(ref Unsafe.Add(ref aRef, i));
            Vector128<float> qb = Unsafe.As<Quaternion, Vector128<float>>(ref Unsafe.Add(ref bRef, i));

            float dot = Vector128.Dot(qa, qb);
            if (dot < 0f)
            {
                qb = -qb;
            }

            Vector128<float> blended = qa + ((qb - qa) * vt);
            float lenSq = Vector128.Dot(blended, blended);
            if (lenSq > LengthSquaredEpsilon && float.IsFinite(lenSq))
            {
                blended /= MathF.Sqrt(lenSq);
                Unsafe.Add(ref dstRef, i) = Unsafe.As<Vector128<float>, Quaternion>(ref blended);
            }
            else
            {
                Unsafe.Add(ref dstRef, i) = Quaternion.Identity;
            }
        }
    }

    /// <summary>
    /// Tests each AABB <c>[mins[i], maxs[i]]</c> for overlap with <c>[queryMin, queryMax]</c>,
    /// writing <c>1</c> for overlap and <c>0</c> for disjoint into <paramref name="hitFlags"/>.
    /// </summary>
    public static void IntersectAabb(
        ReadOnlySpan<Vector3> mins,
        ReadOnlySpan<Vector3> maxs,
        Vector3 queryMin,
        Vector3 queryMax,
        Span<byte> hitFlags)
    {
        int count = mins.Length;
        if (maxs.Length != count)
        {
            throw new ArgumentException("Span lengths must match.", nameof(maxs));
        }

        if (hitFlags.Length != count)
        {
            throw new ArgumentException("Hit flags span length must match source.", nameof(hitFlags));
        }

        if (count == 0)
        {
            return;
        }

        ref Vector3 minRef = ref MemoryMarshal.GetReference(mins);
        ref Vector3 maxRef = ref MemoryMarshal.GetReference(maxs);
        ref byte hitRef = ref MemoryMarshal.GetReference(hitFlags);

        for (int i = 0; i < count; i++)
        {
            Vector3 bMin = Unsafe.Add(ref minRef, i);
            Vector3 bMax = Unsafe.Add(ref maxRef, i);
            bool overlaps =
                bMin.X <= queryMax.X && bMax.X >= queryMin.X &&
                bMin.Y <= queryMax.Y && bMax.Y >= queryMin.Y &&
                bMin.Z <= queryMax.Z && bMax.Z >= queryMin.Z;
            Unsafe.Add(ref hitRef, i) = overlaps ? (byte)1 : (byte)0;
        }
    }

    /// <summary>
    /// Uniformly quantizes single-precision floats in <c>[min, max]</c> to unsigned integers of <paramref name="bits"/> precision (<c>1..32</c>).
    /// </summary>
    public static void QuantizeFloats(
        ReadOnlySpan<float> src,
        float min,
        float max,
        int bits,
        Span<uint> dst)
    {
        if (bits is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(bits), "Bit depth must be in [1, 32].");
        }

        int count = src.Length;
        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        uint maxQuant = bits == 32 ? uint.MaxValue : (1u << bits) - 1u;
        float range = max - min;
        if (range <= 0f || !float.IsFinite(range))
        {
            dst.Clear();
            return;
        }

        ref float srcRef = ref MemoryMarshal.GetReference(src);
        ref uint dstRef = ref MemoryMarshal.GetReference(dst);
        int i = 0;

        // 1..24 bits fit exactly in IEEE-754 float significand for SIMD conversion.
        if (bits <= 24)
        {
            float maxQuantF = maxQuant;
            float scale = maxQuantF / range;

            if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
            {
                Vector512<float> vMin = Vector512.Create(min);
                Vector512<float> vScale = Vector512.Create(scale);
                Vector512<float> vZero = Vector512<float>.Zero;
                Vector512<float> vMaxQ = Vector512.Create(maxQuantF);
                Vector512<float> vHalf = Vector512.Create(0.5f);
                int limit = count - Vector512<float>.Count;
                for (; i <= limit; i += Vector512<float>.Count)
                {
                    Vector512<float> v = (Vector512.LoadUnsafe(ref srcRef, (nuint)i) - vMin) * vScale;
                    v = Vector512.Min(Vector512.Max(v, vZero), vMaxQ);
                    Vector512<uint> q = Vector512.ConvertToUInt32(v + vHalf);
                    Vector512.StoreUnsafe(q, ref dstRef, (nuint)i);
                }
            }

            if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<float>.Count)
            {
                Vector256<float> vMin = Vector256.Create(min);
                Vector256<float> vScale = Vector256.Create(scale);
                Vector256<float> vZero = Vector256<float>.Zero;
                Vector256<float> vMaxQ = Vector256.Create(maxQuantF);
                Vector256<float> vHalf = Vector256.Create(0.5f);
                int limit = count - Vector256<float>.Count;
                for (; i <= limit; i += Vector256<float>.Count)
                {
                    Vector256<float> v = (Vector256.LoadUnsafe(ref srcRef, (nuint)i) - vMin) * vScale;
                    v = Vector256.Min(Vector256.Max(v, vZero), vMaxQ);
                    Vector256<uint> q = Vector256.ConvertToUInt32(v + vHalf);
                    Vector256.StoreUnsafe(q, ref dstRef, (nuint)i);
                }
            }

            if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<float>.Count)
            {
                Vector128<float> vMin = Vector128.Create(min);
                Vector128<float> vScale = Vector128.Create(scale);
                Vector128<float> vZero = Vector128<float>.Zero;
                Vector128<float> vMaxQ = Vector128.Create(maxQuantF);
                Vector128<float> vHalf = Vector128.Create(0.5f);
                int limit = count - Vector128<float>.Count;
                for (; i <= limit; i += Vector128<float>.Count)
                {
                    Vector128<float> v = (Vector128.LoadUnsafe(ref srcRef, (nuint)i) - vMin) * vScale;
                    v = Vector128.Min(Vector128.Max(v, vZero), vMaxQ);
                    Vector128<uint> q = Vector128.ConvertToUInt32(v + vHalf);
                    Vector128.StoreUnsafe(q, ref dstRef, (nuint)i);
                }
            }

            for (; i < count; i++)
            {
                float scaled = (Unsafe.Add(ref srcRef, i) - min) * scale;
                float clamped = System.Math.Clamp(scaled, 0f, maxQuantF);
                Unsafe.Add(ref dstRef, i) = (uint)(clamped + 0.5f);
            }
        }
        else
        {
            double maxQuantD = maxQuant;
            double scaleD = maxQuantD / ((double)max - min);
            for (; i < count; i++)
            {
                double scaled = (Unsafe.Add(ref srcRef, i) - (double)min) * scaleD;
                double clamped = System.Math.Clamp(scaled, 0.0, maxQuantD);
                Unsafe.Add(ref dstRef, i) = (uint)(clamped + 0.5);
            }
        }
    }

    /// <summary>
    /// Uniformly dequantizes unsigned integers of <paramref name="bits"/> precision (<c>1..32</c>) back into <c>[min, max]</c>.
    /// </summary>
    public static void DequantizeFloats(
        ReadOnlySpan<uint> src,
        float min,
        float max,
        int bits,
        Span<float> dst)
    {
        if (bits is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(bits), "Bit depth must be in [1, 32].");
        }

        int count = src.Length;
        if (dst.Length != count)
        {
            throw new ArgumentException("Destination span length must match source.", nameof(dst));
        }

        if (count == 0)
        {
            return;
        }

        uint maxQuant = bits == 32 ? uint.MaxValue : (1u << bits) - 1u;
        float invScale = (max - min) / maxQuant;

        ref uint srcRef = ref MemoryMarshal.GetReference(src);
        ref float dstRef = ref MemoryMarshal.GetReference(dst);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<uint>.Count)
        {
            Vector512<float> vMin = Vector512.Create(min);
            Vector512<float> vInvScale = Vector512.Create(invScale);
            int limit = count - Vector512<uint>.Count;
            for (; i <= limit; i += Vector512<uint>.Count)
            {
                Vector512<float> f = Vector512.ConvertToSingle(Vector512.LoadUnsafe(ref srcRef, (nuint)i));
                Vector512.StoreUnsafe(vMin + (f * vInvScale), ref dstRef, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && (count - i) >= Vector256<uint>.Count)
        {
            Vector256<float> vMin = Vector256.Create(min);
            Vector256<float> vInvScale = Vector256.Create(invScale);
            int limit = count - Vector256<uint>.Count;
            for (; i <= limit; i += Vector256<uint>.Count)
            {
                Vector256<float> f = Vector256.ConvertToSingle(Vector256.LoadUnsafe(ref srcRef, (nuint)i));
                Vector256.StoreUnsafe(vMin + (f * vInvScale), ref dstRef, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && (count - i) >= Vector128<uint>.Count)
        {
            Vector128<float> vMin = Vector128.Create(min);
            Vector128<float> vInvScale = Vector128.Create(invScale);
            int limit = count - Vector128<uint>.Count;
            for (; i <= limit; i += Vector128<uint>.Count)
            {
                Vector128<float> f = Vector128.ConvertToSingle(Vector128.LoadUnsafe(ref srcRef, (nuint)i));
                Vector128.StoreUnsafe(vMin + (f * vInvScale), ref dstRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            Unsafe.Add(ref dstRef, i) = min + (Unsafe.Add(ref srcRef, i) * invScale);
        }
    }

    /// <summary>
    /// Computes the axis-aligned minimum and maximum bounds of AoS <paramref name="points"/>.
    /// Outputs <c>(float.MaxValue)</c> and <c>(float.MinValue)</c> when <paramref name="points"/> is empty.
    /// </summary>
    public static void ComputeBounds(ReadOnlySpan<Vector3> points, out Vector3 min, out Vector3 max)
    {
        int count = points.Length;
        if (count == 0)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            return;
        }

        ref Vector3 ptr = ref MemoryMarshal.GetReference(points);
        Vector3 min0 = ptr;
        Vector3 max0 = ptr;
        int i = 1;

        if (count >= 4)
        {
            Vector3 min1 = Unsafe.Add(ref ptr, 1);
            Vector3 max1 = min1;
            Vector3 min2 = Unsafe.Add(ref ptr, 2);
            Vector3 max2 = min2;
            Vector3 min3 = Unsafe.Add(ref ptr, 3);
            Vector3 max3 = min3;
            i = 4;

            int limit = count - 4;
            for (; i <= limit; i += 4)
            {
                Vector3 p0 = Unsafe.Add(ref ptr, i);
                Vector3 p1 = Unsafe.Add(ref ptr, i + 1);
                Vector3 p2 = Unsafe.Add(ref ptr, i + 2);
                Vector3 p3 = Unsafe.Add(ref ptr, i + 3);

                min0 = Vector3.Min(min0, p0);
                max0 = Vector3.Max(max0, p0);
                min1 = Vector3.Min(min1, p1);
                max1 = Vector3.Max(max1, p1);
                min2 = Vector3.Min(min2, p2);
                max2 = Vector3.Max(max2, p2);
                min3 = Vector3.Min(min3, p3);
                max3 = Vector3.Max(max3, p3);
            }

            min0 = Vector3.Min(Vector3.Min(min0, min1), Vector3.Min(min2, min3));
            max0 = Vector3.Max(Vector3.Max(max0, max1), Vector3.Max(max2, max3));
        }

        for (; i < count; i++)
        {
            Vector3 p = Unsafe.Add(ref ptr, i);
            min0 = Vector3.Min(min0, p);
            max0 = Vector3.Max(max0, p);
        }

        min = min0;
        max = max0;
    }

    /// <summary>
    /// Computes the axis-aligned minimum and maximum bounds of SoA points <c>(px, py, pz)</c>.
    /// Outputs <c>(float.MaxValue)</c> and <c>(float.MinValue)</c> when the spans are empty.
    /// </summary>
    public static void ComputeBoundsSoA(
        ReadOnlySpan<float> px,
        ReadOnlySpan<float> py,
        ReadOnlySpan<float> pz,
        out Vector3 min,
        out Vector3 max)
    {
        int count = px.Length;
        if (py.Length != count || pz.Length != count)
        {
            throw new ArgumentException("All SoA span lengths must match.");
        }

        if (count == 0)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            return;
        }

        ComputeMinMaxScalarChannel(px, out float minX, out float maxX);
        ComputeMinMaxScalarChannel(py, out float minY, out float maxY);
        ComputeMinMaxScalarChannel(pz, out float minZ, out float maxZ);

        min = new Vector3(minX, minY, minZ);
        max = new Vector3(maxX, maxY, maxZ);
    }

    private static void ComputeMinMaxScalarChannel(ReadOnlySpan<float> values, out float minVal, out float maxVal)
    {
        int count = values.Length;
        ref float ptr = ref MemoryMarshal.GetReference(values);
        float sMin = float.MaxValue;
        float sMax = float.MinValue;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && count >= Vector512<float>.Count)
        {
            Vector512<float> vMin = Vector512.LoadUnsafe(ref ptr, 0);
            Vector512<float> vMax = vMin;
            i = Vector512<float>.Count;
            int limit = count - Vector512<float>.Count;
            for (; i <= limit; i += Vector512<float>.Count)
            {
                Vector512<float> v = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                vMin = Vector512.Min(vMin, v);
                vMax = Vector512.Max(vMax, v);
            }

            Vector256<float> m256Min = Vector256.Min(vMin.GetLower(), vMin.GetUpper());
            Vector256<float> m256Max = Vector256.Max(vMax.GetLower(), vMax.GetUpper());
            Vector128<float> m128Min = Vector128.Min(m256Min.GetLower(), m256Min.GetUpper());
            Vector128<float> m128Max = Vector128.Max(m256Max.GetLower(), m256Max.GetUpper());
            sMin = ReduceMin128(m128Min);
            sMax = ReduceMax128(m128Max);
        }
        else if (Vector256.IsHardwareAccelerated && count >= Vector256<float>.Count)
        {
            Vector256<float> vMin = Vector256.LoadUnsafe(ref ptr, 0);
            Vector256<float> vMax = vMin;
            i = Vector256<float>.Count;
            int limit = count - Vector256<float>.Count;
            for (; i <= limit; i += Vector256<float>.Count)
            {
                Vector256<float> v = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                vMin = Vector256.Min(vMin, v);
                vMax = Vector256.Max(vMax, v);
            }

            Vector128<float> m128Min = Vector128.Min(vMin.GetLower(), vMin.GetUpper());
            Vector128<float> m128Max = Vector128.Max(vMax.GetLower(), vMax.GetUpper());
            sMin = ReduceMin128(m128Min);
            sMax = ReduceMax128(m128Max);
        }
        else if (Vector128.IsHardwareAccelerated && count >= Vector128<float>.Count)
        {
            Vector128<float> vMin = Vector128.LoadUnsafe(ref ptr, 0);
            Vector128<float> vMax = vMin;
            i = Vector128<float>.Count;
            int limit = count - Vector128<float>.Count;
            for (; i <= limit; i += Vector128<float>.Count)
            {
                Vector128<float> v = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                vMin = Vector128.Min(vMin, v);
                vMax = Vector128.Max(vMax, v);
            }

            sMin = ReduceMin128(vMin);
            sMax = ReduceMax128(vMax);
        }

        for (; i < count; i++)
        {
            float v = Unsafe.Add(ref ptr, i);
            if (v < sMin)
            {
                sMin = v;
            }

            if (v > sMax)
            {
                sMax = v;
            }
        }

        minVal = sMin;
        maxVal = sMax;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ReduceMin128(Vector128<float> v)
    {
        float a = MathF.Min(v.GetElement(0), v.GetElement(1));
        float b = MathF.Min(v.GetElement(2), v.GetElement(3));
        return MathF.Min(a, b);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ReduceMax128(Vector128<float> v)
    {
        float a = MathF.Max(v.GetElement(0), v.GetElement(1));
        float b = MathF.Max(v.GetElement(2), v.GetElement(3));
        return MathF.Max(a, b);
    }
}
