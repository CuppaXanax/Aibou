[Point(0.15f, 0.28f)] public Float2 Start;
[Point(0.85f, 0.72f)] public Float2 End;
[Slider(0f, 8f, 3.5f)] public float Twists;
[Slider(0.01f, 0.2f, 0.077f)] public float Width;
[Slider(-3f, 3f, 0.93f)] public float Flow;

static Float4 Image(Float2 uv)
{
    Float2 metric = new Float2(U.Aspect, 1f);
    Float2 p = (uv - U.Start) * metric;
    Float2 axis = (U.End - U.Start) * metric;
    float len = Max(0.0001f, Length(axis));
    float x = Saturate(Dot(p, axis) / (len * len));
    float t = U.Flow * U.Time;
    Float2 normal = new Float2(-axis.y, axis.x) / len;
    float envelope = Sin(3.14159f * x);
    Float3 color = new Float3(0.025f, 0.014f, 0.066f);
    float closest = -2f;
    for (int i = 0; i < 6; i++)
    {
        float k = (float)i;
        float phase = 6.28318f * U.Twists * x - 2.3f * t + k * 1.0472f;
        float arc = Sin(6f * x + t) * 0.73f + 0.37f * Cos(10f * x - t);
        float wave = arc + 0.58f * Sin(phase) + 0.15f * Sin(2f * phase + k);
        float z = Cos(phase);
        float d = Length(p - axis * x - normal * U.Width * envelope * wave);
        float pulse = Pow(Saturate(Cos(x * 24f - 5f * t + k)), 12f);
        Float3 tint = 0.58f + 0.42f * Cos(new Float3(0f, 2.09f, 4.19f) + k * 0.6f + t * 0.52f);
        float w = 0.0025f + 0.0016f * (1f + z) + pulse * 0.0015f;
        color += tint * (0.26f + pulse) * Exp(-52f * d);
        if (d < w * 2.3f && z > closest)
        {
            color = Lerp(color, tint * (1.13f + 0.41f * z) + pulse, 1f - Smoothstep(w, w * 2.2f, d));
            closest = z;
        }
    }
    float r = Min(Length(p), Length(p - axis));
    color += new Float3(0.83f, 1f, 0.92f) * (1.9f * Exp(-50f * r) + Exp(-380f * Abs(r - 0.027f)));
    return new Float4(color, 1f);
}
