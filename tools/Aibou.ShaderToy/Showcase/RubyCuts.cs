[Slider(0f, 2f, 0.56f)] public float Spin;
[Slider(0f, 2f, 1.18f)] public float Fire;
[Colour(0.88f, 0.013f, 0.21f)] public Float4 Body;

static Float4 Image(Float2 uv)
{
    Float2 layout = uv * new Float2(3f, 2f);
    float id = Floor(layout.x) + 3f * Floor(layout.y);
    Float2 p = Frac(layout) - 0.5f;
    p.y *= 1.5f / U.Aspect;
    float t = U.Time * U.Spin;
    float sides = 3f + Mod(id * 3f, 7f);
    float a = Atan2(p.y, p.x) + t * 0.31f + id;
    if (id == 3f)
    {
        p.x *= 1.46f;
        p.y *= 0.82f;
        a = Atan2(p.y, p.x) + 0.15f * Sin(t);
    }
    float stepAngle = 6.283185f / sides;
    float index = Floor(a / stepAngle + 0.5f);
    float ray = a - stepAngle * index;
    float radius = 0.41f * Cos(0.5f * stepAngle);
    float d = Length(p) * Cos(ray) / radius;
    float band = Floor(3.2f * d);
    float split = Step(0f, Sin(ray) * d + 0.53f * (d - 0.79f));
    float normal = index * stepAngle + 0.71f * split + 0.7f * band;
    float sun = Sin(normal + t * 1.8f + id);
    float flash = Cos(3f * normal - t * 2f + id * 3f + 1.6f * band);
    Float3 ruby = U.Body.xyz * (0.47f + 0.47f * sun + 0.39f * d) + new Float3(0.062f, 0.008f, 0.15f);
    ruby += U.Fire * (new Float3(1f, 0.52f, 0.13f) * Pow(Saturate(flash), 9f)
        + new Float3(0.54f, 0.95f, 1f) * Pow(Saturate(-sun), 12f));
    if (d < 0.59f)
    {
        float light = Saturate(0.5f + p.y * 2f + 0.34f * Sin(t * 2f + id));
        ruby = Lerp(new Float3(0.16f, 0.003f, 0.12f), U.Body.xyz + 0.28f, light);
        ruby += U.Fire * Pow(light, 4f);
    }
    float rim = Exp(-85f * Abs(d - 1f));
    Float3 baseColor = new Float3(0.046f, 0.035f, 0.069f) + 0.056f * uv.y;
    baseColor *= 1f - 0.54f * Exp(-15f * Dot(p - 0.055f, p - 0.055f));
    Float3 c = Lerp(baseColor, ruby, 1f - Smoothstep(0.993f, 1.008f, d));
    return new Float4(c + rim * new Float3(1f, 0.45f, 0.28f), 1f);
}
