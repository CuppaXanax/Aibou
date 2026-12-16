using System.Numerics;

namespace Aibou.Animation.Procedural;

/// <summary>
/// Provides exact analytic second-order damped harmonic oscillator steps for <see cref="float"/> and <see cref="Vector3"/>
/// values (such as weapon recoil, squash-and-stretch, landing bounce, and breathing sway) without heap allocations.
/// </summary>
public static class ProceduralSpringDamper
{
    /// <summary>
    /// Advances a scalar second-order spring-damper toward <paramref name="target"/> by <paramref name="deltaTimeSeconds"/>.
    /// </summary>
    /// <param name="value">Current value, updated in place.</param>
    /// <param name="velocity">Current velocity, updated in place.</param>
    /// <param name="target">Target equilibrium value.</param>
    /// <param name="angularFrequency">Natural angular frequency in radians per second (<c>&gt; 0</c>).</param>
    /// <param name="dampingRatio">
    /// Damping ratio (<c>0</c> = undamped, <c>&lt; 1</c> = underdamped bounce, <c>1</c> = critically damped, <c>&gt; 1</c> = overdamped).
    /// </param>
    /// <param name="deltaTimeSeconds">Elapsed time step in seconds.</param>
    public static void Step(
        ref float value,
        ref float velocity,
        float target,
        float angularFrequency,
        float dampingRatio,
        float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f || !float.IsFinite(deltaTimeSeconds))
        {
            return;
        }

        if (angularFrequency <= 1e-5f || !float.IsFinite(angularFrequency))
        {
            value += velocity * deltaTimeSeconds;
            return;
        }

        float zeta = MathF.Max(0f, dampingRatio);
        float omega = angularFrequency;
        float dt = deltaTimeSeconds;
        float x0 = value - target;
        float v0 = velocity;

        float x;
        float v;

        if (MathF.Abs(zeta - 1f) <= 1e-4f)
        {
            // Critically damped
            float exp = MathF.Exp(-omega * dt);
            float c1 = x0;
            float c2 = v0 + (omega * x0);
            float combined = c1 + (c2 * dt);
            x = combined * exp;
            v = (c2 - (omega * combined)) * exp;
        }
        else if (zeta < 1f)
        {
            // Underdamped
            float omegaD = omega * MathF.Sqrt(1f - (zeta * zeta));
            float exp = MathF.Exp(-zeta * omega * dt);
            (float sin, float cos) = MathF.SinCos(omegaD * dt);
            float c1 = x0;
            float c2 = (v0 + (zeta * omega * x0)) / omegaD;
            x = exp * ((c1 * cos) + (c2 * sin));
            v = exp * ((((c2 * omegaD) - (c1 * zeta * omega)) * cos) - (((c1 * omegaD) + (c2 * zeta * omega)) * sin));
        }
        else
        {
            // Overdamped
            float s = omega * MathF.Sqrt((zeta * zeta) - 1f);
            float r1 = (-zeta * omega) + s;
            float r2 = (-zeta * omega) - s;
            float c2 = ((r1 * x0) - v0) / (r1 - r2);
            float c1 = x0 - c2;
            float e1 = MathF.Exp(r1 * dt);
            float e2 = MathF.Exp(r2 * dt);
            x = (c1 * e1) + (c2 * e2);
            v = (c1 * r1 * e1) + (c2 * r2 * e2);
        }

        value = target + x;
        velocity = v;
    }

    /// <summary>
    /// Advances a 3D second-order spring-damper toward <paramref name="target"/> by <paramref name="deltaTimeSeconds"/>.
    /// </summary>
    /// <param name="value">Current vector value, updated in place.</param>
    /// <param name="velocity">Current vector velocity, updated in place.</param>
    /// <param name="target">Target equilibrium vector.</param>
    /// <param name="angularFrequency">Natural angular frequency in radians per second (<c>&gt; 0</c>).</param>
    /// <param name="dampingRatio">Damping ratio (<c>&lt; 1</c> underdamped, <c>1</c> critically damped, <c>&gt; 1</c> overdamped).</param>
    /// <param name="deltaTimeSeconds">Elapsed time step in seconds.</param>
    public static void Step(
        ref Vector3 value,
        ref Vector3 velocity,
        Vector3 target,
        float angularFrequency,
        float dampingRatio,
        float deltaTimeSeconds)
    {
        float x = value.X;
        float y = value.Y;
        float z = value.Z;
        float vx = velocity.X;
        float vy = velocity.Y;
        float vz = velocity.Z;

        Step(ref x, ref vx, target.X, angularFrequency, dampingRatio, deltaTimeSeconds);
        Step(ref y, ref vy, target.Y, angularFrequency, dampingRatio, deltaTimeSeconds);
        Step(ref z, ref vz, target.Z, angularFrequency, dampingRatio, deltaTimeSeconds);

        value = new Vector3(x, y, z);
        velocity = new Vector3(vx, vy, vz);
    }
}
