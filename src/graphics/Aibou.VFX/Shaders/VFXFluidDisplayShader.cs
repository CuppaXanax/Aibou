using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

/// <summary>
/// Fullscreen-triangle visualization shader rendering any <see cref="GpuVFXFluid"/> slice
/// (smoke, ink, fire blackbody, or ripples normal/specular) directly from <see cref="GpuVFXGrid.Current"/>.
/// </summary>
[AibouShader("AibouVFXFluidDisplay", LogicalPath = "VFX/Fluid/Display")]
internal static partial class VFXFluidDisplayShader
{
    internal struct DisplayConstants
    {
        public UInt4 GridAndSlice;
        public UInt4 ModeAndPad;
        public Float4 BackgroundAndExposure;
        public Float4 TintAndGain;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Uv;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static DisplayConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<Float4> Field;

    private static uint CellIndex(uint x, uint y, uint z, uint w, uint h) =>
        x + w * (y + h * z);

    private static Float4 SampleSlice(Float2 uv)
    {
        uint w = Constants.GridAndSlice.x;
        uint h = Constants.GridAndSlice.y;
        uint d = Constants.GridAndSlice.z;
        uint z = Min(Constants.GridAndSlice.w, d > 0u ? d - 1u : 0u);

        float fx = Clamp(uv.x, 0.0f, 1.0f) * (float)(w - 1u);
        float fy = Clamp(1.0f - uv.y, 0.0f, 1.0f) * (float)(h - 1u);

        uint x0 = (uint)Floor(fx);
        uint y0 = (uint)Floor(fy);
        uint x1 = Min(x0 + 1u, w - 1u);
        uint y1 = Min(y0 + 1u, h - 1u);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;

        Float4 c00 = Field[CellIndex(x0, y0, z, w, h)];
        Float4 c10 = Field[CellIndex(x1, y0, z, w, h)];
        Float4 c01 = Field[CellIndex(x0, y1, z, w, h)];
        Float4 c11 = Field[CellIndex(x1, y1, z, w, h)];
        return Lerp(Lerp(c00, c10, tx), Lerp(c01, c11, tx), ty);
    }

    private static Float3 BlackbodyRamp(float t)
    {
        float x = Saturate(t);
        Float3 c0 = new Float3(0.0f, 0.0f, 0.0f);
        Float3 c1 = new Float3(0.65f, 0.06f, 0.01f);
        Float3 c2 = new Float3(1.0f, 0.42f, 0.04f);
        Float3 c3 = new Float3(1.0f, 0.88f, 0.35f);
        Float3 c4 = new Float3(1.0f, 0.98f, 0.92f);

        if (x < 0.25f)
        {
            return Lerp(c0, c1, x * 4.0f);
        }
        if (x < 0.55f)
        {
            return Lerp(c1, c2, (x - 0.25f) / 0.30f);
        }
        if (x < 0.82f)
        {
            return Lerp(c2, c3, (x - 0.55f) / 0.27f);
        }
        return Lerp(c3, c4, (x - 0.82f) / 0.18f);
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings FluidDisplayVS([SvVertexId] uint vertexId)
    {
        float u = (float)((vertexId << 1) & 2u);
        float v = (float)(vertexId & 2u);
        Varyings o;
        o.Position = new Float4(u * 2.0f - 1.0f, 1.0f - v * 2.0f, 0.0f, 1.0f);
        o.Uv = new Float2(u, v);
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 FluidDisplayPS(Varyings input)
    {
        Float4 s = SampleSlice(input.Uv);
        Float3 bg = Constants.BackgroundAndExposure.xyz;
        float exposure = Constants.BackgroundAndExposure.w;
        Float3 tint = Constants.TintAndGain.xyz;
        float gain = Constants.TintAndGain.w;
        uint mode = Constants.ModeAndPad.x;

        Float3 color = bg;
        if (mode == 0u)
        {
            // Smoke: softly lit volumetric density with subtle warm core from temperature.
            float density = Saturate((s.x + s.y + s.z) * 0.33333334f * gain);
            Float3 smokeTint = new Float3(s.x, s.y, s.z) * tint;
            float norm = Max(Max(smokeTint.x, smokeTint.y), Max(smokeTint.z, 0.001f));
            Float3 albedo = smokeTint / norm;
            Float3 lit = albedo * (0.45f + 0.55f * (1.0f - density * 0.35f)) + new Float3(0.25f, 0.18f, 0.12f) * Saturate(s.w * 0.35f);
            color = Lerp(bg, lit, density);
        }
        else if (mode == 1u)
        {
            // Ink: vivid swirling pigment blended over light or dark fluid medium.
            float alpha = Saturate(Max(s.w, Max(s.x, Max(s.y, s.z))) * gain);
            Float3 pigment = new Float3(Saturate(s.x * gain), Saturate(s.y * gain), Saturate(s.z * gain)) * tint;
            color = Lerp(bg, pigment, alpha);
        }
        else if (mode == 2u)
        {
            // Fire: dark soot/smoke combined with blackbody emission from temperature and embers.
            float smokeAlpha = Saturate(s.z * 0.85f * gain);
            Float3 baseCol = Lerp(bg, new Float3(0.14f, 0.13f, 0.14f), smokeAlpha);
            float heat = (s.y + s.w * 0.35f) * gain * 0.65f;
            Float3 flame = BlackbodyRamp(heat) * tint * Min(heat * 1.4f, 1.8f);
            color = baseCol + flame;
        }
        else
        {
            // Ripples: deep water shading with surface normal, specular highlight, and caustic lift.
            Float3 normal = Normalize(new Float3(-s.z * gain * 6.0f, -s.w * gain * 6.0f, 1.0f));
            Float3 lightDir = Normalize(new Float3(0.45f, 0.65f, 0.61f));
            Float3 viewDir = new Float3(0.0f, 0.0f, 1.0f);
            Float3 halfVec = Normalize(lightDir + viewDir);

            float ndl = Saturate(Dot(normal, lightDir));
            float spec = Pow(Saturate(Dot(normal, halfVec)), 48.0f);
            float caustic = Saturate(s.x * gain * 1.5f + 0.5f);

            Float3 deep = bg;
            Float3 shallow = tint * (0.35f + 0.65f * ndl) * (0.75f + 0.5f * caustic);
            color = Lerp(deep, shallow, 0.65f) + new Float3(0.85f, 0.94f, 1.0f) * (spec * 1.15f);
        }

        Float3 finalRgb = new Float3(
            Saturate(color.x * exposure),
            Saturate(color.y * exposure),
            Saturate(color.z * exposure));
        return new Float4(finalRgb, 1.0f);
    }
}
