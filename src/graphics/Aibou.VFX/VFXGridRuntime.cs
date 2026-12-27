using System.ComponentModel;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Thread-local source grid access backing CPU evaluation of generated <see cref="AibouGridAttribute"/> kernels.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static unsafe class VFXGridRuntime
{
    private static readonly ThreadLocal<ActiveGrid> Active = new();

    /// <summary>Read a cell from the active source grid, clamping coordinates to the grid bounds.</summary>
    public static Float4 Read(int x, int y, int z)
    {
        ActiveGrid grid = Active.Value;
        if (grid.Data is null)
        {
            throw new InvalidOperationException("Grid Read can only be called during VFXGridKernel execution.");
        }
        return ReadCore(grid.Data, grid.Width, grid.Height, grid.Depth, x, y, z);
    }

    /// <summary>Trilinearly sample the active source grid in cell-index coordinates, clamping to the grid bounds.</summary>
    public static Float4 Sample(Float3 coord)
    {
        ActiveGrid grid = Active.Value;
        if (grid.Data is null)
        {
            throw new InvalidOperationException("Grid Sample can only be called during VFXGridKernel execution.");
        }
        return SampleCore(grid.Data, grid.Width, grid.Height, grid.Depth, coord);
    }

    internal static Float4 ReadCore(Float4* data, int width, int height, int depth, int x, int y, int z)
    {
        int cx = ShaderMath.Clamp(x, 0, width - 1);
        int cy = ShaderMath.Clamp(y, 0, height - 1);
        int cz = ShaderMath.Clamp(z, 0, depth - 1);
        return data[(cz * height + cy) * width + cx];
    }

    internal static Float4 SampleCore(Float4* data, int width, int height, int depth, Float3 coord)
    {
        Float3 maxCoord = new Float3((float)(uint)(width - 1), (float)(uint)(height - 1), (float)(uint)(depth - 1));
        Float3 p = ShaderMath.Clamp(coord, new Float3(0.0f, 0.0f, 0.0f), maxCoord);
        int x0 = (int)ShaderMath.Floor(p.x);
        int y0 = (int)ShaderMath.Floor(p.y);
        int z0 = (int)ShaderMath.Floor(p.z);
        float fx = p.x - (float)x0;
        float fy = p.y - (float)y0;
        float fz = p.z - (float)z0;
        Float4 c00 = ShaderMath.Lerp(ReadCore(data, width, height, depth, x0, y0, z0), ReadCore(data, width, height, depth, x0 + 1, y0, z0), fx);
        Float4 c10 = ShaderMath.Lerp(ReadCore(data, width, height, depth, x0, y0 + 1, z0), ReadCore(data, width, height, depth, x0 + 1, y0 + 1, z0), fx);
        Float4 c01 = ShaderMath.Lerp(ReadCore(data, width, height, depth, x0, y0, z0 + 1), ReadCore(data, width, height, depth, x0 + 1, y0, z0 + 1), fx);
        Float4 c11 = ShaderMath.Lerp(ReadCore(data, width, height, depth, x0, y0 + 1, z0 + 1), ReadCore(data, width, height, depth, x0 + 1, y0 + 1, z0 + 1), fx);
        Float4 c0 = ShaderMath.Lerp(c00, c10, fy);
        Float4 c1 = ShaderMath.Lerp(c01, c11, fy);
        return ShaderMath.Lerp(c0, c1, fz);
    }

    internal static Scope Push(Float4* data, int width, int height, int depth)
    {
        ActiveGrid previous = Active.Value;
        Active.Value = new ActiveGrid(data, width, height, depth);
        return new Scope(previous);
    }

    internal readonly ref struct Scope(ActiveGrid previous)
    {
        private readonly ActiveGrid _previous = previous;

        public void Dispose() => Active.Value = _previous;
    }

    internal readonly struct ActiveGrid(Float4* data, int width, int height, int depth)
    {
        public readonly Float4* Data = data;
        public readonly int Width = width;
        public readonly int Height = height;
        public readonly int Depth = depth;
    }
}
