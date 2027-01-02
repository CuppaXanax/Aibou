[Slider(0.12f, 1.8f, 0.54f)] public float Tempo;
[Slider(0.01f, 0.12f, 0.046f)] public float Stroke;
[Slider(0f, 1f, 0.24f)] public float Hue;

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    Float3 c = new Float3(0.024f, 0.018f, 0.062f) + 0.063f * Exp(-Length(p) * 4f);
    for (int i = 0; i < 9; i++)
    {
        float k = (float)i;
        float cycle = U.Time * U.Tempo + k * 0.372f;
        float age = Frac(cycle);
        float seed = Floor(cycle) * 1.89f + k * 13.72f;
        Float2 center = new Float2(0.405f * Sin(seed), 0.313f * Cos(1.73f * seed));
        Float2 q = (p - center) / (0.1f + 0.099f * Frac(6.37f * seed));
        float r = Length(q);
        float angle = Atan2(q.y, q.x) + seed + 1.46f * age;
        float radius = 1f - (1f - age) * (1f - age);
        float ring = Abs(r - radius) - U.Stroke * (1f - age);
        float arms = 4f + 4f * Step(0.46f, Frac(seed));
        float a = Mod(angle + 3.14159f / arms, 6.28318f / arms) - 3.14159f / arms;
        Float2 v = r * new Float2(Cos(a), Sin(a));
        float tail = Max(0f, v.x - radius * 0.89f);
        float spike = Length(new Float2(tail, v.y)) - (1f - age) * U.Stroke * (3.4f - 3f * v.x);
        spike = Max(spike, age * age - v.x);
        float bead = Length(v - new Float2(radius * 1.14f, 0f)) - 0.097f * (1f - age);
        float d = Min(Min(ring, spike), bead);
        Float3 hue = 0.51f + 0.49f * Cos(new Float3(0f, 2.094f, 4.188f) + 6.28318f * U.Hue + seed);
        float fade = 1f - Smoothstep(0.63f, 1f, age);
        c += fade * hue * hue * (1.83f * (1f - Smoothstep(-0.01f, 0.01f, d)) + 0.45f * Exp(-Max(d, 0f) * 15f));
        c += 1.4f * Exp(-4f * r - age * 13f);
    }
    return new Float4(c, 1f);
}
