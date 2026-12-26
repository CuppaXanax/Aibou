using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>A spherical local reflection environment with linear HDR upper and lower hemisphere radiance.</summary>
public readonly record struct ReflectionProbe(Vector3 Center, float Radius, Vector3 Upper, Vector3 Lower)
{
    /// <summary>Maximum local environments evaluated per view.</summary>
    public const int MaxCount = 16;

    internal void Validate()
    {
        if (!(Radius > 0f) || !float.IsFinite(Radius) || !float.IsFinite(Center.LengthSquared()) ||
            !float.IsFinite(Upper.LengthSquared() + Lower.LengthSquared()) ||
            Vector3.Min(Upper, Vector3.Zero) != Vector3.Zero || Vector3.Min(Lower, Vector3.Zero) != Vector3.Zero)
        {
            throw new ArgumentException("Reflection probes require a finite center, positive radius and finite nonnegative radiance.");
        }
    }
}
