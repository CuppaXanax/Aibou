namespace Aibou.Shaders;

/// <summary>
/// Provides atomic read-modify-write operations on shader memory.
/// </summary>
/// <remarks>
/// <para>
/// Pass the destination by reference, typically an element of a <see cref="GpuRwStructuredBuffer{T}"/>:
/// <c>GpuInterlocked.Add(ref Counters[0], 1u, out uint previous)</c>. Each method is translated to the corresponding HLSL
/// <c>InterlockedXxx</c> intrinsic and WGSL <c>atomicXxx</c> built-in function.
/// </para>
/// <para>
/// The <see cref="ulong"/> overloads require HLSL shader model 6.6 and are not available in WGSL; the generator raises the
/// module's minimum shader model to <c>6_6</c> and reports <c>AIBOU010</c> if such a call is reachable from WGSL code.
/// </para>
/// <para>
/// The CPU implementations are thread-safe and use <see cref="System.Threading.Interlocked"/>.
/// </para>
/// </remarks>
public static class GpuInterlocked
{
    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value)</c> and WGSL <c>atomicAdd(&amp;destination, value)</c>.</remarks>
    public static void Add(ref uint destination, uint value) => Add(ref destination, value, out _);

    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value, original)</c> and WGSL <c>original = atomicAdd(&amp;destination, value)</c>.</remarks>
    public static void Add(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, unchecked(current + value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value)</c> and WGSL <c>atomicMin(&amp;destination, value)</c>.</remarks>
    public static void Min(ref uint destination, uint value) => Min(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value, original)</c> and WGSL <c>original = atomicMin(&amp;destination, value)</c>.</remarks>
    public static void Min(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, Math.Min(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value)</c> and WGSL <c>atomicMax(&amp;destination, value)</c>.</remarks>
    public static void Max(ref uint destination, uint value) => Max(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value, original)</c> and WGSL <c>original = atomicMax(&amp;destination, value)</c>.</remarks>
    public static void Max(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, Math.Max(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value)</c> and WGSL <c>atomicAnd(&amp;destination, value)</c>.</remarks>
    public static void And(ref uint destination, uint value) => And(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value, original)</c> and WGSL <c>original = atomicAnd(&amp;destination, value)</c>.</remarks>
    public static void And(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, current & value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value)</c> and WGSL <c>atomicOr(&amp;destination, value)</c>.</remarks>
    public static void Or(ref uint destination, uint value) => Or(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value, original)</c> and WGSL <c>original = atomicOr(&amp;destination, value)</c>.</remarks>
    public static void Or(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, current | value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value)</c> and WGSL <c>atomicXor(&amp;destination, value)</c>.</remarks>
    public static void Xor(ref uint destination, uint value) => Xor(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value, original)</c> and WGSL <c>original = atomicXor(&amp;destination, value)</c>.</remarks>
    public static void Xor(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, current ^ value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically replaces <paramref name="destination"/> with <paramref name="value"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedExchange(destination, value, original)</c> and WGSL <c>original = atomicExchange(&amp;destination, value)</c>.</remarks>
    public static void Exchange(ref uint destination, uint value, out uint original)
    {
        uint current = Volatile.Read(ref destination);
        while (true)
        {
            uint observed = Interlocked.CompareExchange(ref destination, value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value)</c> and WGSL <c>atomicAdd(&amp;destination, value)</c>.</remarks>
    public static void Add(ref int destination, int value) => Add(ref destination, value, out _);

    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value, original)</c> and WGSL <c>original = atomicAdd(&amp;destination, value)</c>.</remarks>
    public static void Add(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, unchecked(current + value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value)</c> and WGSL <c>atomicMin(&amp;destination, value)</c>.</remarks>
    public static void Min(ref int destination, int value) => Min(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value, original)</c> and WGSL <c>original = atomicMin(&amp;destination, value)</c>.</remarks>
    public static void Min(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, Math.Min(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value)</c> and WGSL <c>atomicMax(&amp;destination, value)</c>.</remarks>
    public static void Max(ref int destination, int value) => Max(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value, original)</c> and WGSL <c>original = atomicMax(&amp;destination, value)</c>.</remarks>
    public static void Max(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, Math.Max(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value)</c> and WGSL <c>atomicAnd(&amp;destination, value)</c>.</remarks>
    public static void And(ref int destination, int value) => And(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value, original)</c> and WGSL <c>original = atomicAnd(&amp;destination, value)</c>.</remarks>
    public static void And(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, current & value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value)</c> and WGSL <c>atomicOr(&amp;destination, value)</c>.</remarks>
    public static void Or(ref int destination, int value) => Or(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value, original)</c> and WGSL <c>original = atomicOr(&amp;destination, value)</c>.</remarks>
    public static void Or(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, current | value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value)</c> and WGSL <c>atomicXor(&amp;destination, value)</c>.</remarks>
    public static void Xor(ref int destination, int value) => Xor(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value, original)</c> and WGSL <c>original = atomicXor(&amp;destination, value)</c>.</remarks>
    public static void Xor(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, current ^ value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically replaces <paramref name="destination"/> with <paramref name="value"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedExchange(destination, value, original)</c> and WGSL <c>original = atomicExchange(&amp;destination, value)</c>.</remarks>
    public static void Exchange(ref int destination, int value, out int original)
    {
        int current = Volatile.Read(ref destination);
        while (true)
        {
            int observed = Interlocked.CompareExchange(ref destination, value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void Add(ref ulong destination, ulong value) => Add(ref destination, value, out _);

    /// <summary>
    /// Atomically adds <paramref name="value"/> to <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAdd(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Add(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, unchecked(current + value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void Min(ref ulong destination, ulong value) => Min(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the minimum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMin(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Min(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, Math.Min(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void Max(ref ulong destination, ulong value) => Max(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the maximum of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedMax(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Max(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, Math.Max(current, value), current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void And(ref ulong destination, ulong value) => And(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise AND of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedAnd(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void And(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, current & value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void Or(ref ulong destination, ulong value) => Or(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedOr(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Or(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, current | value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value)</c> and no WGSL equivalent.</remarks>
    public static void Xor(ref ulong destination, ulong value) => Xor(ref destination, value, out _);

    /// <summary>
    /// Atomically stores the bitwise exclusive OR of <paramref name="value"/> and <paramref name="destination"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedXor(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Xor(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, current ^ value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically replaces <paramref name="destination"/> with <paramref name="value"/> and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="value">The operand.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedExchange(destination, value, original)</c> and no WGSL equivalent.</remarks>
    public static void Exchange(ref ulong destination, ulong value, out ulong original)
    {
        ulong current = Volatile.Read(ref destination);
        while (true)
        {
            ulong observed = Interlocked.CompareExchange(ref destination, value, current);
            if (observed == current)
            {
                original = observed;
                return;
            }

            current = observed;
        }
    }

    /// <summary>
    /// Atomically replaces <paramref name="destination"/> with <paramref name="value"/> if it equals <paramref name="comparand"/>, and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="comparand">The value compared with <paramref name="destination"/>.</param>
    /// <param name="value">The value stored when the comparison succeeds.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedCompareExchange(destination, comparand, value, original)</c> and WGSL <c>atomicCompareExchangeWeak(&amp;destination, comparand, value).old_value</c>.</remarks>
    public static void CompareExchange(ref uint destination, uint comparand, uint value, out uint original) =>
        original = Interlocked.CompareExchange(ref destination, value, comparand);

    /// <summary>
    /// Atomically replaces <paramref name="destination"/> with <paramref name="value"/> if it equals <paramref name="comparand"/>, and returns the original value.
    /// </summary>
    /// <param name="destination">The memory location to update.</param>
    /// <param name="comparand">The value compared with <paramref name="destination"/>.</param>
    /// <param name="value">The value stored when the comparison succeeds.</param>
    /// <param name="original">When this method returns, contains the value of <paramref name="destination"/> before the operation.</param>
    /// <remarks>Translated to HLSL <c>InterlockedCompareExchange(destination, comparand, value, original)</c> and WGSL <c>atomicCompareExchangeWeak(&amp;destination, comparand, value).old_value</c>.</remarks>
    public static void CompareExchange(ref int destination, int comparand, int value, out int original) =>
        original = Interlocked.CompareExchange(ref destination, value, comparand);
}
