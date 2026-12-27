namespace Aibou.Rendering.Outdoors;

/// <summary>Radial sculpt layer with an optional soft edge.</summary>
public sealed record TerrainStamp
{
    /// <summary>Creates a circular sculpt layer with an optional soft edge.</summary>
    public TerrainStamp(double x, double z, float radius, TerrainStampMode mode, float strength,
        float targetHeight = 0f, float falloff = 0f, int smoothSamples = 4)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if (!float.IsFinite(radius) || radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        if (!float.IsFinite(strength) || strength < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(strength));
        }

        if (!float.IsFinite(targetHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(targetHeight));
        }

        if (!float.IsFinite(falloff) || falloff < 0f || falloff > radius)
        {
            throw new ArgumentOutOfRangeException(nameof(falloff));
        }

        if (smoothSamples < 1 || smoothSamples > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(smoothSamples));
        }

        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        X = x;
        Z = z;
        Radius = radius;
        Mode = mode;
        Strength = strength;
        TargetHeight = targetHeight;
        Falloff = falloff;
        SmoothSamples = smoothSamples;
    }

    /// <summary>Global center X.</summary>
    public double X { get; }
    /// <summary>Global center Z.</summary>
    public double Z { get; }
    /// <summary>Stamp radius.</summary>
    public float Radius { get; }
    /// <summary>Sculpt operation.</summary>
    public TerrainStampMode Mode { get; }
    /// <summary>Operation strength.</summary>
    public float Strength { get; }
    /// <summary>Target height for flatten operations.</summary>
    public float TargetHeight { get; }
    /// <summary>Outer falloff width.</summary>
    public float Falloff { get; }
    /// <summary>Neighborhood radius divisor for smoothing.</summary>
    public int SmoothSamples { get; }

    /// <summary>Applies the stamp to an incoming height.</summary>
    public float Apply(double x, double z, float currentHeight, Func<double, double, float> sourceHeight)
    {
        double dx = x - X, dz = z - Z;
        float distance = (float)Math.Sqrt(dx * dx + dz * dz);
        if (distance >= Radius)
        {
            return currentHeight;
        }

        float edge = Falloff <= 0f ? 1f : 1f - SmoothStep(Radius - Falloff, Radius, distance);
        return Mode switch
        {
            TerrainStampMode.Raise => currentHeight + Strength * edge,
            TerrainStampMode.Lower => currentHeight - Strength * edge,
            TerrainStampMode.Flatten => float.Lerp(currentHeight, TargetHeight, Math.Clamp(Strength * edge, 0f, 1f)),
            TerrainStampMode.Smooth => float.Lerp(currentHeight, Average(x, z, sourceHeight), Math.Clamp(Strength * edge, 0f, 1f)),
            _ => throw new InvalidOperationException("Unknown terrain stamp mode.")
        };
    }

    private float Average(double x, double z, Func<double, double, float> height)
    {
        double step = Radius / SmoothSamples;
        return (height(x - step, z) + height(x + step, z) +
            height(x, z - step) + height(x, z + step)) * 0.25f;
    }

    internal static float SmoothStep(float a, float b, float value)
    {
        float t = Math.Clamp((value - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
