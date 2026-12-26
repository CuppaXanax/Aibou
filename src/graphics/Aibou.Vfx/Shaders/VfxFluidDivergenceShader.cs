using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader computing velocity divergence and warm-starting pressure into a
/// <see cref="GpuVfxGrid"/> (<c>X = pressure</c>, <c>Y = divergence</c>).
/// </summary>
[AibouShader("AibouVfxFluidDivergence", LogicalPath = "Vfx/Fluid/Divergence")]
internal static partial class VfxFluidDivergenceShader
{
    internal struct DivergenceConstants
    {
        public UInt4 GridAndBoundary;
        public Float4 Params;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static DivergenceConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> VelocityIn;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<Float4> PressureIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> PressureOut;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidDivergenceCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint w = Constants.GridAndBoundary.x;
        uint h = Constants.GridAndBoundary.y;
        uint d = Constants.GridAndBoundary.z;
        uint boundary = Constants.GridAndBoundary.w;
        if (dtid.x >= w || dtid.y >= h || dtid.z >= d)
        {
            return;
        }

        uint idx = CellIndex(dtid.x, dtid.y, dtid.z, w, h);
        Float4 centerVel = VelocityIn[idx];

        uint xm = dtid.x > 0u ? dtid.x - 1u : 0u;
        uint xp = Min(dtid.x + 1u, w - 1u);
        uint ym = dtid.y > 0u ? dtid.y - 1u : 0u;
        uint yp = Min(dtid.y + 1u, h - 1u);

        float vL = dtid.x == 0u && boundary != 2u ? -centerVel.x : VelocityIn[CellIndex(xm, dtid.y, dtid.z, w, h)].x;
        float vR = dtid.x == w - 1u && boundary != 2u ? -centerVel.x : VelocityIn[CellIndex(xp, dtid.y, dtid.z, w, h)].x;
        float vD = dtid.y == 0u && boundary != 2u ? -centerVel.y : VelocityIn[CellIndex(dtid.x, ym, dtid.z, w, h)].y;
        float vU = dtid.y == h - 1u && boundary == 0u ? -centerVel.y : VelocityIn[CellIndex(dtid.x, yp, dtid.z, w, h)].y;

        float div = 0.5f * ((vR - vL) + (vU - vD));

        if (d > 1u)
        {
            uint zm = dtid.z > 0u ? dtid.z - 1u : 0u;
            uint zp = Min(dtid.z + 1u, d - 1u);
            float vB = dtid.z == 0u && boundary != 2u ? -centerVel.z : VelocityIn[CellIndex(dtid.x, dtid.y, zm, w, h)].z;
            float vF = dtid.z == d - 1u && boundary != 2u ? -centerVel.z : VelocityIn[CellIndex(dtid.x, dtid.y, zp, w, h)].z;
            div = div + 0.5f * (vF - vB);
        }

        float warmPressure = PressureIn[idx].x * Constants.Params.x;
        PressureOut[idx] = new Float4(warmPressure, div, 0.0f, 0.0f);
    }
}
