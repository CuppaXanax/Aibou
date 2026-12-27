using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader performing semi-Lagrangian velocity self-advection, thermal buoyancy,
/// density settling, vorticity confinement, and ambient wind on a <see cref="GpuVfxGrid"/>.
/// </summary>
[AibouShader("AibouVfxFluidAdvectVelocity", LogicalPath = "Vfx/Fluid/AdvectVelocity")]
internal static partial class VfxFluidAdvectVelocityShader
{
    internal struct AdvectVelocityConstants
    {
        public UInt4 GridAndBoundary;
        public Float4 SimParams;
        public Float4 VorticityAndKind;
        public Float4 Wind;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static AdvectVelocityConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> VelocityIn;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<Float4> FieldIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> VelocityOut;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    private static Float4 SampleVelocity(float px, float py, float pz, uint w, uint h, uint d)
    {
        float cx = Clamp(px, 0.0f, (float)(w - 1u));
        float cy = Clamp(py, 0.0f, (float)(h - 1u));
        float cz = Clamp(pz, 0.0f, (float)(d - 1u));

        uint x0 = (uint)Floor(cx);
        uint y0 = (uint)Floor(cy);
        uint z0 = (uint)Floor(cz);
        uint x1 = Min(x0 + 1u, w - 1u);
        uint y1 = Min(y0 + 1u, h - 1u);
        uint z1 = Min(z0 + 1u, d - 1u);

        float tx = cx - (float)x0;
        float ty = cy - (float)y0;
        float tz = cz - (float)z0;

        Float4 c000 = VelocityIn[CellIndex(x0, y0, z0, w, h)];
        Float4 c100 = VelocityIn[CellIndex(x1, y0, z0, w, h)];
        Float4 c010 = VelocityIn[CellIndex(x0, y1, z0, w, h)];
        Float4 c110 = VelocityIn[CellIndex(x1, y1, z0, w, h)];
        Float4 z0Val = Lerp(Lerp(c000, c100, tx), Lerp(c010, c110, tx), ty);

        if (d <= 1u)
        {
            return z0Val;
        }

        Float4 c001 = VelocityIn[CellIndex(x0, y0, z1, w, h)];
        Float4 c101 = VelocityIn[CellIndex(x1, y0, z1, w, h)];
        Float4 c011 = VelocityIn[CellIndex(x0, y1, z1, w, h)];
        Float4 c111 = VelocityIn[CellIndex(x1, y1, z1, w, h)];
        Float4 z1Val = Lerp(Lerp(c001, c101, tx), Lerp(c011, c111, tx), ty);
        return Lerp(z0Val, z1Val, tz);
    }

    private static float CurlZ(uint x, uint y, uint z, uint w, uint h)
    {
        uint xm = x > 0u ? x - 1u : 0u;
        uint xp = Min(x + 1u, w - 1u);
        uint ym = y > 0u ? y - 1u : 0u;
        uint yp = Min(y + 1u, h - 1u);
        float vyR = VelocityIn[CellIndex(xp, y, z, w, h)].y;
        float vyL = VelocityIn[CellIndex(xm, y, z, w, h)].y;
        float vxU = VelocityIn[CellIndex(x, yp, z, w, h)].x;
        float vxD = VelocityIn[CellIndex(x, ym, z, w, h)].x;
        return 0.5f * ((vyR - vyL) - (vxU - vxD));
    }

    private static Float3 Curl(uint x, uint y, uint z, uint w, uint h, uint d)
    {
        Float3 dx = VelocityIn[CellIndex(Min(x + 1u, w - 1u), y, z, w, h)].xyz -
            VelocityIn[CellIndex(x > 0u ? x - 1u : 0u, y, z, w, h)].xyz;
        Float3 dy = VelocityIn[CellIndex(x, Min(y + 1u, h - 1u), z, w, h)].xyz -
            VelocityIn[CellIndex(x, y > 0u ? y - 1u : 0u, z, w, h)].xyz;
        Float3 dz = VelocityIn[CellIndex(x, y, Min(z + 1u, d - 1u), w, h)].xyz -
            VelocityIn[CellIndex(x, y, z > 0u ? z - 1u : 0u, w, h)].xyz;
        return new Float3(dy.z - dz.y, dz.x - dx.z, dx.y - dy.x) * 0.5f;
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidAdvectVelocityCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint w = Constants.GridAndBoundary.x;
        uint h = Constants.GridAndBoundary.y;
        uint d = Constants.GridAndBoundary.z;
        if (dtid.x >= w || dtid.y >= h || dtid.z >= d)
        {
            return;
        }

        uint idx = CellIndex(dtid.x, dtid.y, dtid.z, w, h);
        Float4 curVel = VelocityIn[idx];
        float dt = Constants.SimParams.x;

        float bx = (float)dtid.x - curVel.x * dt;
        float by = (float)dtid.y - curVel.y * dt;
        float bz = d > 1u ? (float)dtid.z - curVel.z * dt : 0.0f;

        Float3 vel = SampleVelocity(bx, by, bz, w, h, d).xyz;
        float decay = 1.0f / (1.0f + Constants.SimParams.y * dt);
        vel = vel * decay;

        // Buoyancy and gravity from the visual field.
        Float4 field = FieldIn[idx];
        float buoyancy = Constants.SimParams.z;
        float gravity = Constants.SimParams.w;
        float kind = Constants.VorticityAndKind.y;
        float fy = 0.0f;
        if (kind < 0.5f)
        {
            // Smoke: rgb = density, w = temperature.
            float density = (field.x + field.y + field.z) * 0.33333334f;
            float temp = field.w;
            fy = buoyancy * temp - gravity * density;
        }
        else if (kind < 1.5f)
        {
            // Ink: w = dye density.
            fy = -gravity * field.w;
        }
        else
        {
            // Fire: y = temperature, z = smoke.
            fy = buoyancy * field.y - gravity * field.z;
        }

        vel = vel + new Float3(Constants.Wind.x, Constants.Wind.y + fy, Constants.Wind.z) * dt;

        float vort = Constants.VorticityAndKind.x;
        if (vort > 0.0f && d > 1u)
        {
            uint x = dtid.x;
            uint y = dtid.y;
            uint z = dtid.z;
            Float3 gradient = new Float3(
                Length(Curl(Min(x + 1u, w - 1u), y, z, w, h, d)) - Length(Curl(x > 0u ? x - 1u : 0u, y, z, w, h, d)),
                Length(Curl(x, Min(y + 1u, h - 1u), z, w, h, d)) - Length(Curl(x, y > 0u ? y - 1u : 0u, z, w, h, d)),
                Length(Curl(x, y, Min(z + 1u, d - 1u), w, h, d)) - Length(Curl(x, y, z > 0u ? z - 1u : 0u, w, h, d)));
            Float3 direction = gradient / Sqrt(Dot(gradient, gradient) + 0.00001f);
            vel += Cross(direction, Curl(x, y, z, w, h, d)) * (vort * dt);
        }
        else if (vort > 0.0f)
        {
            uint xm = dtid.x > 0u ? dtid.x - 1u : 0u;
            uint xp = Min(dtid.x + 1u, w - 1u);
            uint ym = dtid.y > 0u ? dtid.y - 1u : 0u;
            uint yp = Min(dtid.y + 1u, h - 1u);

            float cL = Abs(CurlZ(xm, dtid.y, dtid.z, w, h));
            float cR = Abs(CurlZ(xp, dtid.y, dtid.z, w, h));
            float cD = Abs(CurlZ(dtid.x, ym, dtid.z, w, h));
            float cU = Abs(CurlZ(dtid.x, yp, dtid.z, w, h));
            float cC = CurlZ(dtid.x, dtid.y, dtid.z, w, h);

            Float2 grad = new Float2(cR - cL, cU - cD);
            float len = Sqrt(Dot(grad, grad) + 0.00001f);
            Float2 n = grad / len;
            vel = vel + new Float3(n.y * cC, -n.x * cC, 0.0f) * (vort * dt);
        }

        VelocityOut[idx] = new Float4(vel.x, vel.y, d > 1u ? vel.z : 0.0f, 0.0f);
    }
}
