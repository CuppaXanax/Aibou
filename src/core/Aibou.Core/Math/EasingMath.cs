using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides standard normalized easing functions over <c>t ∈ [0, 1]</c> for animation, UI, and gameplay interpolation.
/// </summary>
public static class EasingMath
{
    /// <summary>Linear identity easing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Linear(float t) => t;

    /// <summary>Hermite smoothstep easing (<c>3t² - 2t³</c>), clamped to <c>[0, 1]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmoothStep(float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>Ken Perlin's fifth-order smootherstep easing (<c>6t⁵ - 15t⁴ + 10t³</c>), clamped to <c>[0, 1]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmootherStep(float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return t * t * t * ((t * ((t * 6f) - 15f)) + 10f);
    }

    /// <summary>Quadratic ease-in (<c>t²</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseInQuad(float t) => t * t;

    /// <summary>Quadratic ease-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseOutQuad(float t)
    {
        float inv = 1f - t;
        return 1f - (inv * inv);
    }

    /// <summary>Quadratic ease-in-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseInOutQuad(float t)
    {
        if (t < 0.5f)
        {
            return 2f * t * t;
        }

        float u = (-2f * t) + 2f;
        return 1f - (u * u * 0.5f);
    }

    /// <summary>Cubic ease-in (<c>t³</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseInCubic(float t) => t * t * t;

    /// <summary>Cubic ease-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseOutCubic(float t)
    {
        float inv = 1f - t;
        return 1f - (inv * inv * inv);
    }

    /// <summary>Cubic ease-in-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseInOutCubic(float t)
    {
        if (t < 0.5f)
        {
            return 4f * t * t * t;
        }

        float u = (-2f * t) + 2f;
        return 1f - (u * u * u * 0.5f);
    }

    /// <summary>Overshooting back ease-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + (c3 * u * u * u) + (c1 * u * u);
    }

    /// <summary>Damped spring-like elastic ease-out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EaseOutElastic(float t)
    {
        if (t <= 0f)
        {
            return 0f;
        }

        if (t >= 1f)
        {
            return 1f;
        }

        const float c4 = (2f * MathF.PI) / 3f;
        return (MathF.Pow(2f, -10f * t) * MathF.Sin(((t * 10f) - 0.75f) * c4)) + 1f;
    }
}
