using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.VFX;

/// <summary>Paired CPU and GPU implementations generated from one C# 2D/3D grid function.</summary>
public sealed class VFXGridKernel(GeneratedShaderModule module, ShaderProgramReference program, VFXGridUpdate update)
{
    private readonly VFXGridUpdate _update = update ?? throw new ArgumentNullException(nameof(update));

    /// <summary>Generated module for cooking or live compilation.</summary>
    public GeneratedShaderModule Module { get; } = module ?? throw new ArgumentNullException(nameof(module));

    /// <summary>Stable compute entry.</summary>
    public ShaderProgramReference Program { get; } = program;

    /// <summary>Evaluate one ping-pong step on the CPU from <paramref name="source"/> into <paramref name="destination"/> (X fastest).</summary>
    public unsafe void Run(ReadOnlySpan<Float4> source, Span<Float4> destination, int width, int height, int depth, VFXGridFrame frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        int cellCount = checked(width * height * depth);
        if (source.Length != cellCount)
        {
            throw new ArgumentException("Source length must match width * height * depth.", nameof(source));
        }
        if (destination.Length != cellCount)
        {
            throw new ArgumentException("Destination length must match width * height * depth.", nameof(destination));
        }
        if (source.Overlaps(destination))
        {
            throw new ArgumentException("Source and destination buffers must not overlap.", nameof(destination));
        }

        frame.Width = (uint)width;
        frame.Height = (uint)height;
        frame.Depth = (uint)depth;

        fixed (Float4* srcPtr = source)
        {
            using var scope = VFXGridRuntime.Push(srcPtr, width, height, depth);
            int index = 0;
            for (int z = 0; z < depth; z++)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        destination[index++] = _update(new Int3(x, y, z), frame);
                    }
                }
            }
        }
    }
}
