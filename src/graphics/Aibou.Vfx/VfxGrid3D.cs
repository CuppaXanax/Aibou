using System.Numerics;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>A row-major 3D float4 field suitable for upload as an SRV; X is the fastest-varying axis.</summary>
public sealed class VfxGrid3D
{
    private readonly Float4[] _values;

    /// <summary>Creates an immutable 3D field whose origin is the world position of sample (0,0,0).</summary>
    public VfxGrid3D(int width, int height, int depth, Vector3 origin, float spacing, ReadOnlySpan<Float4> values)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        if (!float.IsFinite(spacing) || spacing <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }
        int count = checked(width * height * depth);
        if (values.Length != count)
        {
            throw new ArgumentException("The field data must contain width × height × depth float4 values.", nameof(values));
        }

        Width = width;
        Height = height;
        Depth = depth;
        Origin = origin;
        Spacing = spacing;
        _values = values.ToArray();
    }

    /// <summary>Number of samples on X.</summary>
    public int Width { get; }
    /// <summary>Number of samples on Y.</summary>
    public int Height { get; }
    /// <summary>Number of samples on Z.</summary>
    public int Depth { get; }
    /// <summary>World position of sample (0,0,0).</summary>
    public Vector3 Origin { get; }
    /// <summary>World distance between adjacent samples.</summary>
    public float Spacing { get; }
    /// <summary>Read a grid element; X varies fastest, followed by Y and then Z.</summary>
    public Float4 this[int x, int y, int z] => _values[Index(x, y, z)];

    /// <summary>Trilinearly samples the field in world space, clamping positions to the grid bounds.</summary>
    public Float4 Sample(Vector3 worldPosition)
    {
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(worldPosition));
        }
        Vector3 p = Vector3.Clamp((worldPosition - Origin) / Spacing, Vector3.Zero,
            new Vector3(Width - 1, Height - 1, Depth - 1));
        int x = (int)p.X, y = (int)p.Y, z = (int)p.Z;
        int x1 = Math.Min(x + 1, Width - 1), y1 = Math.Min(y + 1, Height - 1), z1 = Math.Min(z + 1, Depth - 1);
        float u = p.X - x, v = p.Y - y, w = p.Z - z;
        Float4 a = Lerp(this[x, y, z], this[x1, y, z], u);
        Float4 b = Lerp(this[x, y1, z], this[x1, y1, z], u);
        Float4 c = Lerp(this[x, y, z1], this[x1, y, z1], u);
        Float4 d = Lerp(this[x, y1, z1], this[x1, y1, z1], u);
        return Lerp(Lerp(a, b, v), Lerp(c, d, v), w);
    }

    /// <summary>Uploads this field as a tightly packed read-only structured-buffer SRV.</summary>
    public GpuVfxGrid3D Upload(IRhiDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return new GpuVfxGrid3D(device, this, _values);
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
        return checked((z * Height + y) * Width + x);
    }

    private static Float4 Lerp(Float4 a, Float4 b, float t) => a + (b - a) * t;
}
