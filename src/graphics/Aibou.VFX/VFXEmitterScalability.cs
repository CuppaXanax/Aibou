using System.Numerics;

namespace Aibou.VFX;

/// <summary>Distance and visibility policy for a registered VFX emitter.</summary>
public sealed class VFXEmitterScalability
{
    private const int MaximumLodBand = 2;
    private const int FrustumPlaneCount = 6;

    /// <summary>Emitter bounds center in world space.</summary>
    public Vector3 Center { get; set; }

    /// <summary>Emitter bounds radius in world units.</summary>
    public float Radius { get; set; } = 1f;

    /// <summary>Maximum visible distance; non-positive disables the distance limit.</summary>
    public float MaxDrawDistance { get; set; }

    /// <summary>Distance thresholds, in ascending order, selecting the matching LOD band.</summary>
    public float[] LodDistances { get; set; } = [];

    /// <summary>Emission-rate multipliers for the near, middle, and far bands.</summary>
    public float[] EmissionRateScales { get; set; } = [1f, 0.5f, 0.25f];

    /// <summary>Particle-budget multipliers for the near, middle, and far bands.</summary>
    public float[] ParticleBudgetScales { get; set; } = [1f, 0.5f, 0.25f];

    /// <summary>Ribbon segment strides for the near, middle, and far bands.</summary>
    public int[] RibbonSegmentSteps { get; set; } = [1, 2, 4];

    /// <summary>Returns visibility and the distance-selected tier for a world-space view.</summary>
    public VFXScalabilityResult Evaluate(Vector3 cameraPosition, in Matrix4x4 viewProjection)
    {
        float radius = float.IsFinite(Radius) ? MathF.Max(0f, Radius) : 0f;
        Vector3 delta = Center - cameraPosition;
        float distanceSquared = delta.LengthSquared();
        float distance = MathF.Sqrt(distanceSquared);
        int tier = 0;
        float[] distances = LodDistances;
        while (tier < distances.Length && distance >= distances[tier])
        {
            tier++;
        }

        int band = Math.Min(tier, MaximumLodBand);
        float rate = GetScale(EmissionRateScales, band);
        float budget = GetScale(ParticleBudgetScales, band);
        int segmentStep = GetSegmentStep(band);
        bool beyondRange = MaxDrawDistance > 0f && distance - radius > MaxDrawDistance;
        bool outsideFrustum = !IntersectsFrustum(Center, radius, in viewProjection);
        return new VFXScalabilityResult(!beyondRange && !outsideFrustum, tier, rate, budget, segmentStep, distance);
    }

    private static float GetScale(float[] values, int band) =>
        values.Length == 0 ? 1f : Math.Clamp(values[Math.Min(band, values.Length - 1)], 0f, 1f);

    private int GetSegmentStep(int band) =>
        RibbonSegmentSteps.Length == 0 ? 1 : Math.Max(1, RibbonSegmentSteps[Math.Min(band, RibbonSegmentSteps.Length - 1)]);

    private static bool IntersectsFrustum(Vector3 center, float radius, in Matrix4x4 m)
    {
        Span<Vector4> planes = stackalloc Vector4[FrustumPlaneCount]
        {
            new(m.M14 + m.M11, m.M24 + m.M21, m.M34 + m.M31, m.M44 + m.M41),
            new(m.M14 - m.M11, m.M24 - m.M21, m.M34 - m.M31, m.M44 - m.M41),
            new(m.M14 + m.M12, m.M24 + m.M22, m.M34 + m.M32, m.M44 + m.M42),
            new(m.M14 - m.M12, m.M24 - m.M22, m.M34 - m.M32, m.M44 - m.M42),
            new(m.M13, m.M23, m.M33, m.M43),
            new(m.M14 - m.M13, m.M24 - m.M23, m.M34 - m.M33, m.M44 - m.M43)
        };

        foreach (Vector4 plane in planes)
        {
            float length = new Vector3(plane.X, plane.Y, plane.Z).Length();
            if (length > 1e-6f && Vector3.Dot(new Vector3(plane.X, plane.Y, plane.Z), center) + plane.W < -radius * length)
            {
                return false;
            }
        }
        return true;
    }
}
