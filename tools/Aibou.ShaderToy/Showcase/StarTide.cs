[Slider(0.1f, 2f, 0.72f)] public float Drift;
[Slider(0.45f, 1.6f, 1f)] public float Cohesion;
[Slider(0f, 3f, 1.3f)] public float Corona;

static float Hash(Float2 p)
{
    return Frac(Sin(Dot(p, new Float2(41.29f, 113.7f))) * 31711.73f);
}

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    float t = U.Time * U.Drift;
    float field = 0f;
    for (int i = 0; i < 25; i++)
    {
        float k = (float)i;
        float a = k * 2.4f + t * (0.24f + 0.15f * Sin(k));
        float r = (0.19f + 0.15f * Sin(0.61f * k + t)) * (0.87f + 0.29f * Cos(t));
        Float2 d = p - new Float2(1.14f * Cos(a), Sin(a)) * r;
        float w = (0.043f + 0.028f * Cos(k * 1.7f + 0.7f * t)) * U.Cohesion;
        float q = w * w / (Dot(d, d) + 0.00001f);
        field += q * q;
    }
    float edge = (field - 1f) / Max(0.0001f, Fwidth(field));
    Float3 rim = 0.54f + 0.46f * Cos(new Float3(0f, 2.1f, 4.2f) + 9f * p.y + t + p.x * 3f);
    Float3 sky = new Float3(0.018f, 0.008f, 0.12f);
    float vein = p.y + 0.45f * p.x;
    for (int i = 1; i < 6; i++)
    {
        float k = (float)i;
        vein += Sin(25f * p.x * k + vein * 24f + t / k) * 0.034f / k;
        sky += new Float3(0.07f, 0.019f, 0.16f) * Exp(-Abs(vein) * 11f);
        Float2 cell = (p + t * 0.002f * k) * (27f * k);
        Float2 d = Abs(Frac(cell) - 0.5f);
        float star = Hash(Floor(cell));
        sky += Smoothstep(0.94f, 1f, star) * Exp(-Length(d) * 10f) * (1.1f + Sin(2f * t + star * 300f));
    }
    Float3 c = Lerp(new Float3(0.04f, 0.037f, 0.064f) + 0.09f * Length(p), sky, Smoothstep(-1f, 1f, edge));
    c += rim * U.Corona * (Exp(-Abs(edge) * 0.55f) + 0.19f * Exp(-Abs(edge) * 0.07f));
    return new Float4(c, 1f);
}
