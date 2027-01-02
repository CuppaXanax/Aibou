[Slider(0f, 30f, 20f)] public float Swirl;
[Slider(0f, 3f, 1f)] public float Push;
[Slider(0.97f, 1f, 0.9965f)] public float Memory;
[Slider(0f, 2f, 0.6f)] public float Relief;
[Colour(0f, 0.28f, 1f)] public Float4 Cold;
[Colour(1f, 0.02f, 0.2f)] public Float4 Warm;
[Colour(1f, 0.48f, 0f)] public Float4 Gold;
[Point(0.5f, 0.5f)] public Float2 Eye;

static Float2 Emitter(int i)
{
    float a = U.Time * (0.5f + 0.13f * (float)i) + 2.0944f * (float)i;
    return U.Eye + new Float2(Cos(a) * 0.34f / U.Aspect, Sin(a * 1.31f) * 0.32f);
}

static Float2 EmitterPush(int i)
{
    float k = 0.5f + 0.13f * (float)i;
    float a = U.Time * k + 2.0944f * (float)i;
    return new Float2(-Sin(a), 1.31f * Cos(a * 1.31f)) * 1.1f;
}

static float Near(Float2 uv, Float2 centre, float radius)
{
    Float2 d = (uv - centre) * new Float2(U.Aspect, 1f) / radius;
    return Exp(-Dot(d, d));
}

// A: velocity (xy, heights per second) and curl (w). Advect, add forces, then project with last frame's pressure.
static Float4 BufferA(Float2 uv)
{
    Float2 e = U.InverseResolution;
    Float2 dx = new Float2(e.x, 0f);
    Float2 dy = new Float2(0f, e.y);
    float dt = 0.0166667f;
    Float2 here = A.SampleLevel(Linear, uv, 0f).xy;
    Float2 back = uv - here * dt * new Float2(1f / U.Aspect, 1f);
    Float2 v = A.SampleLevel(Linear, back, 0f).xy * 0.9985f;

    Float4 l = A.SampleLevel(Linear, uv - dx, 0f);
    Float4 r = A.SampleLevel(Linear, uv + dx, 0f);
    Float4 t = A.SampleLevel(Linear, uv - dy, 0f);
    Float4 b = A.SampleLevel(Linear, uv + dy, 0f);
    float curl = 0.5f * (r.y - l.y - b.x + t.x);
    Float2 slope = new Float2(Abs(r.w) - Abs(l.w), Abs(b.w) - Abs(t.w));
    slope = slope / (Length(slope) + 0.0001f);
    v += new Float2(slope.y, -slope.x) * curl * U.Swirl * dt;

    for (int i = 0; i < 3; i++)
    {
        v += EmitterPush(i) * Near(uv, Emitter(i), 0.035f) * U.Push * 3.5f * dt;
    }
    if (U.Buttons != 0u)
    {
        v += U.Drag * U.InverseResolution.y * Near(uv, U.Mouse * U.InverseResolution, 0.06f) * 30f * dt;
    }

    float pl = C.SampleLevel(Linear, uv - dx, 0f).x;
    float pr = C.SampleLevel(Linear, uv + dx, 0f).x;
    float pt = C.SampleLevel(Linear, uv - dy, 0f).x;
    float pb = C.SampleLevel(Linear, uv + dy, 0f).x;
    v -= 0.5f * new Float2(pr - pl, pb - pt);

    Float2 wall = Smoothstep(new Float2(0f, 0f), e * 6f, uv) * Smoothstep(new Float2(0f, 0f), e * 6f, 1f - uv);
    v = Clamp(v * wall.x * wall.y, new Float2(-4f, -4f), new Float2(4f, 4f));
    if (U.Frame == 0u)
    {
        v = new Float2(0f, 0f);
        curl = 0f;
    }
    return new Float4(v, 0f, curl);
}

static float Jacobi(Float2 uv, float pressure)
{
    Float2 e = U.InverseResolution;
    float div = 0.5f * (A.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f).x - A.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f).x
        + A.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f).y - A.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f).y);
    return 0.25f * (pressure - div);
}

// B and C: two pressure relaxation steps a frame, warm-started from the previous frame.
static Float4 BufferB(Float2 uv)
{
    Float2 e = U.InverseResolution;
    float p = C.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f).x + C.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f).x
        + C.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f).x + C.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f).x;
    return new Float4(U.Frame == 0u ? 0f : Jacobi(uv, p), 0f, 0f, 1f);
}

static Float4 BufferC(Float2 uv)
{
    Float2 e = U.InverseResolution;
    float p = B.SampleLevel(Linear, uv + new Float2(e.x, 0f), 0f).x + B.SampleLevel(Linear, uv - new Float2(e.x, 0f), 0f).x
        + B.SampleLevel(Linear, uv + new Float2(0f, e.y), 0f).x + B.SampleLevel(Linear, uv - new Float2(0f, e.y), 0f).x;
    return new Float4(Jacobi(uv, p), 0f, 0f, 1f);
}

// D: ink carried by the flow.
static Float4 BufferD(Float2 uv)
{
    Float2 v = A.SampleLevel(Linear, uv, 0f).xy;
    Float3 ink = D.SampleLevel(Linear, uv - v * 0.0166667f * new Float2(1f / U.Aspect, 1f), 0f).xyz * U.Memory;
    ink += U.Cold.xyz * Near(uv, Emitter(0), 0.022f) * 0.16f;
    ink += U.Warm.xyz * Near(uv, Emitter(1), 0.022f) * 0.16f;
    ink += U.Gold.xyz * Near(uv, Emitter(2), 0.022f) * 0.16f;
    if (U.Buttons != 0u)
    {
        Float3 hue = 0.5f + 0.5f * Cos(U.Time * 1.7f + new Float3(0f, 2.1f, 4.2f));
        ink += hue * Near(uv, U.Mouse * U.InverseResolution, 0.03f) * 0.3f;
    }
    if (U.Frame == 0u)
    {
        ink = new Float3(0f, 0f, 0f);
    }
    return new Float4(Min(ink, new Float3(6f, 6f, 6f)), 1f);
}

static float Height(Float2 uv)
{
    return Sqrt(Dot(D.SampleLevel(Linear, uv, 0f).xyz, new Float3(0.4f, 0.4f, 0.3f)));
}

static Float4 Image(Float2 uv)
{
    Float2 e = U.InverseResolution * 1.5f;
    Float3 ink = D.SampleLevel(Linear, uv, 0f).xyz;
    Float2 g = new Float2(Height(uv + new Float2(e.x, 0f)) - Height(uv - new Float2(e.x, 0f)),
        Height(uv + new Float2(0f, e.y)) - Height(uv - new Float2(0f, e.y)));
    Float3 n = Normalize(new Float3(-g * U.Relief * 9f, 1f));
    Float3 l = Normalize(new Float3(-0.5f, -0.7f, 0.75f));
    float light = Saturate(Dot(n, l)) * 1.35f;
    float shine = Pow(Saturate(Dot(n, Normalize(l + new Float3(0f, 0f, 1f)))), 60f);
    float body = Saturate(Dot(ink, new Float3(1f, 1f, 1f)) * 1.5f);
    Float2 q = uv - 0.5f;
    Float3 back = new Float3(0.003f, 0.004f, 0.01f) * (1f - Dot(q, q));
    Float3 c = back + ink * light + shine * body * U.Relief * new Float3(0.5f, 0.55f, 0.6f) * Step(0.001f, Dot(g, g));
    float grey = Dot(c, new Float3(0.3f, 0.5f, 0.2f));
    c = 1f - Exp(-Max(Lerp(new Float3(grey, grey, grey), c, 1.35f), new Float3(0f, 0f, 0f)) * 2.6f);
    return new Float4(Pow(c, new Float3(0.4545f, 0.4545f, 0.4545f)), 1f);
}
