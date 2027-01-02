[Slider(0.02f, 0.07f, 0.0545f)] public float Feed;
[Slider(0.05f, 0.068f, 0.062f)] public float Kill;
[Slider(0f, 2f, 1f)] public float Depth;
[Colour(1f, 0.36f, 0.3f)] public Float4 Coral;
[Colour(0.01f, 0.13f, 0.2f)] public Float4 Sea;
[Point(0.25f, 0.2f)] public Float2 Lamp;

static float Hash(Float2 p)
{
    Float3 q = Frac(new Float3(p.x, p.y, p.x) * 0.1031f);
    q = q + Dot(q, q.yzx + 33.33f);
    return Frac((q.x + q.y) * q.z);
}

// One Gray-Scott step. Four chained buffers give four steps per frame.
static Float4 React(Float2 uv, Float4 c, Float4 near, Float4 far)
{
    Float2 lap = near.xy * 0.2f + far.xy * 0.05f - c.xy;
    float rate = c.x * c.y * c.y;
    float a = c.x + lap.x - rate + U.Feed * (1f - c.x);
    float b = c.y + 0.5f * lap.y + rate - (U.Kill + U.Feed) * c.y;
    if (U.Buttons != 0u)
    {
        Float2 d = (uv - U.Mouse * U.InverseResolution) * U.Resolution;
        b = Max(b, 0.5f * Step(Dot(d, d), 120f));
    }
    return new Float4(Saturate(a), Saturate(b), 0f, 1f);
}

static Float4 BufferA(Float2 uv)
{
    Float2 e = U.InverseResolution;
    if (U.Frame == 0u)
    {
        Float2 p = uv * new Float2(U.Aspect, 1f) * 17f;
        Float2 cell = Floor(p);
        Float2 centre = new Float2(Hash(cell), Hash(cell + 19f)) * 0.7f + 0.15f;
        float seed = Step(Length(Frac(p) - centre), 0.15f) * Step(0.3f, Hash(cell + 7f));
        return new Float4(1f - 0.5f * seed, 0.5f * seed, 0f, 1f);
    }
    return React(uv, D.SampleLevel(Linear, uv, 0f),
        D.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f) + D.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f)
        + D.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f) + D.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f),
        D.SampleLevel(Linear, uv + e, 0f) + D.SampleLevel(Linear, uv - e, 0f)
        + D.SampleLevel(Linear, uv + new Float2(e.x, -e.y), 0f) + D.SampleLevel(Linear, uv + new Float2(-e.x, e.y), 0f));
}

static Float4 BufferB(Float2 uv)
{
    Float2 e = U.InverseResolution;
    return React(uv, A.SampleLevel(Linear, uv, 0f),
        A.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f) + A.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f)
        + A.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f) + A.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f),
        A.SampleLevel(Linear, uv + e, 0f) + A.SampleLevel(Linear, uv - e, 0f)
        + A.SampleLevel(Linear, uv + new Float2(e.x, -e.y), 0f) + A.SampleLevel(Linear, uv + new Float2(-e.x, e.y), 0f));
}

static Float4 BufferC(Float2 uv)
{
    Float2 e = U.InverseResolution;
    return React(uv, B.SampleLevel(Linear, uv, 0f),
        B.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f) + B.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f)
        + B.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f) + B.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f),
        B.SampleLevel(Linear, uv + e, 0f) + B.SampleLevel(Linear, uv - e, 0f)
        + B.SampleLevel(Linear, uv + new Float2(e.x, -e.y), 0f) + B.SampleLevel(Linear, uv + new Float2(-e.x, e.y), 0f));
}

static Float4 BufferD(Float2 uv)
{
    Float2 e = U.InverseResolution;
    return React(uv, C.SampleLevel(Linear, uv, 0f),
        C.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f) + C.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f)
        + C.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f) + C.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f),
        C.SampleLevel(Linear, uv + e, 0f) + C.SampleLevel(Linear, uv - e, 0f)
        + C.SampleLevel(Linear, uv + new Float2(e.x, -e.y), 0f) + C.SampleLevel(Linear, uv + new Float2(-e.x, e.y), 0f));
}

static float Height(Float2 uv)
{
    return Smoothstep(0.02f, 0.36f, D.SampleLevel(Linear, uv, 0f).y);
}

static Float4 Image(Float2 uv)
{
    Float2 e = U.InverseResolution;
    float h = Height(uv);
    Float2 g = new Float2(Height(uv + new Float2(e.x, 0f)) - Height(uv - new Float2(e.x, 0f)),
        Height(uv + new Float2(0f, e.y)) - Height(uv - new Float2(0f, e.y)));
    Float3 n = Normalize(new Float3(-g * U.Depth * 2.2f, 1f));
    Float3 p = new Float3(uv.x * U.Aspect, uv.y, 0f);
    Float3 toLamp = new Float3(U.Lamp.x * U.Aspect, U.Lamp.y, 0.38f) - p;
    Float3 l = Normalize(toLamp);
    float fall = 1f / (0.35f + 1.6f * Dot(toLamp, toLamp));

    // March the height field towards the lamp for soft contact shadows.
    float shade = 1f;
    Float2 stepUv = l.xy * U.InverseResolution;
    for (int i = 1; i < 18; i++)
    {
        float s = (float)i * 1.3f;
        float ray = h + s * 0.055f;
        shade = Min(shade, 1f - 0.75f * Saturate((Height(uv + stepUv * s) - ray) * 2.2f) * U.Depth * 0.7f);
    }
    float wrap = Saturate((Dot(n, l) + 0.35f) / 1.35f);
    float shine = Pow(Saturate(Dot(n, Normalize(l + new Float3(0f, 0f, 1f)))), 48f);
    float tip = Smoothstep(0.55f, 1f, h);
    Float3 flesh = Lerp(U.Coral.xyz * new Float3(0.5f, 0.2f, 0.5f), U.Coral.xyz, h) + tip * new Float3(0.16f, 0.24f, 0.18f);
    float ripple = 0.5f + 0.5f * Sin(19f * p.x + 3f * Sin(13f * p.y + U.Time)) * Sin(17f * p.y - 1.3f * U.Time);
    Float3 floor = U.Sea.xyz * (0.7f + 0.9f * ripple * ripple);
    Float3 albedo = Lerp(floor, flesh, Smoothstep(0.08f, 0.4f, h));
    Float3 c = albedo * (0.1f + wrap * shade * fall * 1.05f) + shine * shade * fall * h * new Float3(0.45f, 0.5f, 0.55f);
    c += flesh * Pow(1f - n.z, 2f) * h * 0.25f;
    c = c * (1f + c * 0.25f) / (1f + c * 0.55f);
    return new Float4(Pow(Saturate(c), new Float3(0.4545f, 0.4545f, 0.4545f)), 1f);
}
