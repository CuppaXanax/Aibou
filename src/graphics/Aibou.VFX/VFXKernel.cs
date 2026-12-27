using System.Runtime.InteropServices;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.VFX;

/// <summary>Paired CPU and GPU implementations generated from one C# particle function.</summary>
public sealed class VFXKernel(GeneratedShaderModule module, ShaderProgramReference program, VFXUpdate update)
{
    private readonly VFXUpdate _update = update ?? throw new ArgumentNullException(nameof(update));

    internal void RunSlot(ref VFXParticle particle, VFXFrame frame, uint slot)
    {
        ref VFXPoint point = ref System.Runtime.CompilerServices.Unsafe.As<VFXParticle, VFXPoint>(ref particle);
        point = _update(point, frame, slot);
    }

    /// <summary>Generated module for cooking or live compilation.</summary>
    public GeneratedShaderModule Module { get; } = module ?? throw new ArgumentNullException(nameof(module));
    /// <summary>Stable compute entry.</summary>
    public ShaderProgramReference Program { get; } = program;
    /// <summary>Run the original C# function over exactly the supplied particle slots.</summary>
    public void Run(Span<VFXParticle> particles, VFXFrame frame)
    {
        frame.Count = (uint)particles.Length;
        Span<VFXPoint> points = MemoryMarshal.Cast<VFXParticle, VFXPoint>(particles);
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = _update(points[i], frame, (uint)i);
        }
    }
}
