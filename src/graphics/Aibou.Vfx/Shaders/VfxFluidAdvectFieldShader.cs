using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader performing semi-Lagrangian advection, dissipation, and optional visual
/// fire combustion/radiative cooling on a visual fluid <see cref="GpuVfxGrid"/>.
/// </summary>
[AibouShader("AibouVfxFluidAdvectField", LogicalPath = "Vfx/Fluid/AdvectField")]
internal static partial class VfxFluidAdvectFieldShader
{
    internal struct AdvectFieldConstants
    {
        public UInt4 GridAndKind;
        public Float4 DissipationAndBoundary;
        public Float4 CombustionParams;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static AdvectFieldConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> VelocityIn;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<Float4> FieldIn;

    [ShaderBinding(1, 0)]
    private static GpuRwStructuredBuffer<Float4> FieldOut;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    private static Float4 SampleField(float px, float py, float pz, uint w, uint h, uint d)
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

        Float4 c000 = FieldIn[CellIndex(x0, y0, z0, w, h)];
        Float4 c100 = FieldIn[CellIndex(x1, y0, z0, w, h)];
        Float4 c010 = FieldIn[CellIndex(x0, y1, z0, w, h)];
        Float4 c110 = FieldIn[CellIndex(x1, y1, z0, w, h)];
        Float4 z0Val = Lerp(Lerp(c000, c100, tx), Lerp(c010, c110, tx), ty);

        if (d <= 1u)
        {
            return z0Val;
        }

        Float4 c001 = FieldIn[CellIndex(x0, y0, z1, w, h)];
        Float4 c101 = FieldIn[CellIndex(x1, y0, z1, w, h)];
        Float4 c011 = FieldIn[CellIndex(x0, y1, z1, w, h)];
        Float4 c111 = FieldIn[CellIndex(x1, y1, z1, w, h)];
        Float4 z1Val = Lerp(Lerp(c001, c101, tx), Lerp(c011, c111, tx), ty);
        return Lerp(z0Val, z1Val, tz);
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void FluidAdvectFieldCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint w = Constants.GridAndKind.x;
        uint h = Constants.GridAndKind.y;
        uint d = Constants.GridAndKind.z;
        uint kind = Constants.GridAndKind.w;
        if (dtid.x >= w || dtid.y >= h || dtid.z >= d)
        {
            return;
        }

        uint idx = CellIndex(dtid.x, dtid.y, dtid.z, w, h);
        Float4 vel = VelocityIn[idx];
        float dt = Constants.DissipationAndBoundary.x;

        float bx = (float)dtid.x - vel.x * dt;
        float by = (float)dtid.y - vel.y * dt;
        float bz = d > 1u ? (float)dtid.z - vel.z * dt : 0.0f;

        Float4 sample = SampleField(bx, by, bz, w, h, d);
        float fieldDecay = 1.0f / (1.0f + Constants.DissipationAndBoundary.y * dt);
        float tempDecay = 1.0f / (1.0f + Constants.DissipationAndBoundary.z * dt);

        Float4 result;
        if (kind == 0u)
        {
            // Smoke: rgb = density, w = temperature.
            result = new Float4(
                Max(0.0f, sample.x * fieldDecay),
                Max(0.0f, sample.y * fieldDecay),
                Max(0.0f, sample.z * fieldDecay),
                Max(0.0f, sample.w * tempDecay));
        }
        else if (kind == 1u)
        {
            // Ink: rgb = pigment, w = density.
            result = new Float4(
                Max(0.0f, sample.x * fieldDecay),
                Max(0.0f, sample.y * fieldDecay),
                Max(0.0f, sample.z * fieldDecay),
                Max(0.0f, sample.w * fieldDecay));
        }
        else
        {
            // Fire: x = fuel, y = temperature, z = smoke, w = ember glow.
            float fuel = Max(0.0f, sample.x);
            float temp = Max(0.0f, sample.y);
            float smoke = Max(0.0f, sample.z);
            float ember = Max(0.0f, sample.w);

            float burnRate = Constants.CombustionParams.x;
            float ignition = Constants.CombustionParams.y;
            float smokeYield = Constants.CombustionParams.z;
            float cooling = Constants.CombustionParams.w;

            if (fuel > 0.001f && temp > ignition)
            {
                float burned = Min(fuel, fuel * burnRate * dt);
                fuel = fuel - burned;
                temp = temp + burned * 2.2f;
                smoke = smoke + burned * smokeYield;
                ember = Max(ember, burned * 4.0f);
            }

            temp = Max(0.0f, temp * tempDecay - cooling * dt * temp * temp * 0.25f);
            smoke = Max(0.0f, smoke * fieldDecay);
            ember = Max(0.0f, ember * tempDecay);
            fuel = Max(0.0f, fuel * fieldDecay);

            result = new Float4(fuel, Min(temp, 4.0f), Min(smoke, 4.0f), Min(ember, 4.0f));
        }

        // Open boundary fade on outermost outflow edges.
        float boundary = Constants.DissipationAndBoundary.w;
        if ((boundary > 1.5f && (dtid.x == 0u || dtid.x == w - 1u || dtid.y == 0u || dtid.y == h - 1u)) ||
            (boundary > 0.5f && boundary < 1.5f && dtid.y == h - 1u))
        {
            result = result * 0.5f;
        }

        FieldOut[idx] = result;
    }
}
