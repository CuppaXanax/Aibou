using static Aibou.Samples.Materials.ClaySurface;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace MallowDemo;

[AibouShader("Mallow")]
internal static partial class Mallow
{
    internal struct Pose
    {
        public Float4 Motion; // height, stretch, yaw, blink
        public Float4 Build;  // radius, rounding, details, reveal
        public Float4 Pointer;
        public Float4 Lens;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    internal static Pose C;

    [ShaderBinding(1, 0)]
    static GpuTexture2D<Float4> Prints;

    [ShaderBinding(2, 0)]
    static GpuSampler LinearWrap;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Varyings o;
        o.Position = new Float4(uv * new Float2(2f, -2f) + new Float2(-1f, 1f), 0f, 1f);
        o.UV = uv;
        return o;
    }

    static Float3 Local(Float3 p)
    {
        p.y -= C.Motion.x - .26f;
        p.y /= C.Motion.y;
        p.x *= Sqrt(C.Motion.y);
        float a = C.Motion.z;
        return new Float3(p.x * Cos(a) - p.z * Sin(a), p.y, p.x * Sin(a) + p.z * Cos(a));
    }

    static float Body(Float3 p)
    {
        Float3 q = Abs(p) - C.Build.y;
        return Length(Max(q, new Float3(0f))) - C.Build.x;
    }

    internal static float Trace(Float3 origin)
    {
        float depth = 0f;
        for (int i = 0; i < 84; i++)
        {
            Float3 p = origin - new Float3(0f, 0f, depth);
            Float3 pos = Local(p);
            float d = Body(pos);
            if (Abs(d) < .065f)
            {
                d -= Displacement(pos, Soft(), All);
            }
            if (d < .0006f)
            {
                return depth;
            }
            depth += .65f * d;
            if (depth > 6f)
            {
                break;
            }
        }
        return -1f;
    }

    static float Ink(float d) => 1f - Smoothstep(-.004f, .004f, d);

    static Float3 Paint(Float3 p)
    {
        Float3 cream = new Float3(1f, .965f, .86f);
        Float3 ink = new Float3(.16f, .125f, .23f);
        Float2 f = new Float2(Abs(p.x), p.y);
        Float2 eye = f - new Float2(.294f, -.01f);
        float h = .015f + .141f * C.Motion.w;
        Float3 col = Lerp(cream, new Float3(1f, .48f, .40f), Ink(Length((f - new Float2(.4f, -.195f)) * new Float2(1f, 1.76f)) - .112f));
        col = Lerp(col, ink, Ink(Length(eye * new Float2(1f, .076f / h)) - .076f));
        col = Lerp(col, new Float3(1f), C.Motion.w * Ink(Length(eye - new Float2(.007f, .045f)) - .032f));
        float smile = Length(new Float2(Max(f.x - .091f, 0f), f.y + .291f - 3.2f * Min(.0083f, f.x * f.x)));
        col = Lerp(col, ink, Ink(smile - .017f));
        return Lerp(cream, col, C.Build.z * Smoothstep(.28f, .36f, p.z));
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 PS(Varyings input)
    {
        Float2 uv = (input.UV - new Float2(.5f)) * new Float2(3.18f, -3.18f);
        Float2 screen = uv;
        uv = uv * C.Lens.x + C.Lens.yz;
        Float3 origin = new Float3(uv, 3f);
        float t = Trace(origin);
        Float3 bg = new Float3(.02745f, .02745f, .06667f);
        float rad = Length(screen);
        float wash = Pow(Saturate(1f - rad * .64f), 2f);
        Float3 col = bg + new Float3(.39f, .25f, .77f) * wash;
        float shadow = Length((uv + new Float2(0f, 1.055f)) * new Float2(1f, 8f));
        col *= 1f - .76f * (1f - Smoothstep(.02f, .96f, shadow)) / (1f + C.Motion.x * 3f);
        if (t >= 0f)
        {
            Float3 p = Local(new Float3(uv, 3f - t));
            Float3 q = Abs(p) - C.Build.y;
            Float3 n = Normalize(Max(q, new Float3(0f)) * p / (Abs(p) + new Float3(.00001f)));
            Float3 view = new Float3(-Sin(C.Motion.z), 0f, Cos(C.Motion.z));
            Float3 key = Normalize(new Float3(-1f, .36f, .28f));
            Float3 fill = Normalize(new Float3(.85f, .31f, .46f));
            Float3 back = Normalize(new Float3(.91f, .17f, -.21f));
            Float4 finish = Finish(Prints, LinearWrap, p * .82f, n, Saturate(Dot(n, view)), .003f * C.Lens.x, Soft(), All);
            Float3 lit = Shade(p, Paint(p) * .945f, Soft(), All, finish, view, key, fill, back, .5f, 1f);
            float grid = Min(Abs(Frac(p.x * 6f) - .5f), Abs(Frac(p.y * 6f) - .5f));
            Float3 mesh = new Float3(.18f, .12f, .38f) + new Float3(.49f, .45f, .58f) * (1f - Smoothstep(.012f, .026f, grid));
            col = Lerp(mesh, lit, Smoothstep(p.y - .04f, p.y + .04f, C.Build.w));
        }
        float cursor = Length(uv - C.Pointer.xy);
        float ring = Abs(cursor - C.Pointer.z);
        col = Lerp(col, new Float3(1f, .55f, .25f), C.Pointer.w * Max(Ink(cursor - .026f), Ink(ring - .006f)));
        return new Float4(Saturate(col), 1f);
    }
}

