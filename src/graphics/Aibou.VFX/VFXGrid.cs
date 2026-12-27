using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Double-buffered 2D/3D CPU grid storing one <see cref="Float4"/> per cell (X fastest) for ping-pong kernel evaluation.</summary>
public sealed class VFXGrid
{
    private Float4[] _current;
    private Float4[] _next;

    /// <summary>Allocate a zero-initialized 2D or 3D grid.</summary>
    public VFXGrid(int width, int height, int depth = 1)
        : this(width, height, depth, default)
    {
    }

    /// <summary>Allocate a 2D or 3D grid with optional initial cell values (X fastest).</summary>
    public VFXGrid(int width, int height, int depth, ReadOnlySpan<Float4> initial)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        int cellCount = checked(width * height * depth);
        if (!initial.IsEmpty && initial.Length != cellCount)
        {
            throw new ArgumentException("Initial data length must match width * height * depth.", nameof(initial));
        }

        Width = width;
        Height = height;
        Depth = depth;
        _current = new Float4[cellCount];
        _next = new Float4[cellCount];
        if (!initial.IsEmpty)
        {
            initial.CopyTo(_current);
        }
    }

    /// <summary>Number of X cells.</summary>
    public int Width { get; }

    /// <summary>Number of Y cells.</summary>
    public int Height { get; }

    /// <summary>Number of Z cells (1 for 2D grids).</summary>
    public int Depth { get; }

    /// <summary>Total number of cells.</summary>
    public int Count => _current.Length;

    /// <summary>Read-only view of the current grid buffer (X fastest).</summary>
    public ReadOnlySpan<Float4> Current => _current;

    /// <summary>Read or write a cell in the current buffer.</summary>
    public Float4 this[int x, int y, int z = 0]
    {
        get => _current[Index(x, y, z)];
        set => _current[Index(x, y, z)] = value;
    }

    /// <summary>Trilinearly sample the current buffer in cell-index coordinates, clamping to the grid bounds.</summary>
    public unsafe Float4 Sample(Float3 coord)
    {
        fixed (Float4* ptr = _current)
        {
            return VFXGridRuntime.SampleCore(ptr, Width, Height, Depth, coord);
        }
    }

    /// <summary>Evaluate <paramref name="kernel"/> for one or more ping-pong steps, advancing <see cref="VFXGridFrame.Time"/> by <see cref="VFXGridFrame.DeltaTime"/> each step.</summary>
    public void Step(VFXGridKernel kernel, VFXGridFrame frame, int steps = 1)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        for (int i = 0; i < steps; i++)
        {
            VFXGridFrame stepFrame = frame;
            stepFrame.Time = frame.Time + i * frame.DeltaTime;
            kernel.Run(_current, _next, Width, Height, Depth, stepFrame);
            (_current, _next) = (_next, _current);
        }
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
}
