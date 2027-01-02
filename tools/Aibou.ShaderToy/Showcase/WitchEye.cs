[Slider(0.15f, 0.88f, 0.64f)] public float Level;
[Slider(0f, 2f, 0.9f)] public float Slosh;
[Colour(0.47f, 1f, 0.013f)] public Float4 Elixir;

static float Bottle(Float2 p, Float2 h, float r)
{
    Float2 b = Abs(p) - h + r;
    return Length(Max(b, new Float2(0f))) + Min(Max(b.x, b.y), 0f) - r;
}

static float Mask(float d)
{
    return 1f - Smoothstep(-0.002f, 0.002f, d);
}

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    float t = U.Time;
    Float3 c = new Float3(0.071f, 0.038f, 0.113f) + 0.17f * Exp(-Dot(p, p) * 8f);
    c *= 1f - 0.77f * Exp(-p.x * p.x * 14f - (p.y - 0.396f) * (p.y - 0.396f) * 1350f);
    p.x += 0.036f * Sin(1.8f * t) * p.y;
    float body = Bottle(p - new Float2(0f, 0.084f), new Float2(0.237f, 0.304f), 0.084f);
    float neck = Bottle(p + new Float2(0f, 0.232f), new Float2(0.126f, 0.11f), 0.017f);
    float glass = Min(body, neck);
    c = Lerp(c, new Float3(0.15f, 0.36f, 0.026f), Mask(glass - 0.012f));
    c = Lerp(c, U.Elixir.xyz * 0.76f + 0.18f, Mask(glass));
    float wave = 0.323f - U.Level * 0.5f + 0.041f * U.Slosh * Sin(19f * p.x + 2.4f * t);
    float liquid = Mask(wave - p.y);
    Float3 inside = Lerp(U.Elixir.xyz, new Float3(0.045f, 0.42f, 0.017f), liquid);
    inside += 0.18f * Exp(-Abs(p.y - wave) * 132f);
    for (int i = 0; i < 12; i++)
    {
        float k = (float)i;
        Float2 q = p - new Float2(0.17f * Sin(k * 9f + Sin(t + k) * 0.2f), 0.37f - 0.46f * Frac(k * 0.31f + t * 0.19f));
        inside += 0.32f * liquid * Mask(Length(q) - 0.005f - 0.009f * Frac(k * 0.4f));
    }
    Float2 eye = p - new Float2(0.026f * Sin(t), 0.067f + 0.046f * Cos(2.4f * t));
    Float2 look = new Float2(Sin(1.7f * t), Cos(1.1f * t)) * 0.065f;
    Float2 iris = eye - look;
    Float3 white = new Float3(1f, 0.98f, 0.9f) - 0.23f * Smoothstep(0.091f, 0.14f, Length(eye));
    white = Lerp(white, new Float3(0.16f, 0.42f, 0.28f), Mask(Length(iris) - 0.061f));
    white = Lerp(white, new Float3(0.055f, 0.022f, 0.096f), Mask(Length(iris) - 0.043f));
    white += Mask(Length(iris + 0.017f) - 0.015f);
    inside = Lerp(inside, Lerp(white, inside, liquid * 0.39f), Mask(Length(eye) - 0.14f));
    c = Lerp(c, inside, Mask(glass + 0.034f));
    c = Lerp(c, new Float3(0.55f, 0.25f, 0.073f), Mask(Bottle(p + new Float2(0f, 0.295f), new Float2(0.096f, 0.082f), 0.016f)));
    c = Lerp(c, new Float3(0.8f, 0.41f, 0.17f), Mask(Bottle(p + new Float2(0f, 0.359f), new Float2(0.173f, 0.043f), 0.04f)));
    c += Mask(Bottle(p - new Float2(0.182f, -0.091f), new Float2(0.023f, 0.072f), 0.022f));
    return new Float4(c, 1f);
}
