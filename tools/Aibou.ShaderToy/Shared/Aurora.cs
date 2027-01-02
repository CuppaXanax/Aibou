[Slider(0f, 2f, 1f)] public float Glow;
[Colour(0.12f, 0.91f, 0.98f)] public Float4 Tint;
[Point(0.5f, 0.5f)] public Float2 Center;
[Toggle(true)] public float Ripple;

static Float4 Image(Float2 uv)
{
    float x = (uv.x - U.Center.x) * U.Aspect;
    float y = uv.y - U.Center.y;
    float t = U.Time * 0.65f;
    Float3 color = new Float3(0.025f, 0.04f, 0.11f);
    for (int i = 0; i < 12; i++)
    {
        float k = (float)i / 12f;
        float phase = 4f * x + t + k * 2.6f;
        float wave = 0.19f * Sin(phase)
            + U.Ripple * 0.09f * Cos(7f * x - t + k)
            + 0.18f * (k - 0.5f);
        float d = Abs(y - wave);
        float light = 0.0012f / (0.002f + d)
            + 0.002f / (0.04f + d);
        Float3 tint = new Float3(U.Tint.x + k,
            U.Tint.y - k * 0.79f, U.Tint.z);
        color = color + tint * light * U.Glow;
    }
    return new Float4(color.x, color.y, color.z, 1f);
}
