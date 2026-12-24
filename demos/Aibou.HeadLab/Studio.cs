using Aibou.Samples.Materials;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace HeadLab;

[AibouShader("HeadLab")]
internal static partial class Studio
{
    internal struct Settings
    {
        public Float4 Camera;
        public Float4 Mode;
        public Float4 Focus;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    internal static Settings C;

    [ShaderBinding(1, 0)]
    static GpuStructuredBuffer<Float4> Points;

    [ShaderBinding(1, 1)]
    static GpuTexture2D<Float4> Atlas;

    [ShaderBinding(1, 2)]
    static GpuTexture2D<Float4> Prints;

    [ShaderBinding(2, 0)]
    static GpuSampler LinearWrap;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float4 Object;
        public Float4 Normal;
        public Float4 Paint;
        public Float4 Relief;
    }

    static Float4 Profile(float kind)
    {
        if (kind == 2f)
        {
            return ClaySurface.Burnished();
        }
        if (kind == 1f || kind == 5f)
        {
            return ClaySurface.Firm();
        }
        return ClaySurface.Soft();
    }

    static Float3 MaterialPoint(Float3 p, float kind)
    {
        Float3 center = kind > 3.5f ? new Float3(0f, .61f, -.013f) : new Float3(0f, 1.117f, .15f);
        return (p - center) / .16f;
    }

    static Float3 View(Float3 p)
    {
        float z = C.Camera.x * p.z - C.Camera.y * p.x;
        return new Float3(C.Camera.x * p.x + C.Camera.y * p.z,
            Cos(C.Camera.z) * p.y - Sin(C.Camera.z) * z, Sin(C.Camera.z) * p.y + Cos(C.Camera.z) * z);
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VS([SvVertexId] uint id)
    {
        Varyings o;
        o.Object = Points[3u * id];
        o.Normal = Points[3u * id + 1u];
        o.Paint = Points[3u * id + 2u];
        Float3 rest = MaterialPoint(o.Object.xyz, o.Object.w);
        float height = 0f;
        if (C.Mode.x == 1f && o.Object.w != 3f)
        {
            height = ClaySurface.Displacement(rest, Profile(o.Object.w), (uint)C.Mode.z);
        }
        o.Relief = new Float4(rest, height);
        Float3 p = View(o.Object.xyz + o.Normal.xyz * (.16f * height) - C.Focus.xyz);
        o.Position = new Float4(p.xy * C.Camera.w, .5f - p.z * .29f, 1f);
        return o;
    }

    static float Contact(Float3 p, float kind)
    {
        Float3 q = new Float3(Abs(p.x), p.y, p.z);
        if (kind < .5f)
        {
            float eye = Length(q - new Float3(.030f, 1.19f, .204f)) - .03f;
            float nose = Length((q - new Float3(0f, 1.059f, .346f)) * new Float3(1f, 1f, 1.44f)) - .052f;
            return .58f + .42f * Smoothstep(-.004f, .031f, Min(eye, nose));
        }
        return 1f;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 PS(Varyings input)
    {
        if (C.Mode.x > 1.5f)
        {
            float e = input.Normal.w * 100f;
            Float3 cool = Lerp(new Float3(.053f, .09f, .19f), new Float3(.03f, .77f, .84f), Saturate(e * 10f));
            Float3 warm = Lerp(new Float3(1f, .81f, .205f), new Float3(.88f, .064f, .104f), Saturate((e - .25f) * 4f));
            return new Float4(Lerp(cool, warm, Smoothstep(.1f, .25f, e)), 1f);
        }
        Float3 p = input.Object.xyz;
        float kind = input.Object.w;
        Float3 baseColor = Atlas.SampleLevel(LinearWrap, input.Paint.xy, 0f).xyz;
        if (input.Paint.w > .5f)
        {
            baseColor = input.Paint.xyz;
        }
        bool clay = C.Mode.x == 1f;
        bool eye = kind > 2.5f && kind < 3.5f;
        Float3 n = Normalize(input.Normal.xyz);
        Float3 key = Normalize(new Float3(-.65f, .87f, .79f));
        Float3 fill = Normalize(new Float3(.86f, .33f, .32f));
        Float3 back = Normalize(new Float3(.93f, .42f, -.38f));
        Float3 forward = new Float3(0f, 0f, 1f);
        if (clay)
        {
            Float4 dx = Ddx(input.Relief), dy = Ddy(input.Relief);
            float footprint = Max(Length(dx.xyz), Length(dy.xyz));
            float curvature = .28f * (Length(Ddx(n)) + Length(Ddy(n))) / Max(footprint, .0001f);
            if (!eye)
            {
                Float4 profile = Profile(kind);
                uint layers = (uint)C.Mode.z;
                Float3 rest = input.Relief.xyz;
                Float3 macro = ClaySurface.DisplacedNormal(n, dx, dy);
                Float4 finish = ClaySurface.Finish(Prints, LinearWrap, rest, macro, View(macro).z,
                    footprint, profile, layers);
                finish = new Float4(View(finish.xyz), finish.w);
                Float3 tint = kind == 2f ? new Float3(.93f, .94f, .98f) : new Float3(1.14f, 1.098f, 1.034f);
                Float3 wax = ClaySurface.Shade(rest, baseColor * tint, profile, layers, finish,
                    forward, Normalize(new Float3(-.92f, .61f, .58f)), fill, back, curvature, Contact(p, kind));
                return new Float4(wax, 1f);
            }
            Float3 center = new Float3(p.x < 0f ? -.03003f : .03003f, 1.19042f, .199f);
            n = Normalize(p - center);
        }
        n = View(n);
        float diffuse = Saturate((Dot(n, key) + .28f) / 1.28f);
        float rim = Pow(Saturate(Dot(n, back)), 3f);
        float roughness = clay ? .19f : C.Mode.y;
        float gloss = Pow(Saturate(Dot(n, Normalize(key + forward))), 8f / (roughness * roughness));
        Float3 light = new Float3(.53f, .505f, .51f) + new Float3(.58f, .56f, .526f) * diffuse
            + new Float3(.21f, .223f, .256f) * Saturate(Dot(n, fill));
        Float3 color = baseColor * light + new Float3(gloss * (1f - roughness) * .35f);
        if (clay)
        {
            float edge = Pow(1f - Saturate(n.z), 2.4f);
            color += new Float3(1f, .824f, .654f) * rim * .41f;
            color += new Float3(.35f, .42f, .54f) * edge * Saturate(.35f + n.x * .5f + n.y * .58f);
            color += new Float3(.059f, .035f, .022f) * (1f - diffuse);
            color += new Float3(.82f * Smoothstep(.988f, .997f, Dot(n, Normalize(new Float3(-.23f, .31f, 1f)))));
        }
        return new Float4(color * Contact(p, kind), 1f);
    }
}
