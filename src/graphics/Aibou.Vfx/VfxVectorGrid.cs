using System.Numerics;

namespace Aibou.Vfx;

/// <summary>Double-buffered vector field with trilinear sampling. Singleton axes are constant.</summary>
public sealed class VfxVectorGrid : IVfxField<Vector3>
{
    private Vector3[] _current;
    private Vector3[] _next;
    private bool _stepping;

    /// <summary>Allocate a uniform lattice. Origin is the world position of sample (0,0,0).</summary>
    public VfxVectorGrid(int width, int height, int depth, Vector3 origin, float spacing)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        if (!float.IsFinite(spacing) || spacing <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }
        Width = width;
        Height = height;
        Depth = depth;
        Origin = origin;
        Spacing = spacing;
        _current = new Vector3[checked(width * height * depth)];
        _next = new Vector3[_current.Length];
    }

    /// <summary>Number of X samples.</summary>
    public int Width { get; }
    /// <summary>Number of Y samples.</summary>
    public int Height { get; }
    /// <summary>Number of Z samples.</summary>
    public int Depth { get; }
    /// <summary>World-space position of the first sample.</summary>
    public Vector3 Origin { get; }
    /// <summary>World-space distance between samples.</summary>
    public float Spacing { get; }

    /// <summary>Read a sample or change it between steps.</summary>
    public Vector3 this[int x, int y, int z]
    {
        get => _current[Index(x, y, z)];
        set
        {
            EnsureIdle();
            _current[Index(x, y, z)] = value;
        }
    }

    /// <summary>Evaluate each cell against the previous grid. Publish only when every cell succeeds.</summary>
    public void Step(float deltaTime, Func<VfxVectorGrid, int, int, int, float, Vector3> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (!float.IsFinite(deltaTime) || deltaTime < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        }
        EnsureIdle();
        _stepping = true;
        try
        {
            int index = 0;
            for (int z = 0; z < Depth; z++)
            {
                for (int y = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        _next[index++] = update(this, x, y, z, deltaTime);
                    }
                }
            }
            (_current, _next) = (_next, _current);
        }
        finally
        {
            _stepping = false;
        }
    }

    /// <summary>Sample the current grid, clamping beyond its edges. Time is controlled by Step.</summary>
    public Vector3 Sample(Vector3 position, float time = 0) => SampleLocal((position - Origin) / Spacing);

    internal Vector3 SampleLocal(Vector3 p)
    {
        if (float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(p));
        }
        p = Vector3.Clamp(p, Vector3.Zero, new Vector3(Width - 1, Height - 1, Depth - 1));
        int x = Math.Min((int)p.X, Width - 1);
        int y = Math.Min((int)p.Y, Height - 1);
        int z = Math.Min((int)p.Z, Depth - 1);
        int x1 = Math.Min(x + 1, Width - 1);
        int y1 = Math.Min(y + 1, Height - 1);
        int z1 = Math.Min(z + 1, Depth - 1);
        float u = p.X - x, v = p.Y - y;
        Vector3 a = Vector3.Lerp(this[x, y, z], this[x1, y, z], u);
        Vector3 b = Vector3.Lerp(this[x, y1, z], this[x1, y1, z], u);
        Vector3 c = Vector3.Lerp(this[x, y, z1], this[x1, y, z1], u);
        Vector3 d = Vector3.Lerp(this[x, y1, z1], this[x1, y1, z1], u);
        return Vector3.Lerp(Vector3.Lerp(a, b, v), Vector3.Lerp(c, d, v), p.Z - z);
    }

    private int Index(int x, int y, int z)
    {
        if ((uint)x >= (uint)Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }
        if ((uint)z >= (uint)Depth)
        {
            throw new ArgumentOutOfRangeException(nameof(z));
        }
        return (z * Height + y) * Width + x;
    }

    private void EnsureIdle()
    {
        if (_stepping)
        {
            throw new InvalidOperationException("The source grid is read-only during a step.");
        }
    }
}
