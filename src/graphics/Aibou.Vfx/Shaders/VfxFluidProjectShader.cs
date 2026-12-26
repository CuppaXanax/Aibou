using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader projecting velocity onto a divergence-free field by subtracting the
/// pressure gradient and enforcing solid-wall boundary conditions.
/// </summary>
[AibouShader("AibouVfxFluidProject", LogicalPath = "Vfx/Fluid/Project")]
internal static partial class VfxFluidProjectShader
{
    internal struct ProjectConstants
    {
        public UInt4 GridAndBoundary;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ProjectConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> VelocityIn;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<Float4> PressureIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> VelocityOut;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidProjectCS([SvDispatchThreadId] UInt3 dtid)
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
        Float3 vel = VelocityIn[idx].xyz;

        uint xm = dtid.x > 0u ? dtid.x - 1u : 0u;
        uint xp = Min(dtid.x + 1u, w - 1u);
        uint ym = dtid.y > 0u ? dtid.y - 1u : 0u;
        uint yp = Min(dtid.y + 1u, h - 1u);

        float pL = PressureIn[CellIndex(xm, dtid.y, dtid.z, w, h)].x;
        float pR = PressureIn[CellIndex(xp, dtid.y, dtid.z, w, h)].x;
        float pD = PressureIn[CellIndex(dtid.x, ym, dtid.z, w, h)].x;
        float pU = PressureIn[CellIndex(dtid.x, yp, dtid.z, w, h)].x;

        float gradZ = 0.0f;
        if (d > 1u)
        {
            uint zm = dtid.z > 0u ? dtid.z - 1u : 0u;
            uint zp = Min(dtid.z + 1u, d - 1u);
            float pB = PressureIn[CellIndex(dtid.x, dtid.y, zm, w, h)].x;
            float pF = PressureIn[CellIndex(dtid.x, dtid.y, zp, w, h)].x;
            gradZ = 0.5f * (pF - pB);
        }

        vel = vel - new Float3(0.5f * (pR - pL), 0.5f * (pU - pD), gradZ);

        // Enforce no-penetration on solid walls.
        if (boundary != 2u)
        {
            if (dtid.x == 0u || dtid.x == w - 1u)
            {
                vel = new Float3(0.0f, vel.y, vel.z);
            }
            if (dtid.y == 0u || (boundary == 0u && dtid.y == h - 1u))
            {
                vel = new Float3(vel.x, 0.0f, vel.z);
            }
            if (d > 1u && (dtid.z == 0u || dtid.z == d - 1u))
            {
                vel = new Float3(vel.x, vel.y, 0.0f);
            }
        }

        VelocityOut[idx] = new Float4(vel.x, vel.y, d > 1u ? vel.z : 0.0f, 0.0f);
    }
}
