[Slider(1f, 2.2f, 1.5f)] public float Glass;
[Slider(0f, 4f, 1.5f)] public float Density;
[Slider(0f, 0.6f, 0.12f)] public float Gloss;
[Slider(0.3f, 3f, 0.72f)] public float Exposure;
[Colour(1f, 0.1f, 0.24f)] public Float4 Love;
[Colour(0.3f, 0.5f, 1f)] public Float4 Lamp;

static float Random(ref uint state)
{
    state = state * 747796405u + 2891336453u;
    uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
    word = (word >> 22) ^ word;
    return (float)(word >> 8) / 16777216f;
}

static Float3 Sphere(ref uint state)
{
    float z = Random(ref state) * 2f - 1f;
    float a = Random(ref state) * 6.2831853f;
    float r = Sqrt(Max(0f, 1f - z * z));
    return new Float3(r * Cos(a), r * Sin(a), z);
}

// Exact distance to a round cone; the heart is a soft union of two that share a tip.
static float Lobe(Float3 p)
{
    Float3 a = new Float3(0f, -0.82f, 0f);
    Float3 ba = new Float3(0.43f, 1.18f, 0f);
    float r1 = 0.07f;
    float rr = -0.43f;
    float l2 = Dot(ba, ba);
    float a2 = l2 - rr * rr;
    Float3 pa = p - a;
    float y = Dot(pa, ba);
    float z = y - l2;
    Float3 q = pa * l2 - ba * y;
    float x2 = Dot(q, q);
    float y2 = y * y * l2;
    float z2 = z * z * l2;
    float k = Sign(rr) * rr * rr * x2;
    if (Sign(z) * a2 * z2 > k)
    {
        return Sqrt(x2 + z2) / l2 - 0.5f;
    }
    if (Sign(y) * a2 * y2 < k)
    {
        return Sqrt(x2 + y2) / l2 - r1;
    }
    return (Sqrt(x2 * a2 / l2) + y * rr) / l2 - r1;
}

static float Heart(Float3 p)
{
    float a = Lobe(p);
    float b = Lobe(new Float3(-p.x, p.y, p.z));
    float h = Max(0.24f - Abs(a - b), 0f) / 0.24f;
    return Min(a, b) - h * h * 0.06f;
}

static Float3 HeartNormal(Float3 p)
{
    Float2 e = new Float2(0.0012f, 0f);
    return Normalize(new Float3(Heart(p + e.xyy) - Heart(p - e.xyy), Heart(p + e.yxy) - Heart(p - e.yxy), Heart(p + e.yyx) - Heart(p - e.yyx)));
}

static float Ball(Float3 ro, Float3 rd, Float3 centre, float radius)
{
    Float3 o = ro - centre;
    float b = Dot(o, rd);
    float d = b * b - Dot(o, o) + radius * radius;
    if (d < 0f)
    {
        return 1000f;
    }
    d = Sqrt(d);
    float t = -b - d;
    if (t < 0.002f)
    {
        t = -b + d;
    }
    return t < 0.002f ? 1000f : t;
}

static float HeartHit(Float3 ro, Float3 rd, float side)
{
    float b = Dot(ro, rd);
    float d = b * b - Dot(ro, ro) + 1.35f;
    if (d < 0f)
    {
        return 1000f;
    }
    d = Sqrt(d);
    float end = -b + d;
    float t = Max(0.004f, -b - d);
    for (int i = 0; i < 90; i++)
    {
        float s = Heart(ro + rd * t) * side;
        if (s < 0.0004f)
        {
            return t;
        }
        t += s;
        if (t > end)
        {
            break;
        }
    }
    return 1000f;
}

static Float3 Sky(Float3 d)
{
    Float3 c = Lerp(new Float3(0.035f, 0.03f, 0.06f), new Float3(0.1f, 0.09f, 0.16f), Saturate(d.y));
    float panel = Smoothstep(0.86f, 0.9f, Dot(d, Normalize(new Float3(-0.75f, 0.9f, -0.35f))));
    float strip = Smoothstep(0.1f, 0.06f, Abs(d.x - 0.72f)) * Smoothstep(0f, 0.1f, d.y) * Step(d.z, 0.4f);
    return c + panel * new Float3(7f, 6.2f, 5.2f) + strip * U.Lamp.xyz * 4f;
}

static Float3 Trace(Float3 ro, Float3 rd, ref uint state)
{
    Float3 light = new Float3(0f, 0f, 0f);
    Float3 carry = new Float3(1f, 1f, 1f);
    float side = 1f;
    for (int bounce = 0; bounce < 12; bounce++)
    {
        float t = 999f;
        int what = 0;
        float d = HeartHit(ro, rd, side);
        if (d < t)
        {
            t = d;
            what = 1;
        }
        if (side > 0f)
        {
            d = (-0.92f - ro.y) / rd.y;
            if (d > 0.002f && d < t)
            {
                t = d;
                what = 2;
            }
            d = Ball(ro, rd, new Float3(1.35f, -0.5f, 0.55f), 0.42f);
            if (d < t)
            {
                t = d;
                what = 3;
            }
            d = Ball(ro, rd, new Float3(-1.25f, -0.66f, -0.1f), 0.26f);
            if (d < t)
            {
                t = d;
                what = 4;
            }
            d = Ball(ro, rd, new Float3(0.72f, -0.78f, -0.85f), 0.14f);
            if (d < t)
            {
                t = d;
                what = 5;
            }
        }
        if (what == 0)
        {
            return side > 0f ? light + carry * Sky(rd) : light;
        }
        Float3 p = ro + rd * t;
        if (what == 1)
        {
            if (side < 0f)
            {
                carry *= Exp(-(1.02f - U.Love.xyz) * t * U.Density * 2f);
            }
            Float3 n = HeartNormal(p) * side;
            float eta = side > 0f ? 1f / U.Glass : U.Glass;
            float cosine = Saturate(-Dot(rd, n));
            float k = 1f - eta * eta * (1f - cosine * cosine);
            float f0 = (U.Glass - 1f) / (U.Glass + 1f);
            f0 = f0 * f0;
            float grazing = side > 0f ? cosine : Sqrt(Max(k, 0f));
            float fresnel = k < 0f ? 1f : f0 + (1f - f0) * Pow(1f - grazing, 5f);
            if (Random(ref state) < fresnel)
            {
                rd = Normalize(Reflect(rd, n));
                ro = p + n * 0.003f;
            }
            else
            {
                rd = Normalize(rd * eta + n * (eta * cosine - Sqrt(k)));
                ro = p - n * 0.003f;
                side = -side;
            }
        }
        else if (what == 2)
        {
            Float3 n = new Float3(0f, 1f, 0f);
            float fresnel = 0.04f + 0.96f * Pow(1f - Saturate(-rd.y), 5f);
            if (Random(ref state) < fresnel)
            {
                rd = Normalize(Reflect(rd, n) + Sphere(ref state) * U.Gloss);
                rd = new Float3(rd.x, Abs(rd.y) + 0.0001f, rd.z);
            }
            else
            {
                float fade = Exp(-0.03f * Dot(p.xz, p.xz));
                carry *= Lerp(new Float3(0.2f, 0.18f, 0.26f), new Float3(0.74f, 0.7f, 0.72f), fade);
                rd = Normalize(n + Sphere(ref state) * 0.999f);
            }
            ro = p + n * 0.003f;
        }
        else if (what == 3)
        {
            Float3 n = (p - new Float3(1.35f, -0.5f, 0.55f)) / 0.42f;
            carry *= new Float3(1f, 0.74f, 0.36f);
            rd = Normalize(Reflect(rd, n) + Sphere(ref state) * U.Gloss);
            ro = p + n * 0.003f;
        }
        else
        {
            light += carry * (what == 4 ? U.Lamp.xyz * 7f : new Float3(1f, 0.42f, 0.1f) * 9f);
            return light;
        }
        if (bounce > 3)
        {
            float live = Saturate(Max(carry.x, Max(carry.y, carry.z)));
            if (Random(ref state) > live)
            {
                return light;
            }
            carry = carry / Max(live, 0.001f);
        }
    }
    return light;
}

static Float2 Orbit()
{
    Float4 old = B.SampleLevel(Linear, new Float2(0.5f, 0.5f), 0f);
    if (U.Buttons != 0u)
    {
        return U.Mouse * U.InverseResolution;
    }
    return old.w < 0.5f ? new Float2(0.46f, 0.55f) : old.yz;
}

static float Signature()
{
    return U.Glass * 3.1f + U.Density * 1.7f + U.Gloss * 7.3f + Dot(U.Love.xyz, new Float3(2.3f, 5.1f, 9.7f)) + Dot(U.Lamp.xyz, new Float3(3.7f, 6.1f, 1.9f));
}

// A: running mean of path samples; alpha counts frames. Any change to the scene starts again.
static Float4 BufferA(Float2 uv)
{
    Float2 pixel = Floor(uv * U.Resolution);
    uint state = (uint)pixel.x * 1973u + (uint)pixel.y * 9277u + U.Frame * 26699u + 1u;
    Random(ref state);
    Float2 orbit = Orbit();
    float yaw = (orbit.x - 0.5f) * 5f;
    float pitch = Clamp((orbit.y - 0.4f) * 1.3f, -0.1f, 1.1f);
    Float3 eye = new Float3(Sin(yaw) * Cos(pitch), Sin(pitch), -Cos(yaw) * Cos(pitch)) * 4.3f;
    Float3 look = new Float3(0f, -0.14f, 0f);
    Float3 forward = Normalize(look - eye);
    Float3 right = Normalize(Cross(new Float3(0f, 1f, 0f), forward));
    Float3 up = Cross(forward, right);
    Float3 sum = new Float3(0f, 0f, 0f);
    for (int i = 0; i < 3; i++)
    {
        Float2 j = new Float2(Random(ref state), Random(ref state));
        Float2 s = ((pixel + j) * U.InverseResolution - 0.5f) * new Float2(2f * U.Aspect, -2f);
        Float3 focus = eye + (forward * 2.3f + right * s.x + up * s.y) * (4.1f / 2.3f);
        float a = Random(ref state) * 6.2831853f;
        float r = Sqrt(Random(ref state)) * 0.035f;
        Float3 from = eye + right * (r * Cos(a)) + up * (r * Sin(a));
        sum += Min(Trace(from, Normalize(focus - from), ref state), new Float3(10f, 10f, 10f));
    }
    sum = sum / 3f;
    Float4 old = A.SampleLevel(Linear, uv, 0f);
    Float4 past = B.SampleLevel(Linear, new Float2(0.5f, 0.5f), 0f);
    float moved = Abs(past.x - Signature()) + Length(past.yz - orbit);
    float count = U.Frame == 0u || moved > 0.03f ? 0f : Min(old.w, 1023f);
    return new Float4(Lerp(old.xyz, sum, 1f / (count + 1f)), count + 1f);
}

static Float4 BufferB(Float2 uv)
{
    return new Float4(Signature(), Orbit(), 1f);
}

static Float4 Image(Float2 uv)
{
    Float3 c = A.SampleLevel(Linear, uv, 0f).xyz * U.Exposure;
    Float2 q = uv - 0.5f;
    c *= 1f - 0.7f * Dot(q, q);
    c = c * (2.51f * c + 0.03f) / (c * (2.43f * c + 0.59f) + 0.14f);
    return new Float4(Pow(Saturate(c), new Float3(0.4545f, 0.4545f, 0.4545f)), 1f);
}
