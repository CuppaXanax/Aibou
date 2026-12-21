using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace ClayFace;

[AibouShader("Sprout", Targets = ShaderTargets.Hlsl)]
internal static partial class Face
{
    internal struct Pose
    {
        public Float4 View;
        public Float4 Eyes;
        public Float4 A0, D0, A1, D1, A2, D2, A3, D3;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    internal static Pose C;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings FaceVS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Varyings o;
        o.Position = new Float4(uv * new Float2(2f, -2f) + new Float2(-1f, 1f), 0f, 1f);
        o.UV = uv;
        return o;
    }

    internal static Float3 Local(Float3 p) =>
        new Float3(C.View.x * p.x - C.View.y * p.z, p.y, C.View.y * p.x + C.View.x * p.z);

    // Invert a tapered stretch along the drag segment, not just a displacement at its tip.
    static Float3 Pull(Float3 p, Float4 a, Float4 d)
    {
        if (a.w <= 0f)
        {
            return p;
        }
        Float3 q = p - a.xyz;
        float len = Max(Length(d.xyz), .0001f);
        Float3 axis = len <= .0001f ? new Float3(0f, 0f, 1f) : d.xyz / len;
        float u = Dot(q, axis);
        float t = Saturate((u + a.w) / (len + a.w));
        Float3 radial = q - axis * Clamp(u, 0f, len);
        float falloff = Saturate(1f - Dot(radial, radial) / (a.w * a.w));
        float weight = t * falloff * falloff * (3f - 2f * falloff);
        Float3 r = q - d.xyz * weight;
        float angle = d.w * weight;
        return a.xyz + r * Cos(angle) + Cross(axis, r) * Sin(angle) + axis * Dot(axis, r) * (1f - Cos(angle));
    }

    static Float3 Rest(Float3 p)
    {
        p = Pull(p, C.A3, C.D3);
        p = Pull(p, C.A2, C.D2);
        p = Pull(p, C.A1, C.D1);
        return Pull(p, C.A0, C.D0);
    }

    static float SmoothUnion(float a, float b, float k)
    {
        float h = Saturate(.5f + .5f * (b - a) / k);
        return Lerp(b, a, h) - k * h * (1f - h);
    }

    static float SmoothSubtract(float a, float b, float k) => -SmoothUnion(-a, b, k);

    static float Egg(Float3 p, Float3 radius) =>
        (Length(p / radius) - 1f) * Min(radius.x, Min(radius.y, radius.z));

    static Float2 Join(Float2 surface, float dist, float material, float k)
    {
        return new Float2(SmoothUnion(surface.x, dist, k), dist < surface.x ? material : surface.y);
    }

    // Sprout, a marmalade seed pup. Return distance and the winning pigment together.
    static Float2 Map(Float3 pos)
    {
        Float3 p = Rest(pos);
        Float3 m = new Float3(Abs(p.x), p.y, p.z);
        float skull = Egg(p - new Float3(0f, .03f, 0f), new Float3(.96f, .97f, .82f));
        float jaw = Egg(p - new Float3(0f, -.49f, .15f), new Float3(.81f, .56f, .72f));
        float cheek = Length(m - new Float3(.56f, -.29f, .36f)) - .445f;
        float skin = SmoothUnion(SmoothUnion(skull, jaw, .24f), cheek, .21f);
        Float3 snout = p - new Float3(0f, -.435f, .67f);
        float muzzle = Egg(snout, new Float3(.695f, .478f, .349f));
        Float2 s = Join(new Float2(skin, 1f), muzzle, 2f, .09f);
        Float3 lip = p - new Float3(0f, -.565f + .82f * p.x * p.x, .975f - .53f * p.x * p.x);
        float mouth = Egg(lip, new Float3(.47f, .148f, .21f));
        s = new Float2(SmoothSubtract(s.x, mouth, .024f), -mouth > s.x ? 3f : s.y);
        s = Join(s, Egg(p - new Float3(0f, -.656f, .852f), new Float3(.243f, .104f, .102f)), 4f, .012f);
        Float3 ear = m - new Float3(1.05f, .052f, -.03f);
        ear.x += ear.y * .315f;
        ear.z += .27f * ear.y;
        s = Join(s, Egg(ear, new Float3(.342f - .084f * ear.y, .707f, .337f)), 5f, .085f);
        s = Join(s, Egg(ear - new Float3(.05f, -.18f, .242f), new Float3(.226f, .42f, .113f)), 4f, .032f);
        Float3 leaf = p - new Float3(.175f, 1.104f, .02f);
        leaf.y -= .57f * leaf.x;
        s = Join(s, Egg(leaf, new Float3(.356f, .159f, .182f)), 6f, .055f);
        Float3 bud = p - new Float3(-.186f, 1.043f, .071f);
        bud.y += .49f * bud.x;
        s = Join(s, Egg(bud, new Float3(.28f, .129f, .171f)), 7f, .05f);
        Float3 eye = m - new Float3(.342f, .192f, .724f);
        float open = C.Eyes.z;
        float white = Egg(eye, new Float3(.242f, .307f, .213f));
        float lid = Abs(eye.y + .65f * eye.x * eye.x) - .31f * open;
        s = Join(s, -SmoothUnion(-white, -lid, .033f), open < .12f ? 9f : 8f, .022f);
        Float3 brow = m - new Float3(.397f, .591f - .07f * (1f - open), .588f);
        brow.y += 1.75f * brow.x * brow.x + .23f * brow.x;
        brow.z += .49f * brow.x;
        s = Join(s, Egg(brow, new Float3(.207f, .066f, .08f)), 5f, .016f);
        Float3 berry = p - new Float3(0f, -.127f, 1.011f);
        s = Join(s, Egg(berry, new Float3(.352f, .269f, .296f)), 10f, .064f);
        return s;
    }

    internal static Float2 Trace(Float3 origin, Float3 ray)
    {
        float travel = 0f;
        for (int i = 0; i < 128; i++)
        {
            Float2 sampleHit = Map(origin + ray * travel);
            if (sampleHit.x < .0014f)
            {
                return new Float2(travel, sampleHit.y);
            }
            travel += sampleHit.x * C.View.w;
            if (travel > 9f)
            {
                break;
            }
        }
        return new Float2(0f, 0f);
    }

    static Float3 Normal(Float3 p)
    {
        Float2 k = new Float2(.0025f, -.0025f);
        return Normalize(k.xyy * Map(p + k.xyy).x + k.yyx * Map(p + k.yyx).x
            + k.yxy * Map(p + k.yxy).x + k.xxx * Map(p + k.xxx).x);
    }

    static float Occlusion(Float3 p, Float3 n)
    {
        float total = 0f;
        float weight = 1f;
        for (int i = 1; i <= 5; i++)
        {
            float h = .045f * (float)i;
            total += weight * Max(0f, h - Map(p + n * h).x);
            weight *= .68f;
        }
        return Clamp(1f - total * 1.9f, .45f, 1f);
    }

    static float Shadow(Float3 p, Float3 light)
    {
        float shade = 1f;
        float t = .025f;
        for (int i = 0; i < 22; i++)
        {
            float h = Map(p + light * t).x;
            shade = Min(shade, 9f * h / t);
            t += Clamp(h, .012f, .18f);
            if (shade < .02f || t > 1.6f)
            {
                break;
            }
        }
        return Saturate(shade);
    }

    static Float3 Paint(Float3 p, float id)
    {
        Float3 ink = new Float3(.115f, .061f, .18f);
        if (id == 2f)
        {
            return new Float3(1f, .874f, .63f);
        }
        if (id == 3f)
        {
            return new Float3(.285f, .043f, .139f);
        }
        if (id == 4f)
        {
            return new Float3(1f, .36f, .456f);
        }
        if (id == 5f)
        {
            return new Float3(.365f, .152f, .264f);
        }
        if (id == 6f)
        {
            return new Float3(.17f, .83f, .57f);
        }
        if (id == 7f)
        {
            return new Float3(.641f, .917f, .275f);
        }
        if (id == 9f)
        {
            return ink;
        }
        if (id == 10f)
        {
            return new Float3(.973f, .123f, .291f);
        }
        if (id == 8f)
        {
            Float2 pupil = p.xy - new Float2(p.x < 0f ? -.314f : .314f, .177f) - C.Eyes.xy;
            float r = Length(pupil);
            if (Length(pupil - new Float2(-.042f, .056f)) < .039f)
            {
                return new Float3(1f);
            }
            if (Length(pupil - new Float2(.046f, -.044f)) < .016f)
            {
                return new Float3(1f);
            }
            if (r < .103f)
            {
                return ink;
            }
            if (r < .139f)
            {
                return new Float3(.083f, .426f, .437f);
            }
            if (r < .149f)
            {
                return ink;
            }
            return new Float3(1f, .993f, .935f);
        }
        Float2 spot = new Float2(Abs(p.x) - .72f, p.y + .258f);
        if (p.z > .55f && Length(spot * new Float2(1f, 1.45f)) < .164f)
        {
            if (Length(spot - new Float2(.058f, .019f)) < .026f || Length(spot + new Float2(.032f, .012f)) < .021f)
            {
                return new Float3(1f, .864f, .52f);
            }
            return new Float3(1f, .373f, .316f);
        }
        return new Float3(1f, .655f, .193f);
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 FacePS(Varyings input)
    {
        Float2 uv = (input.UV - new Float2(.5f)) * new Float2(5.688889f, -3.2f);
        Float3 origin = Local(new Float3(uv, 4.5f));
        Float3 ray = Local(new Float3(0f, 0f, -1f));
        Float2 hit = Trace(origin, ray);
        if (hit.y == 0f)
        {
            float fade = Saturate(.16f * Dot(uv, uv) - .145f * uv.y);
            Float3 bg = Lerp(new Float3(.354f, .815f, .849f), new Float3(.112f, .133f, .372f), fade);
            float dots = Length(Frac(uv * 6f) - new Float2(.5f));
            bg += new Float3(.047f * (1f - Smoothstep(.04f, .066f, dots)));
            float shade = Length((uv + new Float2(0f, 1.231f)) * new Float2(.89f, 8f));
            return new Float4(bg * (.73f + .27f * Smoothstep(.02f, 1f, shade)), 1f);
        }
        Float3 p = origin + ray * hit.x;
        Float3 rest = Rest(p);
        Float3 n = Normal(p);
        Float3 light = Local(Normalize(new Float3(-.54f, .83f, .74f)));
        float ao = Occlusion(p, n);
        float shadow = Shadow(p + n * .011f, light);
        Float3 pigment = Paint(rest, hit.y);
        bool glass = hit.y == 8f || hit.y == 10f;
        float gloss = glass ? .59f : .123f;
        float power = glass ? 91f : 27f;
        if (C.View.z == 1f && hit.y != 8f)
        {
            Float3 stamp = rest + new Float3(.025f * Sin(C.Eyes.w), .04f * Cos(C.Eyes.w), 0f);
            Float3 ridges = Sin(stamp * 113f + Sin(stamp.zxy * 14f) * 5f);
            n = Normalize(n + ridges * .068f);
            pigment *= .986f + .033f * ridges.y;
            power = 13f;
            gloss = .086f;
        }
        float rim = Pow(1f - Saturate(Dot(n, -ray)), 2.7f);
        float diffuse = Saturate(.32f + .68f * Dot(n, light));
        Float3 color = pigment * (.58f + diffuse * (.16f + .34f * shadow)) * ao;
        color += new Float3(.23f, .43f, .52f) * rim * ao;
        if (C.View.z == 2f && hit.y != 8f)
        {
            float transmission = Saturate(1f - 2.8f * Abs(Map(p - light * .24f).x));
            color = color * .65f + pigment * pigment * (.34f + .22f * transmission);
            color += new Float3(.17f, .67f, .51f) * (rim + .14f * transmission);
            power = 64f;
            gloss = .81f;
        }
        float spec = Pow(Saturate(Dot(n, Normalize(light - ray))), power);
        color += new Float3(gloss * spec * shadow);
        return new Float4(Saturate(color), 1f);
    }
}
