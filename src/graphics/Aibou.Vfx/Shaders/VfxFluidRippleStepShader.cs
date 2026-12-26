using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader advancing a 2D damped shallow-water ripple heightfield
/// (<c>X = height</c>, <c>Y = previous height</c>, <c>Z = dh/dx</c>, <c>W = dh/dy</c>).
/// </summary>
[AibouShader("AibouVfxFluidRippleStep", LogicalPath = "Vfx/Fluid/RippleStep")]
internal static partial class VfxFluidRippleStepShader
{
    internal struct RippleConstants
    {
        public UInt4 GridAndBoundary;
        public Float4 WaveParams;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static RippleConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> FieldIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> FieldOut;

    private static uint CellIndex(uint x, uint y, uint w) => x + w * y;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidRippleStepCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint w = Constants.GridAndBoundary.x;
        uint h = Constants.GridAndBoundary.y;
        uint boundary = Constants.GridAndBoundary.w;
        if (dtid.x >= w || dtid.y >= h || dtid.z >= 1u)
        {
            return;
        }

        uint idx = CellIndex(dtid.x, dtid.y, w);
        Float4 center = FieldIn[idx];
        float cur = center.x;
        float prev = center.y;

        uint xm = dtid.x > 0u ? dtid.x - 1u : 0u;
        uint xp = Min(dtid.x + 1u, w - 1u);
        uint ym = dtid.y > 0u ? dtid.y - 1u : 0u;
        uint yp = Min(dtid.y + 1u, h - 1u);

        float hL = FieldIn[CellIndex(xm, dtid.y, w)].x;
        float hR = FieldIn[CellIndex(xp, dtid.y, w)].x;
        float hD = FieldIn[CellIndex(dtid.x, ym, w)].x;
        float hU = FieldIn[CellIndex(dtid.x, yp, w)].x;

        // 8-neighbor isotropic stencil produces circular wavefronts without diamond artifacts.
        float hLD = FieldIn[CellIndex(xm, ym, w)].x;
        float hRD = FieldIn[CellIndex(xp, ym, w)].x;
        float hLU = FieldIn[CellIndex(xm, yp, w)].x;
        float hRU = FieldIn[CellIndex(xp, yp, w)].x;

        float cardinal = (hL + hR + hD + hU) * 0.25f;
        float diagonal = (hLD + hRD + hLU + hRU) * 0.25f;
        float laplacian = (cardinal * 0.8f + diagonal * 0.2f) - cur;

        float dt = Constants.WaveParams.x;
        float speed = Constants.WaveParams.y;
        float damping = Constants.WaveParams.z;

        // Clamp CFL factor so the explicit wave scheme is unconditionally stable.
        float c2 = Min(speed * speed * dt * dt, 0.45f);
        float nextH = (2.0f * cur - prev + c2 * 4.0f * laplacian) * damping;

        // Open boundary absorbs waves smoothly at the rim.
        if (boundary == 2u && (dtid.x == 0u || dtid.x == w - 1u || dtid.y == 0u || dtid.y == h - 1u))
        {
            nextH = nextH * 0.5f;
        }

        nextH = Clamp(nextH, -4.0f, 4.0f);
        float dhdx = 0.5f * (hR - hL);
        float dhdy = 0.5f * (hU - hD);

        FieldOut[idx] = new Float4(nextH, cur, dhdx, dhdy);
    }
}
