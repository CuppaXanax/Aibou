using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace ClayFace;

[AibouShader("Sprout")]
internal static partial class Face
{
    internal struct Pose
    {
        public Float4 View;
        public Float4 Eyes;
        public Float4 A0, D0, A1, D1, A2, D2, A3, D3;
        public Float4 Lab, Studio;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    internal static Pose C;

    [ShaderBinding(1, 0)]
    static GpuTexture2D<Float4> Impressions;

    [ShaderBinding(2, 0)]
    static GpuSampler LinearWrap;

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
        float eyeDistance = -SmoothUnion(-white, -lid, .033f);
        s = Join(s, eyeDistance, open < .12f ? 9f : 8f, .022f);
        Float3 brow = m - new Float3(.397f, .591f - .07f * (1f - open), .588f);
        brow.y += 1.75f * brow.x * brow.x + .23f * brow.x;
        brow.z += .49f * brow.x;
        s = Join(s, Egg(brow, new Float3(.207f, .066f, .08f)), 5f, .016f);
        Float3 berry = p - new Float3(0f, -.127f, 1.011f);
        s = Join(s, Egg(berry, new Float3(.352f, .269f, .296f)), 10f, .064f);
        if (C.View.z == 1f && Abs(s.x) < .08f)
        {
            // Displace in the same rest space used for picking, but leave the glass eyes smooth.
            float mask = Smoothstep(0f, .055f, eyeDistance - s.x) * (1f - Smoothstep(.03f, .08f, Abs(s.x)));
            s.x += .8f * mask * Sculpt(p);
        }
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

    static float Hash(Float3 cell)
    {
        Float3 q = Frac(cell * new Float3(.1031f, .103f, .0973f));
        q += new Float3(Dot(q, q.yzx + new Float3(33.33f)));
        return Frac((q.x + q.y) * q.z);
    }

    static float Knead(Float3 p)
    {
        Float3 cell = Floor(p);
        Float3 t = Frac(p);
        t = t * t * (new Float3(3f) - t * 2f);
        Float3 x = new Float3(1f, 0f, 0f);
        Float3 y = new Float3(0f, 1f, 0f);
        Float3 z = new Float3(0f, 0f, 1f);
        return Lerp(
            Lerp(Lerp(Hash(cell), Hash(cell + x), t.x), Lerp(Hash(cell + y), Hash(cell + x + y), t.x), t.y),
            Lerp(Lerp(Hash(cell + z), Hash(cell + x + z), t.x), Lerp(Hash(cell + y + z), Hash(cell + x + y + z), t.x), t.y), t.z);
    }

    // A partial thumb whorl, fading before the cell boundary. Return height and polish.
    static Float2 Print(Float3 uvw)
    {
        float seed = Hash(Floor(uvw));
        Float3 q = Frac(uvw) - new Float3(.5f);
        float angle = seed * 6.283185f;
        float a = Cos(angle);
        float b = Sin(angle);
        float x = a * q.x + b * q.y;
        float y = a * q.y - b * q.x;
        float mask = 1f - Smoothstep(.035f, .235f, 1.55f * x * x + y * y + q.z * q.z);
        float frame = C.Studio.z;
        float shift = .008f * Sin(frame * (1f + seed) + angle);
        x += .06f * Sin(7f * y + angle) + shift;
        y += .16f + .23f * q.z;
        float radius = Sqrt(x * x + .58f * y * y + .0004f);
        float ridge = Sin(radius * (148f + seed * 36f) + .48f * Sin(31f * x + angle));
        return new Float2(mask * (.00025f * ridge - .0021f), mask * (.76f + .24f * ridge));
    }

    static bool Layer(uint bit) => C.Lab.x == 0f || ((uint)C.Studio.y & bit) != 0u;

    static Float2 ClaySurface(Float3 p, Float3 weights)
    {
        Float2 marks = new Float2(0f);
        if (C.Lab.x == 1f)
        {
            marks = Print(p * 1.71f + new Float3(.31f, .58f, .42f))
                + Print(p.yzx * 1.93f + new Float3(.55f, .24f, .63f))
                + Print(p.zxy * 1.54f + new Float3(.17f, .46f, .32f));
            if (!Layer(2u))
            {
                marks.x = 0f;
            }
            if (Layer(8u))
            {
                marks.x += .00034f * Hash(Floor(p * 186f));
            }
        }
        else
        {
            Float3 uv = Frac(p * .38f + new Float3(.59f, .32f, .72f));
            Float4 ink = Impressions.SampleLevel(LinearWrap, uv.yz, 0f) * weights.x
                + Impressions.SampleLevel(LinearWrap, uv.zx, 0f) * weights.y
                + Impressions.SampleLevel(LinearWrap, uv.xy, 0f) * weights.z;
            marks.y = Smoothstep(.31f, .88f, ink.y + ink.z * .65f);
            marks.x = Layer(2u) ? .0034f * ink.x - .0018f * ink.z : 0f;
            if (Layer(8u))
            {
                marks.x += .0041f * ink.w;
            }
        }
        if (C.Lab.x != 2f && Layer(1u))
        {
            marks.x += (C.Lab.x == 1f ? .0045f : .007f) * Knead(p * 12.5f);
        }
        return marks;
    }

    static Float4 ClayBump(Float3 p, Float3 n, Float3 ray)
    {
        // Sample only at the surface. Project the height gradient onto the tangent plane.
        Float3 w = n * n;
        w *= w;
        w /= w.x + w.y + w.z;
        if (C.Lab.x != 1f)
        {
            float frame = C.Lab.x == 0f ? C.Eyes.w : C.Studio.z;
            p += .0018f * Sin(p.zxy * 5f + new Float3(frame * 1.7f, frame * 2.3f, frame * 2.9f));
        }
        Float2 k = new Float2(.0018f, -.0018f);
        Float2 a = ClaySurface(p + k.xyy, w);
        Float2 b = ClaySurface(p + k.yyx, w);
        Float2 c = ClaySurface(p + k.yxy, w);
        Float2 d = ClaySurface(p + k.xxx, w);
        Float3 slope = (k.xyy * a.x + k.yyx * b.x + k.yxy * c.x + k.xxx * d.x) / (4f * k.x * k.x);
        float polish = Saturate(.25f * (a.y + b.y + c.y + d.y));
        float facing = Saturate(Dot(n, -ray));
        n = Normalize(n - (slope - n * Dot(n, slope)) * Smoothstep(.12f, .55f, facing));
        return new Float4(n, Layer(4u) ? polish : .32f);
    }

    static Float3 Orbit(Float3 p, float angle)
    {
        float c = Cos(angle);
        float s = Sin(angle);
        return new Float3(c * p.x - s * p.z, p.y, s * p.x + c * p.z);
    }

    static Float3 Tilt(Float3 p, float angle)
    {
        float c = Cos(angle);
        float s = Sin(angle);
        return new Float3(p.x, c * p.y - s * p.z, s * p.y + c * p.z);
    }

    static Float3 BallSpace(Float3 p) => Local(Tilt(p, C.Studio.x));

    // Improved Perlin's edge gradients. Hash lattice corners, not the sample position.
    static float Gradient(uint hash, Float3 d)
    {
        hash = (hash ^ (hash >> 16)) * 2246822519u;
        uint h = (hash ^ (hash >> 13)) & 15u;
        float u = h < 8u ? d.x : d.y;
        float v = h < 4u ? d.y : (h == 12u || h == 14u ? d.x : d.z);
        return ((h & 1u) == 0u ? u : -u) + ((h & 2u) == 0u ? v : -v);
    }

    static float Perlin(Float3 p)
    {
        Float3 cell = Floor(p) + new Float3(64f);
        Float3 f = Frac(p);
        Float3 t = f * f * f * (f * (f * 6f - new Float3(15f)) + new Float3(10f));
        uint dx = 73856093u;
        uint dy = 19349663u;
        uint dz = 83492791u;
        uint h = (uint)cell.x * dx + (uint)cell.y * dy + (uint)cell.z * dz;
        Float3 x = new Float3(1f, 0f, 0f);
        Float3 y = new Float3(0f, 1f, 0f);
        Float3 z = new Float3(0f, 0f, 1f);
        float a = Lerp(Gradient(h, f), Gradient(h + dx, f - x), t.x);
        float b = Lerp(Gradient(h + dy, f - y), Gradient(h + dy + dx, f - y - x), t.x);
        float c = Lerp(Gradient(h + dz, f - z), Gradient(h + dz + dx, f - z - x), t.x);
        float d = Lerp(Gradient(h + dz + dy, f - z - y), Gradient(h + dz + dy + dx, f - z - y - x), t.x);
        return Lerp(Lerp(a, b, t.y), Lerp(c, d, t.y), t.z);
    }

    // Fade the stroke along its travel and gather displaced clay on the leading edge only.
    static float Stroke(Float3 p, Float3 center, Float3 axis, float width, float reach)
    {
        Float3 q = p - center;
        float along = Dot(q, axis) / reach;
        float across = Dot(q, Normalize(Cross(center, axis))) / width + .46f * along * along;
        float pressure = 1f - Smoothstep(.04f, 1f, along * along + Dot(q, q));
        float trough = Smoothstep(-1.4f, 0f, across) * (1f - Smoothstep(.12f, .91f, across));
        float lip = 1f - Smoothstep(0f, .4f, Abs(across - .91f));
        return pressure * (trough - .24f * lip);
    }

    static float Sculpt(Float3 p)
    {
        Float3 q = p * 4f + new Float3(2.31f, 1.73f, .37f);
        float clouds = Perlin(q) + .34f * Perlin(q.zxy * 2f) + .11f * Perlin(q.yzx * 4f);
        float relief = .011f * clouds;
        relief += .011f * Stroke(p, new Float3(-.47f, -.4f, .79f), Normalize(new Float3(-.74f, -.32f, -.6f)), .14f, .49f);
        relief += .016f * Stroke(p, new Float3(.29f, .11f, .94f), Normalize(new Float3(-.12f, 1f, -.12f)), .22f, .92f);
        relief += .007f * Stroke(p, new Float3(-.13f, .47f, .87f), Normalize(new Float3(.51f, -.74f, .48f)), .13f, .32f);
        return relief;
    }

    static float BallDistance(Float3 p)
    {
        float distance = Length(p) - 1f;
        if (C.Lab.x == 3f && Layer(1u))
        {
            distance += Sculpt(p);
        }
        else if (C.Lab.x == 1f && Layer(1u))
        {
            Float3 q = Sin(p * 7f + Sin(p.zxy * 4f) * 1.4f);
            distance += .009f * q.x * q.y + .006f * q.z;
        }
        return distance;
    }

    static Float3 Lamp(Float3 p) => C.Lab.x == 0f ? Local(Normalize(p)) : BallSpace(Orbit(Tilt(Normalize(p), C.Lab.w), C.Lab.z));

    static Float3 StudioBall(Float2 uv)
    {
        Float3 backdrop = new Float3(.277f, .273f, .265f) - new Float3(.015f * Dot(uv, uv));
        Float2 plane = uv / (1.1f * C.Lab.y);
        bool sculpted = C.Lab.x == 3f && Layer(1u);
        float bound = sculpted ? 1.12f : 1.04f;
        if (Dot(plane, plane) > bound)
        {
            return backdrop;
        }
        Float3 ray = BallSpace(new Float3(0f, 0f, -1f));
        float halfChord = Sqrt(bound - Dot(plane, plane));
        Float3 middle = BallSpace(new Float3(plane, 0f));
        Float3 p = middle - ray * halfChord;
        if (sculpted)
        {
            // Bracket the displaced front surface, even where a grazing ray barely advances.
            if (BallDistance(middle) > 0f)
            {
                return backdrop;
            }
            float inside = 0f;
            float outside = halfChord;
            for (int i = 0; i < 12; i++)
            {
                float depth = (inside + outside) * .5f;
                p = middle - ray * depth;
                if (BallDistance(p) > 0f)
                {
                    outside = depth;
                }
                else
                {
                    inside = depth;
                }
            }
        }
        else
        {
            for (int i = 0; i < 48; i++)
            {
                float h = BallDistance(p);
                if (h < .00035f)
                {
                    break;
                }
                p += ray * (.86f * h);
            }
            if (BallDistance(p) > .0005f)
            {
                return backdrop;
            }
        }
        Float2 k = new Float2(.002f, -.002f);
        Float3 n = Normalize(k.xyy * BallDistance(p + k.xyy) + k.yyx * BallDistance(p + k.yyx)
            + k.yxy * BallDistance(p + k.yxy) + k.xxx * BallDistance(p + k.xxx));
        return Clay(p, n, ray, new Float3(1f, .5f, .25f), 1f, 1f);
    }

    static Float3 Clay(Float3 p, Float3 n, Float3 ray, Float3 pigment, float ao, float shadow)
    {
        bool face = C.Lab.x == 0f;
        bool sculpted = face || (C.Lab.x == 3f && Layer(1u));
        Float4 bump = ClayBump(p, n, ray);
        n = bump.xyz;
        float polish = bump.w;

        // Softbox from the left, a warm strip behind the right edge and a smaller overhead reflector.
        float incidence = Dot(n, Lamp(new Float3(-1f, .06f, .11f)));
        float strip = Dot(n, Lamp(new Float3(1f, -.04f, -.02f)));
        float key = sculpted ? .04f + .96f * Smoothstep(-.53f, 1.12f, incidence) : Saturate(.39f + .82f * incidence);
        float rim = sculpted ? Smoothstep(.31f, .97f, strip) : Smoothstep(.23f, 1f, strip);
        float top = Saturate(Dot(n, Lamp(new Float3(-.52f, .75f, .43f))));
        Float3 color = face
            ? pigment * (new Float3(.51f, .43f, .44f) + new Float3(.59f, .61f, .55f) * key * (.24f + .76f * shadow))
            : pigment * (new Float3(.37f, .174f, .184f) + new Float3(.47f, .65f, .736f) * key);
        color += new Float3(.47f, .41f, .29f) * rim * (face ? .64f : 1f);
        if (Layer(16u))
        {
            float shine = .12f * Pow(top, 18f) + (1.1f * polish + .35f) * Pow(top, 72f);
            float glint = Pow(rim, 3f) * (.11f + .22f * polish);
            float sheen = (.08f + .21f * polish) * Pow(1f - Saturate(Dot(n, -ray)), 1.4f) * (1f - key);
            color += new Float3(1f, .97f, .85f) * (shine * shadow + glint + sheen) * (face ? .67f : 1f);
        }
        return Saturate(color * ao);
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 FacePS(Varyings input)
    {
        Float2 uv = (input.UV - new Float2(.5f)) * new Float2(5.688889f, -3.2f);
        if (C.Lab.x > 0f)
        {
            return new Float4(StudioBall(uv), 1f);
        }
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
            return new Float4(Clay(rest, n, ray, pigment, ao, shadow), 1f);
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
