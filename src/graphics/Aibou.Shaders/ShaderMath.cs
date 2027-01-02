using System.Runtime.CompilerServices;

namespace Aibou.Shaders;

/// <summary>
/// Provides HLSL-style shader intrinsics with working CPU implementations for use in Aibou C# shaders.
/// </summary>
/// <remarks>
/// <para>
/// Every member of <see cref="ShaderMath"/> can be executed on the CPU, which makes shader helper functions unit-testable.
/// Inside a class marked with <see cref="AibouShaderAttribute"/>, the Aibou shader generator translates each call to the
/// equivalent HLSL intrinsic and WGSL built-in function.
/// </para>
/// <para>
/// Matrix products must be written with <see cref="Mul(Float4, Float4x4)"/> and its overloads. The generator rejects the
/// <c>*</c> operator between matrices and vectors with diagnostic <c>AIBOU030</c> because HLSL and WGSL disagree on its meaning.
/// </para>
/// </remarks>
public static class ShaderMath
{
    /// <summary>Multiplies a row vector by a matrix.</summary>
    public static Float2 Mul(Float2 v, Float2x2 m) => m[0] * v.x + m[1] * v.y;
    /// <summary>Multiplies a matrix by a column vector.</summary>
    public static Float2 Mul(Float2x2 m, Float2 v) => new(Dot(m[0], v), Dot(m[1], v));
    /// <summary>Computes the matrix product.</summary>
    public static Float2x2 Mul(Float2x2 a, Float2x2 b) => new(Mul(a[0], b), Mul(a[1], b));
    /// <summary>Transposes a matrix.</summary>
    public static Float2x2 Transpose(Float2x2 m) => new(m[0].x, m[1].x, m[0].y, m[1].y);

    /// <summary>Floor-based modulo, including for negative arguments.</summary>
    public static float Mod(float x, float y) => x - y * Floor(x / y);
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float2 Mod(Float2 x, Float2 y) => x - y * Floor(x / y);
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float3 Mod(Float3 x, Float3 y) => x - y * Floor(x / y);
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float4 Mod(Float4 x, Float4 y) => x - y * Floor(x / y);
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float2 Mod(Float2 x, float y) => Mod(x, new Float2(y));
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float3 Mod(Float3 x, float y) => Mod(x, new Float3(y));
    /// <inheritdoc cref="Mod(float,float)"/>
    public static Float4 Mod(Float4 x, float y) => Mod(x, new Float4(y));
    /// <summary>Refracts an incident vector, returning zero on total internal reflection.</summary>
    public static Float2 Refract(Float2 incident, Float2 normal, float eta)
    {
        float d = Dot(normal, incident);
        float k = 1 - eta * eta * (1 - d * d);
        return k < 0 ? default : eta * incident - (eta * d + MathF.Sqrt(k)) * normal;
    }
    /// <inheritdoc cref="Refract(Float2,Float2,float)"/>
    public static Float3 Refract(Float3 incident, Float3 normal, float eta)
    {
        float d = Dot(normal, incident);
        float k = 1 - eta * eta * (1 - d * d);
        return k < 0 ? default : eta * incident - (eta * d + MathF.Sqrt(k)) * normal;
    }
    /// <inheritdoc cref="Refract(Float2,Float2,float)"/>
    public static Float4 Refract(Float4 incident, Float4 normal, float eta)
    {
        float d = Dot(normal, incident);
        float k = 1 - eta * eta * (1 - d * d);
        return k < 0 ? default : eta * incident - (eta * d + MathF.Sqrt(k)) * normal;
    }
    /// <summary>
    /// Counts the lanes in the current wave for which <paramref name="expr"/> is true.
    /// </summary>
    /// <param name="expr">The predicate evaluated by each lane.</param>
    /// <returns>The number of lanes whose predicate is true.</returns>
    /// <remarks>Translated to the HLSL Shader Model 6.0 intrinsic <c>WaveActiveCountBits(expr)</c>; unavailable in WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint WaveActiveCountBits(bool expr) => expr ? 1u : 0u;

    /// <summary>
    /// Counts the lanes before the current lane in the wave for which <paramref name="expr"/> is true.
    /// </summary>
    /// <param name="expr">The predicate evaluated by each lane.</param>
    /// <returns>The number of preceding lanes whose predicate is true.</returns>
    /// <remarks>Translated to the HLSL Shader Model 6.0 intrinsic <c>WavePrefixCountBits(expr)</c>; unavailable in WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint WavePrefixCountBits(bool expr) => 0u;

    /// <summary>
    /// Determines whether the current lane is the first lane in its wave.
    /// </summary>
    /// <returns><see langword="true"/> when the current lane is first.</returns>
    /// <remarks>Translated to the HLSL Shader Model 6.0 intrinsic <c>WaveIsFirstLane()</c>; unavailable in WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool WaveIsFirstLane() => true;

    /// <summary>
    /// Reads a value from the first lane in the current wave.
    /// </summary>
    /// <param name="value">The value supplied by the current lane.</param>
    /// <returns>The first lane's value.</returns>
    /// <remarks>Translated to the HLSL Shader Model 6.0 intrinsic <c>WaveReadLaneFirst(value)</c>; unavailable in WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint WaveReadLaneFirst(uint value) => value;

    /// <summary>
    /// Traces an inline hardware shadow ray against <paramref name="tlas"/> and returns whether any opaque triangle occludes the segment.
    /// </summary>
    /// <param name="tlas">The top-level acceleration structure.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The normalized world-space ray direction.</param>
    /// <param name="tMin">The minimum parametric ray distance.</param>
    /// <param name="tMax">The maximum parametric ray distance.</param>
    /// <returns><see langword="true"/> if an occluder was hit; otherwise <see langword="false"/>.</returns>
    /// <remarks>Translated to an inline ray query on Shader Model 6.5 HLSL and a no-op <c>false</c> stub on WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TraceShadowRay(GpuAccelerationStructure tlas, Float3 origin, Float3 direction, float tMin, float tMax)
    {
        _ = tlas;
        _ = origin;
        _ = direction;
        _ = tMin;
        _ = tMax;
        return false;
    }

    /// <summary>
    /// Traces an inline hardware closest-hit ray against <paramref name="tlas"/> and returns the committed triangle intersection details.
    /// </summary>
    /// <param name="tlas">The top-level acceleration structure.</param>
    /// <param name="origin">The world-space ray origin.</param>
    /// <param name="direction">The normalized world-space ray direction.</param>
    /// <param name="tMin">The minimum parametric ray distance.</param>
    /// <param name="tMax">The maximum parametric ray distance.</param>
    /// <returns>The <see cref="RayQueryHit"/> describing the closest committed triangle hit, or a default miss result.</returns>
    /// <remarks>Translated to an inline ray query on Shader Model 6.5 HLSL and a no-op miss stub on WGSL.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RayQueryHit TraceClosestHitRay(GpuAccelerationStructure tlas, Float3 origin, Float3 direction, float tMin, float tMax)
    {
        _ = tlas;
        _ = origin;
        _ = direction;
        _ = tMin;
        _ = tMax;
        return default;
    }

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Abs(float x) => MathF.Abs(x);

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Abs(Float2 x) => new(MathF.Abs(x.x), MathF.Abs(x.y));

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Abs(Float3 x) => new(MathF.Abs(x.x), MathF.Abs(x.y), MathF.Abs(x.z));

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Abs(Float4 x) => new(MathF.Abs(x.x), MathF.Abs(x.y), MathF.Abs(x.z), MathF.Abs(x.w));

    /// <summary>
    /// Returns the largest integer less than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>floor(x)</c> and WGSL <c>floor(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Floor(float x) => MathF.Floor(x);

    /// <summary>
    /// Returns the largest integer less than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>floor(x)</c> and WGSL <c>floor(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Floor(Float2 x) => new(MathF.Floor(x.x), MathF.Floor(x.y));

    /// <summary>
    /// Returns the largest integer less than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>floor(x)</c> and WGSL <c>floor(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Floor(Float3 x) => new(MathF.Floor(x.x), MathF.Floor(x.y), MathF.Floor(x.z));

    /// <summary>
    /// Returns the largest integer less than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>floor(x)</c> and WGSL <c>floor(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Floor(Float4 x) => new(MathF.Floor(x.x), MathF.Floor(x.y), MathF.Floor(x.z), MathF.Floor(x.w));

    /// <summary>
    /// Returns the smallest integer greater than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ceil(x)</c> and WGSL <c>ceil(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Ceil(float x) => MathF.Ceiling(x);

    /// <summary>
    /// Returns the smallest integer greater than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ceil(x)</c> and WGSL <c>ceil(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Ceil(Float2 x) => new(MathF.Ceiling(x.x), MathF.Ceiling(x.y));

    /// <summary>
    /// Returns the smallest integer greater than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ceil(x)</c> and WGSL <c>ceil(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Ceil(Float3 x) => new(MathF.Ceiling(x.x), MathF.Ceiling(x.y), MathF.Ceiling(x.z));

    /// <summary>
    /// Returns the smallest integer greater than or equal to each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ceil(x)</c> and WGSL <c>ceil(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Ceil(Float4 x) => new(MathF.Ceiling(x.x), MathF.Ceiling(x.y), MathF.Ceiling(x.z), MathF.Ceiling(x.w));

    /// <summary>
    /// Returns the fractional part (<c>x - floor(x)</c>) of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>frac(x)</c> and WGSL <c>fract(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Frac(float x) => (x - MathF.Floor(x));

    /// <summary>
    /// Returns the fractional part (<c>x - floor(x)</c>) of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>frac(x)</c> and WGSL <c>fract(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Frac(Float2 x) => new((x.x - MathF.Floor(x.x)), (x.y - MathF.Floor(x.y)));

    /// <summary>
    /// Returns the fractional part (<c>x - floor(x)</c>) of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>frac(x)</c> and WGSL <c>fract(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Frac(Float3 x) => new((x.x - MathF.Floor(x.x)), (x.y - MathF.Floor(x.y)), (x.z - MathF.Floor(x.z)));

    /// <summary>
    /// Returns the fractional part (<c>x - floor(x)</c>) of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>frac(x)</c> and WGSL <c>fract(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Frac(Float4 x) => new((x.x - MathF.Floor(x.x)), (x.y - MathF.Floor(x.y)), (x.z - MathF.Floor(x.z)), (x.w - MathF.Floor(x.w)));

    /// <summary>
    /// Rounds each component to the nearest integer.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>round(x)</c> and WGSL <c>round(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Round(float x) => MathF.Round(x, MidpointRounding.ToEven);

    /// <summary>
    /// Rounds each component to the nearest integer.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>round(x)</c> and WGSL <c>round(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Round(Float2 x) => new(MathF.Round(x.x, MidpointRounding.ToEven), MathF.Round(x.y, MidpointRounding.ToEven));

    /// <summary>
    /// Rounds each component to the nearest integer.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>round(x)</c> and WGSL <c>round(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Round(Float3 x) => new(MathF.Round(x.x, MidpointRounding.ToEven), MathF.Round(x.y, MidpointRounding.ToEven), MathF.Round(x.z, MidpointRounding.ToEven));

    /// <summary>
    /// Rounds each component to the nearest integer.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>round(x)</c> and WGSL <c>round(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Round(Float4 x) => new(MathF.Round(x.x, MidpointRounding.ToEven), MathF.Round(x.y, MidpointRounding.ToEven), MathF.Round(x.z, MidpointRounding.ToEven), MathF.Round(x.w, MidpointRounding.ToEven));

    /// <summary>
    /// Returns the integer part of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>trunc(x)</c> and WGSL <c>trunc(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Trunc(float x) => MathF.Truncate(x);

    /// <summary>
    /// Returns the integer part of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>trunc(x)</c> and WGSL <c>trunc(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Trunc(Float2 x) => new(MathF.Truncate(x.x), MathF.Truncate(x.y));

    /// <summary>
    /// Returns the integer part of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>trunc(x)</c> and WGSL <c>trunc(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Trunc(Float3 x) => new(MathF.Truncate(x.x), MathF.Truncate(x.y), MathF.Truncate(x.z));

    /// <summary>
    /// Returns the integer part of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>trunc(x)</c> and WGSL <c>trunc(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Trunc(Float4 x) => new(MathF.Truncate(x.x), MathF.Truncate(x.y), MathF.Truncate(x.z), MathF.Truncate(x.w));

    /// <summary>
    /// Returns -1, 0, or 1 according to the sign of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sign(x)</c> and WGSL <c>sign(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sign(float x) => (float)MathF.Sign(x);

    /// <summary>
    /// Returns -1, 0, or 1 according to the sign of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sign(x)</c> and WGSL <c>sign(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Sign(Float2 x) => new((float)MathF.Sign(x.x), (float)MathF.Sign(x.y));

    /// <summary>
    /// Returns -1, 0, or 1 according to the sign of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sign(x)</c> and WGSL <c>sign(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Sign(Float3 x) => new((float)MathF.Sign(x.x), (float)MathF.Sign(x.y), (float)MathF.Sign(x.z));

    /// <summary>
    /// Returns -1, 0, or 1 according to the sign of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sign(x)</c> and WGSL <c>sign(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Sign(Float4 x) => new((float)MathF.Sign(x.x), (float)MathF.Sign(x.y), (float)MathF.Sign(x.z), (float)MathF.Sign(x.w));

    /// <summary>
    /// Returns the square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sqrt(x)</c> and WGSL <c>sqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sqrt(float x) => MathF.Sqrt(x);

    /// <summary>
    /// Returns the square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sqrt(x)</c> and WGSL <c>sqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Sqrt(Float2 x) => new(MathF.Sqrt(x.x), MathF.Sqrt(x.y));

    /// <summary>
    /// Returns the square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sqrt(x)</c> and WGSL <c>sqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Sqrt(Float3 x) => new(MathF.Sqrt(x.x), MathF.Sqrt(x.y), MathF.Sqrt(x.z));

    /// <summary>
    /// Returns the square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sqrt(x)</c> and WGSL <c>sqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Sqrt(Float4 x) => new(MathF.Sqrt(x.x), MathF.Sqrt(x.y), MathF.Sqrt(x.z), MathF.Sqrt(x.w));

    /// <summary>
    /// Returns the reciprocal square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>rsqrt(x)</c> and WGSL <c>inverseSqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Rsqrt(float x) => (1.0f / MathF.Sqrt(x));

    /// <summary>
    /// Returns the reciprocal square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>rsqrt(x)</c> and WGSL <c>inverseSqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Rsqrt(Float2 x) => new((1.0f / MathF.Sqrt(x.x)), (1.0f / MathF.Sqrt(x.y)));

    /// <summary>
    /// Returns the reciprocal square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>rsqrt(x)</c> and WGSL <c>inverseSqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Rsqrt(Float3 x) => new((1.0f / MathF.Sqrt(x.x)), (1.0f / MathF.Sqrt(x.y)), (1.0f / MathF.Sqrt(x.z)));

    /// <summary>
    /// Returns the reciprocal square root of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>rsqrt(x)</c> and WGSL <c>inverseSqrt(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Rsqrt(Float4 x) => new((1.0f / MathF.Sqrt(x.x)), (1.0f / MathF.Sqrt(x.y)), (1.0f / MathF.Sqrt(x.z)), (1.0f / MathF.Sqrt(x.w)));

    /// <summary>
    /// Returns the base-e exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp(x)</c> and WGSL <c>exp(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Exp(float x) => MathF.Exp(x);

    /// <summary>
    /// Returns the base-e exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp(x)</c> and WGSL <c>exp(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Exp(Float2 x) => new(MathF.Exp(x.x), MathF.Exp(x.y));

    /// <summary>
    /// Returns the base-e exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp(x)</c> and WGSL <c>exp(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Exp(Float3 x) => new(MathF.Exp(x.x), MathF.Exp(x.y), MathF.Exp(x.z));

    /// <summary>
    /// Returns the base-e exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp(x)</c> and WGSL <c>exp(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Exp(Float4 x) => new(MathF.Exp(x.x), MathF.Exp(x.y), MathF.Exp(x.z), MathF.Exp(x.w));

    /// <summary>
    /// Returns the base-2 exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp2(x)</c> and WGSL <c>exp2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Exp2(float x) => MathF.Pow(2.0f, x);

    /// <summary>
    /// Returns the base-2 exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp2(x)</c> and WGSL <c>exp2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Exp2(Float2 x) => new(MathF.Pow(2.0f, x.x), MathF.Pow(2.0f, x.y));

    /// <summary>
    /// Returns the base-2 exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp2(x)</c> and WGSL <c>exp2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Exp2(Float3 x) => new(MathF.Pow(2.0f, x.x), MathF.Pow(2.0f, x.y), MathF.Pow(2.0f, x.z));

    /// <summary>
    /// Returns the base-2 exponential of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>exp2(x)</c> and WGSL <c>exp2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Exp2(Float4 x) => new(MathF.Pow(2.0f, x.x), MathF.Pow(2.0f, x.y), MathF.Pow(2.0f, x.z), MathF.Pow(2.0f, x.w));

    /// <summary>
    /// Returns the natural logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log(x)</c> and WGSL <c>log(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Log(float x) => MathF.Log(x);

    /// <summary>
    /// Returns the natural logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log(x)</c> and WGSL <c>log(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Log(Float2 x) => new(MathF.Log(x.x), MathF.Log(x.y));

    /// <summary>
    /// Returns the natural logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log(x)</c> and WGSL <c>log(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Log(Float3 x) => new(MathF.Log(x.x), MathF.Log(x.y), MathF.Log(x.z));

    /// <summary>
    /// Returns the natural logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log(x)</c> and WGSL <c>log(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Log(Float4 x) => new(MathF.Log(x.x), MathF.Log(x.y), MathF.Log(x.z), MathF.Log(x.w));

    /// <summary>
    /// Returns the base-2 logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log2(x)</c> and WGSL <c>log2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Log2(float x) => MathF.Log2(x);

    /// <summary>
    /// Returns the base-2 logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log2(x)</c> and WGSL <c>log2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Log2(Float2 x) => new(MathF.Log2(x.x), MathF.Log2(x.y));

    /// <summary>
    /// Returns the base-2 logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log2(x)</c> and WGSL <c>log2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Log2(Float3 x) => new(MathF.Log2(x.x), MathF.Log2(x.y), MathF.Log2(x.z));

    /// <summary>
    /// Returns the base-2 logarithm of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>log2(x)</c> and WGSL <c>log2(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Log2(Float4 x) => new(MathF.Log2(x.x), MathF.Log2(x.y), MathF.Log2(x.z), MathF.Log2(x.w));

    /// <summary>
    /// Returns the sine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sin(x)</c> and WGSL <c>sin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sin(float x) => MathF.Sin(x);

    /// <summary>
    /// Returns the sine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sin(x)</c> and WGSL <c>sin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Sin(Float2 x) => new(MathF.Sin(x.x), MathF.Sin(x.y));

    /// <summary>
    /// Returns the sine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sin(x)</c> and WGSL <c>sin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Sin(Float3 x) => new(MathF.Sin(x.x), MathF.Sin(x.y), MathF.Sin(x.z));

    /// <summary>
    /// Returns the sine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>sin(x)</c> and WGSL <c>sin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Sin(Float4 x) => new(MathF.Sin(x.x), MathF.Sin(x.y), MathF.Sin(x.z), MathF.Sin(x.w));

    /// <summary>
    /// Returns the cosine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>cos(x)</c> and WGSL <c>cos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Cos(float x) => MathF.Cos(x);

    /// <summary>
    /// Returns the cosine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>cos(x)</c> and WGSL <c>cos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Cos(Float2 x) => new(MathF.Cos(x.x), MathF.Cos(x.y));

    /// <summary>
    /// Returns the cosine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>cos(x)</c> and WGSL <c>cos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Cos(Float3 x) => new(MathF.Cos(x.x), MathF.Cos(x.y), MathF.Cos(x.z));

    /// <summary>
    /// Returns the cosine of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>cos(x)</c> and WGSL <c>cos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Cos(Float4 x) => new(MathF.Cos(x.x), MathF.Cos(x.y), MathF.Cos(x.z), MathF.Cos(x.w));

    /// <summary>
    /// Returns the tangent of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>tan(x)</c> and WGSL <c>tan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Tan(float x) => MathF.Tan(x);

    /// <summary>
    /// Returns the tangent of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>tan(x)</c> and WGSL <c>tan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Tan(Float2 x) => new(MathF.Tan(x.x), MathF.Tan(x.y));

    /// <summary>
    /// Returns the tangent of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>tan(x)</c> and WGSL <c>tan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Tan(Float3 x) => new(MathF.Tan(x.x), MathF.Tan(x.y), MathF.Tan(x.z));

    /// <summary>
    /// Returns the tangent of each component, in radians.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>tan(x)</c> and WGSL <c>tan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Tan(Float4 x) => new(MathF.Tan(x.x), MathF.Tan(x.y), MathF.Tan(x.z), MathF.Tan(x.w));

    /// <summary>
    /// Returns the arcsine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>asin(x)</c> and WGSL <c>asin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Asin(float x) => MathF.Asin(x);

    /// <summary>
    /// Returns the arcsine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>asin(x)</c> and WGSL <c>asin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Asin(Float2 x) => new(MathF.Asin(x.x), MathF.Asin(x.y));

    /// <summary>
    /// Returns the arcsine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>asin(x)</c> and WGSL <c>asin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Asin(Float3 x) => new(MathF.Asin(x.x), MathF.Asin(x.y), MathF.Asin(x.z));

    /// <summary>
    /// Returns the arcsine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>asin(x)</c> and WGSL <c>asin(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Asin(Float4 x) => new(MathF.Asin(x.x), MathF.Asin(x.y), MathF.Asin(x.z), MathF.Asin(x.w));

    /// <summary>
    /// Returns the arccosine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>acos(x)</c> and WGSL <c>acos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Acos(float x) => MathF.Acos(x);

    /// <summary>
    /// Returns the arccosine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>acos(x)</c> and WGSL <c>acos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Acos(Float2 x) => new(MathF.Acos(x.x), MathF.Acos(x.y));

    /// <summary>
    /// Returns the arccosine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>acos(x)</c> and WGSL <c>acos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Acos(Float3 x) => new(MathF.Acos(x.x), MathF.Acos(x.y), MathF.Acos(x.z));

    /// <summary>
    /// Returns the arccosine of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>acos(x)</c> and WGSL <c>acos(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Acos(Float4 x) => new(MathF.Acos(x.x), MathF.Acos(x.y), MathF.Acos(x.z), MathF.Acos(x.w));

    /// <summary>
    /// Returns the arctangent of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan(x)</c> and WGSL <c>atan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Atan(float x) => MathF.Atan(x);

    /// <summary>
    /// Returns the arctangent of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan(x)</c> and WGSL <c>atan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Atan(Float2 x) => new(MathF.Atan(x.x), MathF.Atan(x.y));

    /// <summary>
    /// Returns the arctangent of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan(x)</c> and WGSL <c>atan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Atan(Float3 x) => new(MathF.Atan(x.x), MathF.Atan(x.y), MathF.Atan(x.z));

    /// <summary>
    /// Returns the arctangent of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan(x)</c> and WGSL <c>atan(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Atan(Float4 x) => new(MathF.Atan(x.x), MathF.Atan(x.y), MathF.Atan(x.z), MathF.Atan(x.w));

    /// <summary>
    /// Clamps each component to the range [0, 1].
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>saturate(x)</c> and WGSL <c>saturate(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Saturate(float x) => Math.Clamp(x, 0.0f, 1.0f);

    /// <summary>
    /// Clamps each component to the range [0, 1].
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>saturate(x)</c> and WGSL <c>saturate(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Saturate(Float2 x) => new(Math.Clamp(x.x, 0.0f, 1.0f), Math.Clamp(x.y, 0.0f, 1.0f));

    /// <summary>
    /// Clamps each component to the range [0, 1].
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>saturate(x)</c> and WGSL <c>saturate(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Saturate(Float3 x) => new(Math.Clamp(x.x, 0.0f, 1.0f), Math.Clamp(x.y, 0.0f, 1.0f), Math.Clamp(x.z, 0.0f, 1.0f));

    /// <summary>
    /// Clamps each component to the range [0, 1].
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>saturate(x)</c> and WGSL <c>saturate(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Saturate(Float4 x) => new(Math.Clamp(x.x, 0.0f, 1.0f), Math.Clamp(x.y, 0.0f, 1.0f), Math.Clamp(x.z, 0.0f, 1.0f), Math.Clamp(x.w, 0.0f, 1.0f));

    /// <summary>
    /// Returns the screen-space partial derivative along X. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddx(x)</c> and WGSL <c>dpdx(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Ddx(float x) => 0.0f;

    /// <summary>
    /// Returns the screen-space partial derivative along X. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddx(x)</c> and WGSL <c>dpdx(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Ddx(Float2 x) => new(0.0f, 0.0f);

    /// <summary>
    /// Returns the screen-space partial derivative along X. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddx(x)</c> and WGSL <c>dpdx(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Ddx(Float3 x) => new(0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns the screen-space partial derivative along X. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddx(x)</c> and WGSL <c>dpdx(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Ddx(Float4 x) => new(0.0f, 0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns the screen-space partial derivative along Y. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddy(x)</c> and WGSL <c>dpdy(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Ddy(float x) => 0.0f;

    /// <summary>
    /// Returns the screen-space partial derivative along Y. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddy(x)</c> and WGSL <c>dpdy(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Ddy(Float2 x) => new(0.0f, 0.0f);

    /// <summary>
    /// Returns the screen-space partial derivative along Y. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddy(x)</c> and WGSL <c>dpdy(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Ddy(Float3 x) => new(0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns the screen-space partial derivative along Y. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>ddy(x)</c> and WGSL <c>dpdy(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Ddy(Float4 x) => new(0.0f, 0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns <c>abs(ddx(x)) + abs(ddy(x))</c>. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>fwidth(x)</c> and WGSL <c>fwidth(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Fwidth(float x) => 0.0f;

    /// <summary>
    /// Returns <c>abs(ddx(x)) + abs(ddy(x))</c>. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>fwidth(x)</c> and WGSL <c>fwidth(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float2 Fwidth(Float2 x) => new(0.0f, 0.0f);

    /// <summary>
    /// Returns <c>abs(ddx(x)) + abs(ddy(x))</c>. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>fwidth(x)</c> and WGSL <c>fwidth(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float3 Fwidth(Float3 x) => new(0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns <c>abs(ddx(x)) + abs(ddy(x))</c>. The CPU implementation returns zero.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>fwidth(x)</c> and WGSL <c>fwidth(x)</c>.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Float4 Fwidth(Float4 x) => new(0.0f, 0.0f, 0.0f, 0.0f);

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    public static int Abs(int x) => Math.Abs(x);

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    public static Int2 Abs(Int2 x) => new(Math.Abs(x.x), Math.Abs(x.y));

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    public static Int3 Abs(Int3 x) => new(Math.Abs(x.x), Math.Abs(x.y), Math.Abs(x.z));

    /// <summary>
    /// Returns the absolute value of each component.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>abs(x)</c> and WGSL <c>abs(x)</c>.</remarks>
    public static Int4 Abs(Int4 x) => new(Math.Abs(x.x), Math.Abs(x.y), Math.Abs(x.z), Math.Abs(x.w));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static float Min(float a, float b) => MathF.Min(a, b);

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Float2 Min(Float2 a, Float2 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Float3 Min(Float3 a, Float3 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y), MathF.Min(a.z, b.z));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Float4 Min(Float4 a, Float4 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y), MathF.Min(a.z, b.z), MathF.Min(a.w, b.w));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static float Max(float a, float b) => MathF.Max(a, b);

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Float2 Max(Float2 a, Float2 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Float3 Max(Float3 a, Float3 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y), MathF.Max(a.z, b.z));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Float4 Max(Float4 a, Float4 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y), MathF.Max(a.z, b.z), MathF.Max(a.w, b.w));

    /// <summary>
    /// Raises each component of <paramref name="x"/> to the power in <paramref name="y"/>.
    /// </summary>
    /// <param name="x">The first operand.</param>
    /// <param name="y">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>pow(x, y)</c> and WGSL <c>pow(x, y)</c>.</remarks>
    public static float Pow(float x, float y) => MathF.Pow(x, y);

    /// <summary>
    /// Raises each component of <paramref name="x"/> to the power in <paramref name="y"/>.
    /// </summary>
    /// <param name="x">The first operand.</param>
    /// <param name="y">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>pow(x, y)</c> and WGSL <c>pow(x, y)</c>.</remarks>
    public static Float2 Pow(Float2 x, Float2 y) => new(MathF.Pow(x.x, y.x), MathF.Pow(x.y, y.y));

    /// <summary>
    /// Raises each component of <paramref name="x"/> to the power in <paramref name="y"/>.
    /// </summary>
    /// <param name="x">The first operand.</param>
    /// <param name="y">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>pow(x, y)</c> and WGSL <c>pow(x, y)</c>.</remarks>
    public static Float3 Pow(Float3 x, Float3 y) => new(MathF.Pow(x.x, y.x), MathF.Pow(x.y, y.y), MathF.Pow(x.z, y.z));

    /// <summary>
    /// Raises each component of <paramref name="x"/> to the power in <paramref name="y"/>.
    /// </summary>
    /// <param name="x">The first operand.</param>
    /// <param name="y">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>pow(x, y)</c> and WGSL <c>pow(x, y)</c>.</remarks>
    public static Float4 Pow(Float4 x, Float4 y) => new(MathF.Pow(x.x, y.x), MathF.Pow(x.y, y.y), MathF.Pow(x.z, y.z), MathF.Pow(x.w, y.w));

    /// <summary>
    /// Returns 1 for each component where <paramref name="x"/> is greater than or equal to <paramref name="edge"/>, and 0 otherwise.
    /// </summary>
    /// <param name="edge">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>step(edge, x)</c> and WGSL <c>step(edge, x)</c>.</remarks>
    public static float Step(float edge, float x) => (x >= edge ? 1.0f : 0.0f);

    /// <summary>
    /// Returns 1 for each component where <paramref name="x"/> is greater than or equal to <paramref name="edge"/>, and 0 otherwise.
    /// </summary>
    /// <param name="edge">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>step(edge, x)</c> and WGSL <c>step(edge, x)</c>.</remarks>
    public static Float2 Step(Float2 edge, Float2 x) => new((x.x >= edge.x ? 1.0f : 0.0f), (x.y >= edge.y ? 1.0f : 0.0f));

    /// <summary>
    /// Returns 1 for each component where <paramref name="x"/> is greater than or equal to <paramref name="edge"/>, and 0 otherwise.
    /// </summary>
    /// <param name="edge">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>step(edge, x)</c> and WGSL <c>step(edge, x)</c>.</remarks>
    public static Float3 Step(Float3 edge, Float3 x) => new((x.x >= edge.x ? 1.0f : 0.0f), (x.y >= edge.y ? 1.0f : 0.0f), (x.z >= edge.z ? 1.0f : 0.0f));

    /// <summary>
    /// Returns 1 for each component where <paramref name="x"/> is greater than or equal to <paramref name="edge"/>, and 0 otherwise.
    /// </summary>
    /// <param name="edge">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>step(edge, x)</c> and WGSL <c>step(edge, x)</c>.</remarks>
    public static Float4 Step(Float4 edge, Float4 x) => new((x.x >= edge.x ? 1.0f : 0.0f), (x.y >= edge.y ? 1.0f : 0.0f), (x.z >= edge.z ? 1.0f : 0.0f), (x.w >= edge.w ? 1.0f : 0.0f));

    /// <summary>
    /// Returns the arctangent of <paramref name="y"/> / <paramref name="x"/> for each component, using the signs to determine the quadrant.
    /// </summary>
    /// <param name="y">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan2(y, x)</c> and WGSL <c>atan2(y, x)</c>.</remarks>
    public static float Atan2(float y, float x) => MathF.Atan2(y, x);

    /// <summary>
    /// Returns the arctangent of <paramref name="y"/> / <paramref name="x"/> for each component, using the signs to determine the quadrant.
    /// </summary>
    /// <param name="y">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan2(y, x)</c> and WGSL <c>atan2(y, x)</c>.</remarks>
    public static Float2 Atan2(Float2 y, Float2 x) => new(MathF.Atan2(y.x, x.x), MathF.Atan2(y.y, x.y));

    /// <summary>
    /// Returns the arctangent of <paramref name="y"/> / <paramref name="x"/> for each component, using the signs to determine the quadrant.
    /// </summary>
    /// <param name="y">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan2(y, x)</c> and WGSL <c>atan2(y, x)</c>.</remarks>
    public static Float3 Atan2(Float3 y, Float3 x) => new(MathF.Atan2(y.x, x.x), MathF.Atan2(y.y, x.y), MathF.Atan2(y.z, x.z));

    /// <summary>
    /// Returns the arctangent of <paramref name="y"/> / <paramref name="x"/> for each component, using the signs to determine the quadrant.
    /// </summary>
    /// <param name="y">The first operand.</param>
    /// <param name="x">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>atan2(y, x)</c> and WGSL <c>atan2(y, x)</c>.</remarks>
    public static Float4 Atan2(Float4 y, Float4 x) => new(MathF.Atan2(y.x, x.x), MathF.Atan2(y.y, x.y), MathF.Atan2(y.z, x.z), MathF.Atan2(y.w, x.w));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static int Min(int a, int b) => Math.Min(a, b);

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static int Max(int a, int b) => Math.Max(a, b);

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static int Clamp(int x, int min, int max) => Math.Min(Math.Max(x, min), max);

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Int2 Min(Int2 a, Int2 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Int2 Max(Int2 a, Int2 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Int2 Clamp(Int2 x, Int2 min, Int2 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Int3 Min(Int3 a, Int3 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Int3 Max(Int3 a, Int3 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Int3 Clamp(Int3 x, Int3 min, Int3 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y), Math.Min(Math.Max(x.z, min.z), max.z));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static Int4 Min(Int4 a, Int4 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z), Math.Min(a.w, b.w));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static Int4 Max(Int4 a, Int4 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z), Math.Max(a.w, b.w));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Int4 Clamp(Int4 x, Int4 min, Int4 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y), Math.Min(Math.Max(x.z, min.z), max.z), Math.Min(Math.Max(x.w, min.w), max.w));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static uint Min(uint a, uint b) => Math.Min(a, b);

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static uint Max(uint a, uint b) => Math.Max(a, b);

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static uint Clamp(uint x, uint min, uint max) => Math.Min(Math.Max(x, min), max);

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static UInt2 Min(UInt2 a, UInt2 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static UInt2 Max(UInt2 a, UInt2 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static UInt2 Clamp(UInt2 x, UInt2 min, UInt2 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static UInt3 Min(UInt3 a, UInt3 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static UInt3 Max(UInt3 a, UInt3 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static UInt3 Clamp(UInt3 x, UInt3 min, UInt3 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y), Math.Min(Math.Max(x.z, min.z), max.z));

    /// <summary>
    /// Returns the component-wise minimum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>min(a, b)</c> and WGSL <c>min(a, b)</c>.</remarks>
    public static UInt4 Min(UInt4 a, UInt4 b) => new(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z), Math.Min(a.w, b.w));

    /// <summary>
    /// Returns the component-wise maximum of two values.
    /// </summary>
    /// <param name="a">The first operand.</param>
    /// <param name="b">The second operand.</param>
    /// <returns>The component-wise result.</returns>
    /// <remarks>Translated to HLSL <c>max(a, b)</c> and WGSL <c>max(a, b)</c>.</remarks>
    public static UInt4 Max(UInt4 a, UInt4 b) => new(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z), Math.Max(a.w, b.w));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static UInt4 Clamp(UInt4 x, UInt4 min, UInt4 max) => new(Math.Min(Math.Max(x.x, min.x), max.x), Math.Min(Math.Max(x.y, min.y), max.y), Math.Min(Math.Max(x.z, min.z), max.z), Math.Min(Math.Max(x.w, min.w), max.w));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static float Clamp(float x, float min, float max) => MathF.Min(MathF.Max(x, min), max);

    /// <summary>
    /// Linearly interpolates between two values.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight.</param>
    /// <returns><c>a + (b - a) * t</c>, computed component-wise.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static float Lerp(float a, float b, float t) => (a + (b - a) * t);

    /// <summary>
    /// Performs smooth Hermite interpolation between 0 and 1 when <paramref name="x"/> is between <paramref name="edge0"/> and <paramref name="edge1"/>.
    /// </summary>
    /// <param name="edge0">The lower edge.</param>
    /// <param name="edge1">The upper edge.</param>
    /// <param name="x">The source value.</param>
    /// <returns>The component-wise smoothstep result.</returns>
    /// <remarks>Translated to HLSL <c>smoothstep(edge0, edge1, x)</c> and WGSL <c>smoothstep(edge0, edge1, x)</c>.</remarks>
    public static float Smoothstep(float edge0, float edge1, float x) => SmoothstepScalar(edge0, edge1, x);

    /// <summary>
    /// Computes <c>a * b + c</c> component-wise.
    /// </summary>
    /// <param name="a">The first factor.</param>
    /// <param name="b">The second factor.</param>
    /// <param name="c">The addend.</param>
    /// <returns>The component-wise multiply-add result.</returns>
    /// <remarks>Translated to HLSL <c>mad(a, b, c)</c> and WGSL <c>fma(a, b, c)</c>.</remarks>
    public static float Mad(float a, float b, float c) => (a * b + c);

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Float2 Clamp(Float2 x, Float2 min, Float2 max) => new(MathF.Min(MathF.Max(x.x, min.x), max.x), MathF.Min(MathF.Max(x.y, min.y), max.y));

    /// <summary>
    /// Linearly interpolates between two values.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight.</param>
    /// <returns><c>a + (b - a) * t</c>, computed component-wise.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float2 Lerp(Float2 a, Float2 b, Float2 t) => new((a.x + (b.x - a.x) * t.x), (a.y + (b.y - a.y) * t.y));

    /// <summary>
    /// Linearly interpolates between two vectors using a scalar weight.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight applied to every component.</param>
    /// <returns><c>a + (b - a) * t</c>.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float2 Lerp(Float2 a, Float2 b, float t) => new((a.x + (b.x - a.x) * t), (a.y + (b.y - a.y) * t));

    /// <summary>
    /// Performs smooth Hermite interpolation between 0 and 1 when <paramref name="x"/> is between <paramref name="edge0"/> and <paramref name="edge1"/>.
    /// </summary>
    /// <param name="edge0">The lower edge.</param>
    /// <param name="edge1">The upper edge.</param>
    /// <param name="x">The source value.</param>
    /// <returns>The component-wise smoothstep result.</returns>
    /// <remarks>Translated to HLSL <c>smoothstep(edge0, edge1, x)</c> and WGSL <c>smoothstep(edge0, edge1, x)</c>.</remarks>
    public static Float2 Smoothstep(Float2 edge0, Float2 edge1, Float2 x) => new(SmoothstepScalar(edge0.x, edge1.x, x.x), SmoothstepScalar(edge0.y, edge1.y, x.y));

    /// <summary>
    /// Computes <c>a * b + c</c> component-wise.
    /// </summary>
    /// <param name="a">The first factor.</param>
    /// <param name="b">The second factor.</param>
    /// <param name="c">The addend.</param>
    /// <returns>The component-wise multiply-add result.</returns>
    /// <remarks>Translated to HLSL <c>mad(a, b, c)</c> and WGSL <c>fma(a, b, c)</c>.</remarks>
    public static Float2 Mad(Float2 a, Float2 b, Float2 c) => new((a.x * b.x + c.x), (a.y * b.y + c.y));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Float3 Clamp(Float3 x, Float3 min, Float3 max) => new(MathF.Min(MathF.Max(x.x, min.x), max.x), MathF.Min(MathF.Max(x.y, min.y), max.y), MathF.Min(MathF.Max(x.z, min.z), max.z));

    /// <summary>
    /// Linearly interpolates between two values.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight.</param>
    /// <returns><c>a + (b - a) * t</c>, computed component-wise.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float3 Lerp(Float3 a, Float3 b, Float3 t) => new((a.x + (b.x - a.x) * t.x), (a.y + (b.y - a.y) * t.y), (a.z + (b.z - a.z) * t.z));

    /// <summary>
    /// Linearly interpolates between two vectors using a scalar weight.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight applied to every component.</param>
    /// <returns><c>a + (b - a) * t</c>.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float3 Lerp(Float3 a, Float3 b, float t) => new((a.x + (b.x - a.x) * t), (a.y + (b.y - a.y) * t), (a.z + (b.z - a.z) * t));

    /// <summary>
    /// Performs smooth Hermite interpolation between 0 and 1 when <paramref name="x"/> is between <paramref name="edge0"/> and <paramref name="edge1"/>.
    /// </summary>
    /// <param name="edge0">The lower edge.</param>
    /// <param name="edge1">The upper edge.</param>
    /// <param name="x">The source value.</param>
    /// <returns>The component-wise smoothstep result.</returns>
    /// <remarks>Translated to HLSL <c>smoothstep(edge0, edge1, x)</c> and WGSL <c>smoothstep(edge0, edge1, x)</c>.</remarks>
    public static Float3 Smoothstep(Float3 edge0, Float3 edge1, Float3 x) => new(SmoothstepScalar(edge0.x, edge1.x, x.x), SmoothstepScalar(edge0.y, edge1.y, x.y), SmoothstepScalar(edge0.z, edge1.z, x.z));

    /// <summary>
    /// Computes <c>a * b + c</c> component-wise.
    /// </summary>
    /// <param name="a">The first factor.</param>
    /// <param name="b">The second factor.</param>
    /// <param name="c">The addend.</param>
    /// <returns>The component-wise multiply-add result.</returns>
    /// <remarks>Translated to HLSL <c>mad(a, b, c)</c> and WGSL <c>fma(a, b, c)</c>.</remarks>
    public static Float3 Mad(Float3 a, Float3 b, Float3 c) => new((a.x * b.x + c.x), (a.y * b.y + c.y), (a.z * b.z + c.z));

    /// <summary>
    /// Clamps each component to the range [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    /// <param name="x">The value to clamp.</param>
    /// <param name="min">The lower bound.</param>
    /// <param name="max">The upper bound.</param>
    /// <returns>The component-wise clamped value.</returns>
    /// <remarks>Translated to HLSL <c>clamp(x, min, max)</c> and WGSL <c>clamp(x, min, max)</c>.</remarks>
    public static Float4 Clamp(Float4 x, Float4 min, Float4 max) => new(MathF.Min(MathF.Max(x.x, min.x), max.x), MathF.Min(MathF.Max(x.y, min.y), max.y), MathF.Min(MathF.Max(x.z, min.z), max.z), MathF.Min(MathF.Max(x.w, min.w), max.w));

    /// <summary>
    /// Linearly interpolates between two values.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight.</param>
    /// <returns><c>a + (b - a) * t</c>, computed component-wise.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float4 Lerp(Float4 a, Float4 b, Float4 t) => new((a.x + (b.x - a.x) * t.x), (a.y + (b.y - a.y) * t.y), (a.z + (b.z - a.z) * t.z), (a.w + (b.w - a.w) * t.w));

    /// <summary>
    /// Linearly interpolates between two vectors using a scalar weight.
    /// </summary>
    /// <param name="a">The value returned when <paramref name="t"/> is 0.</param>
    /// <param name="b">The value returned when <paramref name="t"/> is 1.</param>
    /// <param name="t">The interpolation weight applied to every component.</param>
    /// <returns><c>a + (b - a) * t</c>.</returns>
    /// <remarks>Translated to HLSL <c>lerp(a, b, t)</c> and WGSL <c>mix(a, b, t)</c>.</remarks>
    public static Float4 Lerp(Float4 a, Float4 b, float t) => new((a.x + (b.x - a.x) * t), (a.y + (b.y - a.y) * t), (a.z + (b.z - a.z) * t), (a.w + (b.w - a.w) * t));

    /// <summary>
    /// Performs smooth Hermite interpolation between 0 and 1 when <paramref name="x"/> is between <paramref name="edge0"/> and <paramref name="edge1"/>.
    /// </summary>
    /// <param name="edge0">The lower edge.</param>
    /// <param name="edge1">The upper edge.</param>
    /// <param name="x">The source value.</param>
    /// <returns>The component-wise smoothstep result.</returns>
    /// <remarks>Translated to HLSL <c>smoothstep(edge0, edge1, x)</c> and WGSL <c>smoothstep(edge0, edge1, x)</c>.</remarks>
    public static Float4 Smoothstep(Float4 edge0, Float4 edge1, Float4 x) => new(SmoothstepScalar(edge0.x, edge1.x, x.x), SmoothstepScalar(edge0.y, edge1.y, x.y), SmoothstepScalar(edge0.z, edge1.z, x.z), SmoothstepScalar(edge0.w, edge1.w, x.w));

    /// <summary>
    /// Computes <c>a * b + c</c> component-wise.
    /// </summary>
    /// <param name="a">The first factor.</param>
    /// <param name="b">The second factor.</param>
    /// <param name="c">The addend.</param>
    /// <returns>The component-wise multiply-add result.</returns>
    /// <remarks>Translated to HLSL <c>mad(a, b, c)</c> and WGSL <c>fma(a, b, c)</c>.</remarks>
    public static Float4 Mad(Float4 a, Float4 b, Float4 c) => new((a.x * b.x + c.x), (a.y * b.y + c.y), (a.z * b.z + c.z), (a.w * b.w + c.w));

    /// <summary>
    /// Returns the dot product of two vectors.
    /// </summary>
    /// <param name="a">The first vector.</param>
    /// <param name="b">The second vector.</param>
    /// <returns>The scalar dot product.</returns>
    /// <remarks>Translated to HLSL <c>dot(a, b)</c> and WGSL <c>dot(a, b)</c>.</remarks>
    public static float Dot(Float2 a, Float2 b) => a.x * b.x + a.y * b.y;

    /// <summary>
    /// Returns the Euclidean length of a vector.
    /// </summary>
    /// <param name="v">The vector.</param>
    /// <returns>The length of <paramref name="v"/>.</returns>
    /// <remarks>Translated to HLSL <c>length(v)</c> and WGSL <c>length(v)</c>.</remarks>
    public static float Length(Float2 v) => MathF.Sqrt(Dot(v, v));

    /// <summary>
    /// Returns the Euclidean distance between two points.
    /// </summary>
    /// <param name="a">The first point.</param>
    /// <param name="b">The second point.</param>
    /// <returns>The distance between the points.</returns>
    /// <remarks>Translated to HLSL <c>distance(a, b)</c> and WGSL <c>distance(a, b)</c>.</remarks>
    public static float Distance(Float2 a, Float2 b) => Length(a - b);

    /// <summary>
    /// Returns a vector with the same direction and unit length.
    /// </summary>
    /// <param name="v">The vector to normalize.</param>
    /// <returns><c>v / length(v)</c>.</returns>
    /// <remarks>Translated to HLSL <c>normalize(v)</c> and WGSL <c>normalize(v)</c>.</remarks>
    public static Float2 Normalize(Float2 v) => v * (1.0f / Length(v));

    /// <summary>
    /// Reflects an incident vector about a surface normal.
    /// </summary>
    /// <param name="i">The incident vector.</param>
    /// <param name="n">The surface normal.</param>
    /// <returns><c>i - 2 * dot(n, i) * n</c>.</returns>
    /// <remarks>Translated to HLSL <c>reflect(i, n)</c> and WGSL <c>reflect(i, n)</c>.</remarks>
    public static Float2 Reflect(Float2 i, Float2 n) => i - n * (2.0f * Dot(n, i));

    /// <summary>
    /// Returns the dot product of two vectors.
    /// </summary>
    /// <param name="a">The first vector.</param>
    /// <param name="b">The second vector.</param>
    /// <returns>The scalar dot product.</returns>
    /// <remarks>Translated to HLSL <c>dot(a, b)</c> and WGSL <c>dot(a, b)</c>.</remarks>
    public static float Dot(Float3 a, Float3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

    /// <summary>
    /// Returns the Euclidean length of a vector.
    /// </summary>
    /// <param name="v">The vector.</param>
    /// <returns>The length of <paramref name="v"/>.</returns>
    /// <remarks>Translated to HLSL <c>length(v)</c> and WGSL <c>length(v)</c>.</remarks>
    public static float Length(Float3 v) => MathF.Sqrt(Dot(v, v));

    /// <summary>
    /// Returns the Euclidean distance between two points.
    /// </summary>
    /// <param name="a">The first point.</param>
    /// <param name="b">The second point.</param>
    /// <returns>The distance between the points.</returns>
    /// <remarks>Translated to HLSL <c>distance(a, b)</c> and WGSL <c>distance(a, b)</c>.</remarks>
    public static float Distance(Float3 a, Float3 b) => Length(a - b);

    /// <summary>
    /// Returns a vector with the same direction and unit length.
    /// </summary>
    /// <param name="v">The vector to normalize.</param>
    /// <returns><c>v / length(v)</c>.</returns>
    /// <remarks>Translated to HLSL <c>normalize(v)</c> and WGSL <c>normalize(v)</c>.</remarks>
    public static Float3 Normalize(Float3 v) => v * (1.0f / Length(v));

    /// <summary>
    /// Reflects an incident vector about a surface normal.
    /// </summary>
    /// <param name="i">The incident vector.</param>
    /// <param name="n">The surface normal.</param>
    /// <returns><c>i - 2 * dot(n, i) * n</c>.</returns>
    /// <remarks>Translated to HLSL <c>reflect(i, n)</c> and WGSL <c>reflect(i, n)</c>.</remarks>
    public static Float3 Reflect(Float3 i, Float3 n) => i - n * (2.0f * Dot(n, i));

    /// <summary>
    /// Returns the dot product of two vectors.
    /// </summary>
    /// <param name="a">The first vector.</param>
    /// <param name="b">The second vector.</param>
    /// <returns>The scalar dot product.</returns>
    /// <remarks>Translated to HLSL <c>dot(a, b)</c> and WGSL <c>dot(a, b)</c>.</remarks>
    public static float Dot(Float4 a, Float4 b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

    /// <summary>
    /// Returns the Euclidean length of a vector.
    /// </summary>
    /// <param name="v">The vector.</param>
    /// <returns>The length of <paramref name="v"/>.</returns>
    /// <remarks>Translated to HLSL <c>length(v)</c> and WGSL <c>length(v)</c>.</remarks>
    public static float Length(Float4 v) => MathF.Sqrt(Dot(v, v));

    /// <summary>
    /// Returns the Euclidean distance between two points.
    /// </summary>
    /// <param name="a">The first point.</param>
    /// <param name="b">The second point.</param>
    /// <returns>The distance between the points.</returns>
    /// <remarks>Translated to HLSL <c>distance(a, b)</c> and WGSL <c>distance(a, b)</c>.</remarks>
    public static float Distance(Float4 a, Float4 b) => Length(a - b);

    /// <summary>
    /// Returns a vector with the same direction and unit length.
    /// </summary>
    /// <param name="v">The vector to normalize.</param>
    /// <returns><c>v / length(v)</c>.</returns>
    /// <remarks>Translated to HLSL <c>normalize(v)</c> and WGSL <c>normalize(v)</c>.</remarks>
    public static Float4 Normalize(Float4 v) => v * (1.0f / Length(v));

    /// <summary>
    /// Reflects an incident vector about a surface normal.
    /// </summary>
    /// <param name="i">The incident vector.</param>
    /// <param name="n">The surface normal.</param>
    /// <returns><c>i - 2 * dot(n, i) * n</c>.</returns>
    /// <remarks>Translated to HLSL <c>reflect(i, n)</c> and WGSL <c>reflect(i, n)</c>.</remarks>
    public static Float4 Reflect(Float4 i, Float4 n) => i - n * (2.0f * Dot(n, i));

    /// <summary>
    /// Returns the cross product of two three-component vectors.
    /// </summary>
    /// <param name="a">The first vector.</param>
    /// <param name="b">The second vector.</param>
    /// <returns>The cross product of <paramref name="a"/> and <paramref name="b"/>.</returns>
    /// <remarks>Translated to HLSL <c>cross(a, b)</c> and WGSL <c>cross(a, b)</c>.</remarks>
    public static Float3 Cross(Float3 a, Float3 b) => new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

    /// <summary>
    /// Reinterprets the bits of each unsigned integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static float AsFloat(uint x) => BitConverter.UInt32BitsToSingle(x);

    /// <summary>
    /// Reinterprets the bits of each signed integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static float AsFloat(int x) => BitConverter.Int32BitsToSingle(x);

    /// <summary>
    /// Reinterprets the bits of each float component as an unsigned integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asuint(x)</c> and WGSL <c>bitcast&lt;u32&gt;(x)</c>.</remarks>
    public static uint AsUInt(float x) => BitConverter.SingleToUInt32Bits(x);

    /// <summary>
    /// Reinterprets the bits of each float component as a signed integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asint(x)</c> and WGSL <c>bitcast&lt;i32&gt;(x)</c>.</remarks>
    public static int AsInt(float x) => BitConverter.SingleToInt32Bits(x);

    /// <summary>
    /// Reinterprets the bits of each unsigned integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float2 AsFloat(UInt2 x) => new(BitConverter.UInt32BitsToSingle(x.x), BitConverter.UInt32BitsToSingle(x.y));

    /// <summary>
    /// Reinterprets the bits of each signed integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float2 AsFloat(Int2 x) => new(BitConverter.Int32BitsToSingle(x.x), BitConverter.Int32BitsToSingle(x.y));

    /// <summary>
    /// Reinterprets the bits of each float component as an unsigned integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asuint(x)</c> and WGSL <c>bitcast&lt;u32&gt;(x)</c>.</remarks>
    public static UInt2 AsUInt(Float2 x) => new(BitConverter.SingleToUInt32Bits(x.x), BitConverter.SingleToUInt32Bits(x.y));

    /// <summary>
    /// Reinterprets the bits of each float component as a signed integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asint(x)</c> and WGSL <c>bitcast&lt;i32&gt;(x)</c>.</remarks>
    public static Int2 AsInt(Float2 x) => new(BitConverter.SingleToInt32Bits(x.x), BitConverter.SingleToInt32Bits(x.y));

    /// <summary>
    /// Reinterprets the bits of each unsigned integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float3 AsFloat(UInt3 x) => new(BitConverter.UInt32BitsToSingle(x.x), BitConverter.UInt32BitsToSingle(x.y), BitConverter.UInt32BitsToSingle(x.z));

    /// <summary>
    /// Reinterprets the bits of each signed integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float3 AsFloat(Int3 x) => new(BitConverter.Int32BitsToSingle(x.x), BitConverter.Int32BitsToSingle(x.y), BitConverter.Int32BitsToSingle(x.z));

    /// <summary>
    /// Reinterprets the bits of each float component as an unsigned integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asuint(x)</c> and WGSL <c>bitcast&lt;u32&gt;(x)</c>.</remarks>
    public static UInt3 AsUInt(Float3 x) => new(BitConverter.SingleToUInt32Bits(x.x), BitConverter.SingleToUInt32Bits(x.y), BitConverter.SingleToUInt32Bits(x.z));

    /// <summary>
    /// Reinterprets the bits of each float component as a signed integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asint(x)</c> and WGSL <c>bitcast&lt;i32&gt;(x)</c>.</remarks>
    public static Int3 AsInt(Float3 x) => new(BitConverter.SingleToInt32Bits(x.x), BitConverter.SingleToInt32Bits(x.y), BitConverter.SingleToInt32Bits(x.z));

    /// <summary>
    /// Reinterprets the bits of each unsigned integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float4 AsFloat(UInt4 x) => new(BitConverter.UInt32BitsToSingle(x.x), BitConverter.UInt32BitsToSingle(x.y), BitConverter.UInt32BitsToSingle(x.z), BitConverter.UInt32BitsToSingle(x.w));

    /// <summary>
    /// Reinterprets the bits of each signed integer component as a 32-bit float.
    /// </summary>
    /// <param name="x">The bits to reinterpret.</param>
    /// <returns>The reinterpreted value.</returns>
    /// <remarks>Translated to HLSL <c>asfloat(x)</c> and WGSL <c>bitcast&lt;f32&gt;(x)</c>.</remarks>
    public static Float4 AsFloat(Int4 x) => new(BitConverter.Int32BitsToSingle(x.x), BitConverter.Int32BitsToSingle(x.y), BitConverter.Int32BitsToSingle(x.z), BitConverter.Int32BitsToSingle(x.w));

    /// <summary>
    /// Reinterprets the bits of each float component as an unsigned integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asuint(x)</c> and WGSL <c>bitcast&lt;u32&gt;(x)</c>.</remarks>
    public static UInt4 AsUInt(Float4 x) => new(BitConverter.SingleToUInt32Bits(x.x), BitConverter.SingleToUInt32Bits(x.y), BitConverter.SingleToUInt32Bits(x.z), BitConverter.SingleToUInt32Bits(x.w));

    /// <summary>
    /// Reinterprets the bits of each float component as a signed integer.
    /// </summary>
    /// <param name="x">The value to reinterpret.</param>
    /// <returns>The reinterpreted bits.</returns>
    /// <remarks>Translated to HLSL <c>asint(x)</c> and WGSL <c>bitcast&lt;i32&gt;(x)</c>.</remarks>
    public static Int4 AsInt(Float4 x) => new(BitConverter.SingleToInt32Bits(x.x), BitConverter.SingleToInt32Bits(x.y), BitConverter.SingleToInt32Bits(x.z), BitConverter.SingleToInt32Bits(x.w));

    /// <summary>
    /// Selects one of two values based on a Boolean condition.
    /// </summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="condition">The condition to test.</param>
    /// <param name="whenTrue">The value returned when <paramref name="condition"/> is <see langword="true"/>.</param>
    /// <param name="whenFalse">The value returned when <paramref name="condition"/> is <see langword="false"/>.</param>
    /// <returns><paramref name="whenTrue"/> if <paramref name="condition"/> is <see langword="true"/>; otherwise, <paramref name="whenFalse"/>.</returns>
    /// <remarks>Translated to HLSL <c>(condition ? whenTrue : whenFalse)</c> and WGSL <c>select(whenFalse, whenTrue, condition)</c>. Both operands are evaluated on the GPU.</remarks>
    public static T Select<T>(bool condition, T whenTrue, T whenFalse) => condition ? whenTrue : whenFalse;

    /// <summary>
    /// Marks a resource index as potentially non-uniform across the threads of a wave.
    /// </summary>
    /// <param name="index">The resource index.</param>
    /// <returns><paramref name="index"/>, unchanged.</returns>
    /// <remarks>Translated to HLSL <c>NonUniformResourceIndex(index)</c>. WGSL has no equivalent, so the index is emitted unchanged.</remarks>
    public static uint NonUniform(uint index) => index;

    /// <summary>
    /// Discards the current pixel.
    /// </summary>
    /// <remarks>Translated to the HLSL and WGSL <c>discard</c> statement. The CPU implementation does nothing.</remarks>
    public static void Discard()
    {
    }

    /// <summary>
    /// Launches mesh shader thread groups from an amplification shader and passes them a payload.
    /// </summary>
    /// <typeparam name="T">The payload structure type.</typeparam>
    /// <param name="x">The number of thread groups in the X dimension.</param>
    /// <param name="y">The number of thread groups in the Y dimension.</param>
    /// <param name="z">The number of thread groups in the Z dimension.</param>
    /// <param name="payload">The payload, which must be a <see cref="GroupSharedAttribute"/> field.</param>
    /// <remarks>
    /// Translated to HLSL <c>DispatchMesh(x, y, z, payload)</c>. WGSL has no mesh shaders, so the generator reports <c>AIBOU010</c>.
    /// The CPU implementation does nothing.
    /// </remarks>
    public static void DispatchMesh<T>(uint x, uint y, uint z, T payload)
        where T : unmanaged
    {
    }

    /// <summary>
    /// Declares the number of vertices and primitives that the current mesh shader thread group writes.
    /// </summary>
    /// <param name="vertexCount">The number of output vertices.</param>
    /// <param name="primitiveCount">The number of output primitives.</param>
    /// <remarks>
    /// Translated to HLSL <c>SetMeshOutputCounts(vertexCount, primitiveCount)</c>. WGSL has no mesh shaders, so the generator reports
    /// <c>AIBOU010</c>. The CPU implementation does nothing.
    /// </remarks>
    public static void SetMeshOutputCounts(uint vertexCount, uint primitiveCount)
    {
    }

    /// <summary>
    /// Multiplies a row vector by a matrix.
    /// </summary>
    /// <param name="v">The row vector.</param>
    /// <param name="m">The matrix.</param>
    /// <returns>The transformed vector, where component <c>j</c> is <c>sum(v[i] * m[i][j])</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(v, m)</c> and WGSL <c>(v * m)</c>.</remarks>
    public static Float4 Mul(Float4 v, Float4x4 m) => m[0] * v.x + m[1] * v.y + m[2] * v.z + m[3] * v.w;

    /// <summary>
    /// Multiplies a matrix by a column vector.
    /// </summary>
    /// <param name="m">The matrix.</param>
    /// <param name="v">The column vector.</param>
    /// <returns>The transformed vector, where component <c>i</c> is <c>dot(m[i], v)</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(m, v)</c> and WGSL <c>(m * v)</c>.</remarks>
    public static Float4 Mul(Float4x4 m, Float4 v) => new(Dot(m[0], v), Dot(m[1], v), Dot(m[2], v), Dot(m[3], v));

    /// <summary>
    /// Multiplies two matrices.
    /// </summary>
    /// <param name="a">The left matrix.</param>
    /// <param name="b">The right matrix.</param>
    /// <returns>The matrix product, where row <c>i</c> is <c>mul(a[i], b)</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(a, b)</c> and WGSL <c>(a * b)</c>.</remarks>
    public static Float4x4 Mul(Float4x4 a, Float4x4 b) => new(Mul(a[0], b), Mul(a[1], b), Mul(a[2], b), Mul(a[3], b));

    /// <summary>
    /// Multiplies a row vector by a matrix.
    /// </summary>
    /// <param name="v">The row vector.</param>
    /// <param name="m">The matrix.</param>
    /// <returns>The transformed vector, where component <c>j</c> is <c>sum(v[i] * m[i][j])</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(v, m)</c> and WGSL <c>(v * m)</c>.</remarks>
    public static Float3 Mul(Float3 v, Float3x3 m) => m[0] * v.x + m[1] * v.y + m[2] * v.z;

    /// <summary>
    /// Multiplies a matrix by a column vector.
    /// </summary>
    /// <param name="m">The matrix.</param>
    /// <param name="v">The column vector.</param>
    /// <returns>The transformed vector, where component <c>i</c> is <c>dot(m[i], v)</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(m, v)</c> and WGSL <c>(m * v)</c>.</remarks>
    public static Float3 Mul(Float3x3 m, Float3 v) => new(Dot(m[0], v), Dot(m[1], v), Dot(m[2], v));

    /// <summary>
    /// Multiplies two matrices.
    /// </summary>
    /// <param name="a">The left matrix.</param>
    /// <param name="b">The right matrix.</param>
    /// <returns>The matrix product, where row <c>i</c> is <c>mul(a[i], b)</c>.</returns>
    /// <remarks>Translated to HLSL <c>mul(a, b)</c> and WGSL <c>(a * b)</c>.</remarks>
    public static Float3x3 Mul(Float3x3 a, Float3x3 b) => new(Mul(a[0], b), Mul(a[1], b), Mul(a[2], b));

    /// <summary>
    /// Returns the transpose of a matrix.
    /// </summary>
    /// <param name="m">The matrix to transpose.</param>
    /// <returns>The transposed matrix.</returns>
    /// <remarks>Translated to HLSL and WGSL <c>transpose(m)</c>.</remarks>
    public static Float4x4 Transpose(Float4x4 m) => new(
        new Float4(m[0].x, m[1].x, m[2].x, m[3].x),
        new Float4(m[0].y, m[1].y, m[2].y, m[3].y),
        new Float4(m[0].z, m[1].z, m[2].z, m[3].z),
        new Float4(m[0].w, m[1].w, m[2].w, m[3].w));

    /// <summary>
    /// Returns the transpose of a matrix.
    /// </summary>
    /// <param name="m">The matrix to transpose.</param>
    /// <returns>The transposed matrix.</returns>
    /// <remarks>Translated to HLSL and WGSL <c>transpose(m)</c>.</remarks>
    public static Float3x3 Transpose(Float3x3 m) => new(
        new Float3(m[0].x, m[1].x, m[2].x),
        new Float3(m[0].y, m[1].y, m[2].y),
        new Float3(m[0].z, m[1].z, m[2].z));

    private static float SmoothstepScalar(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0f, 1.0f);
        return t * t * (3.0f - 2.0f * t);
    }
}
