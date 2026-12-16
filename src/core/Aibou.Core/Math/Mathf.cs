using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides scalar gameplay math utilities for single-precision and double-precision floating-point values.
/// All angular quantities are expressed in radians, and time-dependent helpers accept an explicit delta time.
/// </summary>
public static class Mathf
{
    /// <summary>Default single-precision floating-point comparison tolerance (<c>1e-5f</c>).</summary>
    public const float DefaultEpsilon = 1e-5f;

    /// <summary>Default double-precision floating-point comparison tolerance (<c>1e-12</c>).</summary>
    public const double DefaultDoubleEpsilon = 1e-12;

    /// <summary>Degrees-to-radians conversion constant (<c>π / 180</c>).</summary>
    public const float Deg2Rad = MathF.PI / 180f;

    /// <summary>Radians-to-degrees conversion constant (<c>180 / π</c>).</summary>
    public const float Rad2Deg = 180f / MathF.PI;

    /// <summary>Double-precision degrees-to-radians conversion constant (<c>π / 180</c>).</summary>
    public const double Deg2RadDouble = System.Math.PI / 180.0;

    /// <summary>Double-precision radians-to-degrees conversion constant (<c>180 / π</c>).</summary>
    public const double Rad2DegDouble = 180.0 / System.Math.PI;

    /// <summary>Returns <see langword="true"/> if <paramref name="value"/> is within <paramref name="epsilon"/> of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNearlyZero(float value, float epsilon = DefaultEpsilon) =>
        MathF.Abs(value) <= epsilon;

    /// <summary>Returns <see langword="true"/> if <paramref name="value"/> is within <paramref name="epsilon"/> of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNearlyZero(double value, double epsilon = DefaultDoubleEpsilon) =>
        System.Math.Abs(value) <= epsilon;

    /// <summary>Returns <see langword="true"/> if <paramref name="a"/> and <paramref name="b"/> differ by at most <paramref name="epsilon"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool NearlyEquals(float a, float b, float epsilon = DefaultEpsilon) =>
        MathF.Abs(a - b) <= epsilon;

    /// <summary>Returns <see langword="true"/> if <paramref name="a"/> and <paramref name="b"/> differ by at most <paramref name="epsilon"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool NearlyEquals(double a, double b, double epsilon = DefaultDoubleEpsilon) =>
        System.Math.Abs(a - b) <= epsilon;

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float MoveTowards(float current, float target, float maxDelta)
    {
        if (maxDelta <= 0f)
        {
            return current;
        }

        float delta = target - current;
        if (MathF.Abs(delta) <= maxDelta)
        {
            return target;
        }

        return current + MathF.CopySign(maxDelta, delta);
    }

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double MoveTowards(double current, double target, double maxDelta)
    {
        if (maxDelta <= 0.0)
        {
            return current;
        }

        double delta = target - current;
        if (System.Math.Abs(delta) <= maxDelta)
        {
            return target;
        }

        return current + System.Math.CopySign(maxDelta, delta);
    }

    /// <summary>
    /// Gradually changes <paramref name="current"/> toward <paramref name="target"/> using a critically damped spring
    /// with explicit <paramref name="currentVelocity"/>, <paramref name="smoothTime"/>, <paramref name="maxSpeed"/>, and <paramref name="deltaTime"/>.
    /// </summary>
    public static float SmoothDamp(
        float current,
        float target,
        ref float currentVelocity,
        float smoothTime,
        float maxSpeed,
        float deltaTime)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return current;
        }

        smoothTime = MathF.Max(0.0001f, smoothTime);
        float omega = 2f / smoothTime;
        float x = omega * deltaTime;
        float exp = 1f / (1f + x + (0.48f * x * x) + (0.235f * x * x * x));

        float change = current - target;
        float originalTarget = target;

        float maxChange = maxSpeed * smoothTime;
        if (float.IsFinite(maxChange) && maxChange >= 0f)
        {
            change = System.Math.Clamp(change, -maxChange, maxChange);
        }

        target = current - change;
        float temp = (currentVelocity + (omega * change)) * deltaTime;
        currentVelocity = (currentVelocity - (omega * temp)) * exp;
        float output = target + ((change + temp) * exp);

        if ((originalTarget - current > 0f) == (output > originalTarget))
        {
            output = originalTarget;
            currentVelocity = (output - originalTarget) / deltaTime;
        }

        return output;
    }

    /// <summary>
    /// Gradually changes <paramref name="current"/> toward <paramref name="target"/> using a critically damped spring
    /// with explicit <paramref name="currentVelocity"/>, <paramref name="smoothTime"/>, <paramref name="maxSpeed"/>, and <paramref name="deltaTime"/>.
    /// </summary>
    public static double SmoothDamp(
        double current,
        double target,
        ref double currentVelocity,
        double smoothTime,
        double maxSpeed,
        double deltaTime)
    {
        if (deltaTime <= 0.0 || !double.IsFinite(deltaTime))
        {
            return current;
        }

        smoothTime = System.Math.Max(0.0001, smoothTime);
        double omega = 2.0 / smoothTime;
        double x = omega * deltaTime;
        double exp = 1.0 / (1.0 + x + (0.48 * x * x) + (0.235 * x * x * x));

        double change = current - target;
        double originalTarget = target;

        double maxChange = maxSpeed * smoothTime;
        if (double.IsFinite(maxChange) && maxChange >= 0.0)
        {
            change = System.Math.Clamp(change, -maxChange, maxChange);
        }

        target = current - change;
        double temp = (currentVelocity + (omega * change)) * deltaTime;
        currentVelocity = (currentVelocity - (omega * temp)) * exp;
        double output = target + ((change + temp) * exp);

        if ((originalTarget - current > 0.0) == (output > originalTarget))
        {
            output = originalTarget;
            currentVelocity = (output - originalTarget) / deltaTime;
        }

        return output;
    }

    /// <summary>
    /// Computes the clamped normalized parameter <c>[0, 1]</c> that produces <paramref name="value"/>
    /// when linearly interpolated between <paramref name="a"/> and <paramref name="b"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float InverseLerp(float a, float b, float value)
    {
        if (NearlyEquals(a, b))
        {
            return 0f;
        }

        return System.Math.Clamp((value - a) / (b - a), 0f, 1f);
    }

    /// <summary>
    /// Computes the clamped normalized parameter <c>[0, 1]</c> that produces <paramref name="value"/>
    /// when linearly interpolated between <paramref name="a"/> and <paramref name="b"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double InverseLerp(double a, double b, double value)
    {
        if (NearlyEquals(a, b))
        {
            return 0.0;
        }

        return System.Math.Clamp((value - a) / (b - a), 0.0, 1.0);
    }

    /// <summary>
    /// Linearly remaps <paramref name="value"/> from the input range <c>[inMin, inMax]</c>
    /// to the output range <c>[outMin, outMax]</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Remap(float value, float inMin, float inMax, float outMin, float outMax)
    {
        if (NearlyEquals(inMin, inMax))
        {
            return outMin;
        }

        float t = (value - inMin) / (inMax - inMin);
        return outMin + ((outMax - outMin) * t);
    }

    /// <summary>
    /// Linearly remaps <paramref name="value"/> from the input range <c>[inMin, inMax]</c>
    /// to the output range <c>[outMin, outMax]</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Remap(double value, double inMin, double inMax, double outMin, double outMax)
    {
        if (NearlyEquals(inMin, inMax))
        {
            return outMin;
        }

        double t = (value - inMin) / (inMax - inMin);
        return outMin + ((outMax - outMin) * t);
    }

    /// <summary>Wraps <paramref name="value"/> into the interval <c>[0, length)</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Repeat(float value, float length)
    {
        if (length <= 0f || !float.IsFinite(length))
        {
            return 0f;
        }

        float wrapped = value - (MathF.Floor(value / length) * length);
        return wrapped >= length ? 0f : wrapped;
    }

    /// <summary>Wraps <paramref name="value"/> into the interval <c>[0, length)</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Repeat(double value, double length)
    {
        if (length <= 0.0 || !double.IsFinite(length))
        {
            return 0.0;
        }

        double wrapped = value - (System.Math.Floor(value / length) * length);
        return wrapped >= length ? 0.0 : wrapped;
    }

    /// <summary>Oscillates <paramref name="value"/> back and forth across <c>[0, length]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float PingPong(float value, float length)
    {
        if (length <= 0f || !float.IsFinite(length))
        {
            return 0f;
        }

        float t = Repeat(value, length * 2f);
        return length - MathF.Abs(t - length);
    }

    /// <summary>Oscillates <paramref name="value"/> back and forth across <c>[0, length]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double PingPong(double value, double length)
    {
        if (length <= 0.0 || !double.IsFinite(length))
        {
            return 0.0;
        }

        double t = Repeat(value, length * 2.0);
        return length - System.Math.Abs(t - length);
    }

    /// <summary>Wraps an angle in radians into the canonical interval <c>(-π, π]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float WrapAngleRadians(float radians)
    {
        float wrapped = Repeat(radians + MathF.PI, MathF.Tau) - MathF.PI;
        return wrapped <= -MathF.PI ? MathF.PI : wrapped;
    }

    /// <summary>Wraps an angle in radians into the canonical interval <c>(-π, π]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double WrapAngleRadians(double radians)
    {
        double wrapped = Repeat(radians + System.Math.PI, System.Math.Tau) - System.Math.PI;
        return wrapped <= -System.Math.PI ? System.Math.PI : wrapped;
    }

    /// <summary>Returns the shortest signed angular difference in radians from <paramref name="current"/> to <paramref name="target"/> in <c>(-π, π]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DeltaAngleRadians(float current, float target) =>
        WrapAngleRadians(target - current);

    /// <summary>Returns the shortest signed angular difference in radians from <paramref name="current"/> to <paramref name="target"/> in <c>(-π, π]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double DeltaAngleRadians(double current, double target) =>
        WrapAngleRadians(target - current);

    /// <summary>Moves angle <paramref name="current"/> toward <paramref name="target"/> along the shortest arc by at most <paramref name="maxRadiansDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float MoveTowardsAngleRadians(float current, float target, float maxRadiansDelta)
    {
        if (maxRadiansDelta <= 0f)
        {
            return current;
        }

        float delta = DeltaAngleRadians(current, target);
        if (MathF.Abs(delta) <= maxRadiansDelta)
        {
            return target;
        }

        return MoveTowards(current, current + delta, maxRadiansDelta);
    }

    /// <summary>Moves angle <paramref name="current"/> toward <paramref name="target"/> along the shortest arc by at most <paramref name="maxRadiansDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double MoveTowardsAngleRadians(double current, double target, double maxRadiansDelta)
    {
        if (maxRadiansDelta <= 0.0)
        {
            return current;
        }

        double delta = DeltaAngleRadians(current, target);
        if (System.Math.Abs(delta) <= maxRadiansDelta)
        {
            return target;
        }

        return MoveTowards(current, current + delta, maxRadiansDelta);
    }
}
