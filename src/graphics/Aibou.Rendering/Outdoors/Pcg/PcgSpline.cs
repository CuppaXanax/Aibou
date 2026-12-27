using System.Numerics;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Immutable polyline or Catmull-Rom path with global double-precision XZ coordinates.</summary>
public sealed class PcgSpline
{
    private readonly Vector3[] _points;
    private readonly float[] _cumulative;

    /// <summary>Creates a polyline or sampled Catmull-Rom spline.</summary>
    /// <param name="points">Global control points.</param>
    /// <param name="catmullRom">Whether to interpolate smoothly between control points.</param>
    /// <param name="subdivisionsPerSegment">Approximation subdivisions for each curved segment.</param>
    public PcgSpline(IEnumerable<Vector3> points, bool catmullRom = false, int subdivisionsPerSegment = 12)
    {
        ArgumentNullException.ThrowIfNull(points);
        _points = points.ToArray();
        if (_points.Length < 2 || _points.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)))
        {
            throw new ArgumentException("A spline requires at least two finite points.", nameof(points));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(subdivisionsPerSegment);

        IsCatmullRom = catmullRom;
        SubdivisionsPerSegment = subdivisionsPerSegment;

        int segmentCount = _points.Length - 1;
        int sampleCount = catmullRom ? checked(segmentCount * subdivisionsPerSegment + 1) : _points.Length;
        _cumulative = new float[sampleCount];
        Vector3 previous = EvaluateRaw(0f);
        float length = 0f;
        for (int i = 1; i < sampleCount; i++)
        {
            Vector3 next = EvaluateRaw((float)i / (sampleCount - 1));
            length += Vector3.Distance(previous, next);
            _cumulative[i] = length;
            previous = next;
        }
        if (!float.IsFinite(length) || length <= 1e-6f)
        {
            throw new ArgumentException("A spline must have nonzero length.", nameof(points));
        }

        Length = length;
    }

    /// <summary>Number of authored control points.</summary>
    public int PointCount => _points.Length;
    /// <summary>Whether this path uses Catmull-Rom interpolation.</summary>
    public bool IsCatmullRom { get; }
    /// <summary>Curve approximation subdivisions per control-point segment.</summary>
    public int SubdivisionsPerSegment { get; }
    /// <summary>Approximate path length in world units.</summary>
    public float Length { get; }
    /// <summary>Minimum global X extent.</summary>
    public double BoundsMinX => _points.Min(point => point.X);
    /// <summary>Minimum global Z extent.</summary>
    public double BoundsMinZ => _points.Min(point => point.Z);
    /// <summary>Maximum global X extent.</summary>
    public double BoundsMaxX => _points.Max(point => point.X);
    /// <summary>Maximum global Z extent.</summary>
    public double BoundsMaxZ => _points.Max(point => point.Z);

    /// <summary>Samples the path at an approximate arc-length distance.</summary>
    public Vector3 Sample(float distance)
    {
        float d = Math.Clamp(distance, 0f, Length);
        int low = 0, high = _cumulative.Length - 1;
        while (low < high)
        {
            int middle = (low + high) >> 1;
            if (_cumulative[middle] < d)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        int upper = Math.Clamp(low, 1, _cumulative.Length - 1);
        int lower = upper - 1;
        float span = _cumulative[upper] - _cumulative[lower];
        float t = span > 1e-6f ? (d - _cumulative[lower]) / span : 0f;
        float a = (float)lower / (_cumulative.Length - 1);
        float b = (float)upper / (_cumulative.Length - 1);
        return EvaluateRaw(float.Lerp(a, b, t));
    }

    /// <summary>Returns the minimum horizontal distance to the sampled path.</summary>
    public float Distance(double x, double z)
    {
        float min = float.PositiveInfinity;
        for (int i = 1; i < _cumulative.Length; i++)
        {
            Vector3 a = EvaluateRaw((float)(i - 1) / (_cumulative.Length - 1));
            Vector3 b = EvaluateRaw((float)i / (_cumulative.Length - 1));
            double dx = b.X - a.X, dz = b.Z - a.Z;
            double lengthSquared = dx * dx + dz * dz;
            double t = lengthSquared > 1e-12 ? Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / lengthSquared, 0d, 1d) : 0d;
            double ex = x - (a.X + t * dx), ez = z - (a.Z + t * dz);
            min = Math.Min(min, (float)Math.Sqrt(ex * ex + ez * ez));
        }
        return min;
    }

    private Vector3 EvaluateRaw(float t)
    {
        float segmentPosition = Math.Clamp(t, 0f, 1f) * (_points.Length - 1);
        int segment = Math.Min((int)segmentPosition, _points.Length - 2);
        float local = segmentPosition - segment;
        if (!IsCatmullRom)
        {
            return Vector3.Lerp(_points[segment], _points[segment + 1], local);
        }

        Vector3 p0 = _points[Math.Max(0, segment - 1)];
        Vector3 p1 = _points[segment];
        Vector3 p2 = _points[segment + 1];
        Vector3 p3 = _points[Math.Min(_points.Length - 1, segment + 2)];
        float t2 = local * local, t3 = t2 * local;
        return 0.5f * ((2f * p1) + (-p0 + p2) * local +
            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
            (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}
