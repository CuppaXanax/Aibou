using System.Runtime.InteropServices;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Vfx;

/// <summary>Paired CPU and GPU implementations generated from one C# particle function.</summary>
public sealed class VfxKernel(GeneratedShaderModule module, ShaderProgramReference program, VfxUpdate update)
{
    /// <summary>Generated module for cooking or live compilation.</summary>
    public GeneratedShaderModule Module { get; } = module ?? throw new ArgumentNullException(nameof(module));
    /// <summary>Stable compute entry.</summary>
    public ShaderProgramReference Program { get; } = program;
    /// <summary>Run the original C# function over exactly the supplied particle slots.</summary>
    public void Run(Span<VfxParticle> particles, VfxFrame frame)
    {
        frame.Count = (uint)particles.Length;
        Span<VfxPoint> points = MemoryMarshal.Cast<VfxParticle, VfxPoint>(particles);
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = update(points[i], frame, (uint)i);
        }
    }
}
