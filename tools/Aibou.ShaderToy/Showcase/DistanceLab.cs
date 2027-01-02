[Slider(0.01f, 0.14f, 0.081f)] public float Blend;
[Slider(0.1f, 0.9f, 0.61f)] public float Fill;
[Slider(0f, 1f, 0.5f)] public float Contours;

static float Box(Float2 p, Float2 h, float r)
{
    Float2 q = Abs(p) - h + r;
    return Length(Max(q, new Float2(0f))) + Min(0f, Max(q.x, q.y)) - r;
}

static Float3 Paint(Float3 c, float d, Float3 ink)
{
    float contour = Abs(Frac(d * 28f + 0.5f) - 0.5f);
    Float3 baseColor = Lerp(c, ink, 0.76f * (1f - Smoothstep(-0.002f, 0.002f, d)));
    baseColor -= 0.09f * U.Contours * Exp(-10f * Abs(d)) * Exp(-36f * contour);
    return baseColor * (1f - 0.4f * Exp(-Abs(d) * 610f));
}

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(1.38f, 1.38f / U.Aspect);
    Float2 line = Abs(Frac(p * 32f + 0.5f) - 0.5f);
    Float3 c = new Float3(0.98f, 0.967f, 0.95f) - 0.12f * Exp(-32f * Min(line.x, line.y));
    float t = U.Time;
    Float3 gold = new Float3(1f, 0.54f, 0.17f);
    Float2 q = p + new Float2(0.43f, 0f);
    Float2 f = Abs(q);
    float r = 0.095f + 0.064f * Sin(t);
    float a = Length(f - new Float2(r, 0f)) - 0.069f;
    float b = Length(f - new Float2(0f, r)) - 0.069f;
    float h = Saturate(0.5f + 0.5f * (b - a) / U.Blend);
    c = Paint(c, Lerp(b, a, h) - U.Blend * h * (1f - h), gold);
    float blade = Max(Box(p + new Float2(0f, 0.12f), new Float2(0.071f, 0.22f), 0.014f),
        Abs(p.x) * 1.7f - p.y - 0.34f);
    c = Paint(c, blade, new Float3(0.35f, 0.61f, 0.91f) + Step(0f, p.x) * 0.19f);
    c = Paint(c, Box(p - new Float2(0f, 0.19f), new Float2(0.038f, 0.11f), 0.01f), new Float3(0.4f, 0.67f, 0.39f));
    c = Paint(c, Box(p - new Float2(0f, 0.09f), new Float2(0.127f, 0.024f), 0.022f), gold);
    c = Paint(c, Length(p - new Float2(0f, 0.31f)) - 0.045f, gold);
    c = Paint(c, Max(Abs(p.x) + Abs(Mod(p.y, 0.07f) - 0.035f) - 0.026f, Abs(p.y - 0.2f) - 0.082f), new Float3(0.47f, 0.23f, 0.76f));
    q = p - new Float2(0.43f, 0.05f);
    float glass = Min(Box(q, new Float2(0.169f, 0.21f), 0.065f), Box(q + new Float2(0f, 0.23f), new Float2(0.075f, 0.085f), 0.025f));
    c = Paint(c, glass, new Float3(0.55f, 0.82f, 0.66f));
    float wave = 0.19f - 0.39f * U.Fill + 0.051f * Sin(17f * q.x + t * 2f);
    c = Paint(c, Max(glass + 0.022f, wave - q.y), new Float3(0.41f, 0.21f, 0.75f));
    c = Paint(c, Box(q + new Float2(0f, 0.285f), new Float2(0.1f, 0.034f), 0.02f), new Float3(0.62f, 0.39f, 0.22f));
    return new Float4(c, 1f);
}
