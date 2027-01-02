[Slider(0.1f, 1f, 0.36f)] public float Rain;
[Slider(0f, 1.6f, 1f)] public float Splash;
[Slider(0f, 1f, 0.72f)] public float Sun;

static float Hash(float x)
{
    return Frac(4913.7f * Sin(x * 116.2f));
}

static Float4 Image(Float2 uv)
{
    Float2 screen = (uv - new Float2(0.5f, 0.55f)) * new Float2(U.Aspect, 1f);
    Float2 p = screen * new Float2(1f, 1.36f);
    float r = Length(p);
    float a = Atan2(p.y, p.x);
    float t = U.Time;
    float age = Frac(t * U.Rain + 0.27f);
    float ring = r - 0.63f * age;
    float waves = Sin(88f * ring) * Exp(-Abs(ring) * 11f) * (1f - age);
    float caustic = Sin(20f * p.x + 4f * Sin(p.y * 8f + t)) * Cos(21f * p.y + 1.8f * Sin(15f * p.x - t));
    Float3 water = new Float3(0.012f, 0.16f, 0.18f) + new Float3(0.16f, 0.46f, 0.31f) * (0.55f + p.x - p.y * 0.55f);
    water += U.Sun * (0.09f * caustic + 0.33f * waves + 0.47f * Exp(-460f * Abs(ring + 0.008f * caustic)));
    water += 0.28f * Exp(-Abs(r - 0.492f) * 205f);
    for (int i = 0; i < 26; i++)
    {
        float k = (float)i;
        float angle = 2.4f * k + 0.032f * Sin(t + k);
        float size = 0.039f + 0.046f * Hash(k + 9f);
        Float2 center = new Float2(Cos(angle), Sin(angle)) * (0.28f + 0.144f * Hash(k));
        Float2 q = (p - center) / size;
        float theta = Atan2(q.y, q.x) + 14f * Hash(k);
        float notch = 0.95f * Smoothstep(0.97f, 0.998f, Cos(theta));
        float d = Length(q) - 1f + notch + 0.027f * Sin(12f * theta);
        water *= 1f - 0.46f * (1f - Smoothstep(0.92f, 1.23f, Length(q - 0.14f)));
        Float3 leaf = Lerp(new Float3(0.1f, 0.39f, 0.18f), new Float3(0.77f, 0.87f, 0.29f), 0.29f + 0.53f * Hash(k + 19f) - 0.15f * q.y);
        leaf += 0.08f * Pow(Abs(Cos(theta * 5f)), 36f) + 0.25f * Exp(-22f * Abs(d));
        leaf += 0.68f * Exp(-280f * Dot(q + 0.25f, q + 0.25f));
        water = Lerp(water, leaf, 1f - Smoothstep(-0.035f, 0.018f, d));
    }
    Float3 c = Lerp(new Float3(0.036f, 0.067f, 0.105f), water, 1f - Smoothstep(0.492f, 0.5f, r));
    float jump = Max(0f, 1f - 3f * age);
    float height = 0.36f * Sin(jump * 3.14159f) * U.Splash;
    float jet = Max(Abs(screen.x) - 0.005f - 0.061f * Exp(22f * screen.y), Abs(screen.y + height * 0.5f) - height * 0.5f);
    float crown = Abs(Length(p * new Float2(1f, 1.7f)) - 0.106f - 0.018f * Sin(a * 9f)) - jump * 0.016f;
    c += jump * new Float3(0.74f, 1f, 1f) * (1f - Smoothstep(-0.003f, 0.003f, Min(crown, jet)));
    c += jump * 0.38f * Exp(-95f * Abs(jet));
    for (int i = 0; i < 19; i++)
    {
        float k = (float)i;
        float b = Saturate(age * 2.4f);
        Float2 drop = new Float2(Sin(51f * k) * b * 0.28f, 1.34f * b * (b - 1f) * Hash(k + 3f) * U.Splash);
        c += (1f - b) * (1f - Smoothstep(0.002f, 0.008f, Length(screen - drop)));
    }
    return new Float4(c, 1f);
}
