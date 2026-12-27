using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

/// <summary>
/// Pure-C# GPU compute shader injecting a smooth Gaussian emitter or impulse into a double-buffered
/// <see cref="GpuVFXGrid"/> (velocity, visual dye/smoke/fire field, or 2D ripple height).
/// </summary>
[AibouShader("AibouVFXFluidSplat", LogicalPath = "VFX/Fluid/Splat")]
internal static partial class VFXFluidSplatShader
{
    internal struct SplatConstants
    {
        public UInt4 GridAndMode;
        public Float4 CenterAndRadius;
        public Float4 Value;
        public Float4 Params;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static SplatConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> Source;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> Destination;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidSplatCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint w = Constants.GridAndMode.x;
        uint h = Constants.GridAndMode.y;
        uint d = Constants.GridAndMode.z;
        if (dtid.x >= w || dtid.y >= h || dtid.z >= d)
        {
            return;
        }

        uint idx = dtid.x + w * (dtid.y + h * dtid.z);
        Float4 current = Source[idx];

        float fx = ((float)dtid.x + 0.5f) / (float)w;
        float fy = ((float)dtid.y + 0.5f) / (float)h;
        float fz = d > 1u ? ((float)dtid.z + 0.5f) / (float)d : Constants.CenterAndRadius.z;

        float dx = fx - Constants.CenterAndRadius.x;
        float dy = (fy - Constants.CenterAndRadius.y) * ((float)h / (float)w);
        float dz = d > 1u ? (fz - Constants.CenterAndRadius.z) * ((float)d / (float)w) : 0.0f;

        float radius = Max(Constants.CenterAndRadius.w, 0.0001f);
        float distSq = dx * dx + dy * dy + dz * dz;
        float weight = Exp(-distSq / (radius * radius)) * Constants.Params.x;

        uint mode = Constants.GridAndMode.w;
        if (mode == 1u)
        {
            // Ripple height impulse: modify X only, preserve previous height (Y) and slope (ZW).
            float nextH = Clamp(current.x + Constants.Value.x * weight, -Constants.Params.y, Constants.Params.y);
            Destination[idx] = new Float4(nextH, current.y, current.z, current.w);
        }
        else
        {
            Float4 added = current + Constants.Value * weight;
            if (mode == 2u)
            {
                // Clamp non-negative visual field channels.
                float maxVal = Constants.Params.y;
                added = new Float4(
                    Clamp(added.x, 0.0f, maxVal),
                    Clamp(added.y, 0.0f, maxVal),
                    Clamp(added.z, 0.0f, maxVal),
                    Clamp(added.w, 0.0f, maxVal));
            }
            Destination[idx] = added;
        }
    }
}
