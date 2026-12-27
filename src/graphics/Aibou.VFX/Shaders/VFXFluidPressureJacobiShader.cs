using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

/// <summary>
/// Pure-C# GPU compute shader running one Jacobi relaxation iteration for the Poisson pressure
/// equation on a <see cref="GpuVFXGrid"/> (<c>X = pressure</c>, <c>Y = divergence</c>).
/// </summary>
[AibouShader("AibouVFXFluidPressureJacobi", LogicalPath = "VFX/Fluid/PressureJacobi")]
internal static partial class VFXFluidPressureJacobiShader
{
    internal struct PressureConstants
    {
        public UInt4 GridAndBoundary;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static PressureConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> PressureIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> PressureOut;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidPressureJacobiCS([SvDispatchThreadId] UInt3 dtid)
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
        Float4 center = PressureIn[idx];
        float div = center.y;

        // Open edges use Dirichlet p = 0 so plumes vent cleanly.
        bool isOpenEdge =
            (boundary == 2u && (dtid.x == 0u || dtid.x == w - 1u || dtid.y == 0u || dtid.y == h - 1u || (d > 1u && (dtid.z == 0u || dtid.z == d - 1u)))) ||
            (boundary == 1u && dtid.y == h - 1u);
        if (isOpenEdge)
        {
            PressureOut[idx] = new Float4(0.0f, div, 0.0f, 0.0f);
            return;
        }

        uint xm = dtid.x > 0u ? dtid.x - 1u : 0u;
        uint xp = Min(dtid.x + 1u, w - 1u);
        uint ym = dtid.y > 0u ? dtid.y - 1u : 0u;
        uint yp = Min(dtid.y + 1u, h - 1u);

        float sum =
            PressureIn[CellIndex(xm, dtid.y, dtid.z, w, h)].x +
            PressureIn[CellIndex(xp, dtid.y, dtid.z, w, h)].x +
            PressureIn[CellIndex(dtid.x, ym, dtid.z, w, h)].x +
            PressureIn[CellIndex(dtid.x, yp, dtid.z, w, h)].x;

        float pNew;
        if (d > 1u)
        {
            uint zm = dtid.z > 0u ? dtid.z - 1u : 0u;
            uint zp = Min(dtid.z + 1u, d - 1u);
            sum = sum +
                PressureIn[CellIndex(dtid.x, dtid.y, zm, w, h)].x +
                PressureIn[CellIndex(dtid.x, dtid.y, zp, w, h)].x;
            pNew = (sum - div) * 0.16666667f;
        }
        else
        {
            pNew = (sum - div) * 0.25f;
        }

        PressureOut[idx] = new Float4(pNew, div, 0.0f, 0.0f);
    }
}
