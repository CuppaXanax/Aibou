[Slider(0f, 2f, 0.95f)] public float Wind;
[Slider(0.5f, 1.4f, 1f)] public float Height;
[Slider(0f, 1f, 0.32f)] public float Dusk;

static float Hash(float i)
{
    return Frac(4713.6f * Sin(i * 9.321f));
}

static Float4 Image(Float2 uv)
{
    float t = U.Time;
    Float2 p = new Float2((uv.x - 0.5f) * U.Aspect, 1f - uv.y);
    float gust = U.Wind * Sin(3f * t + 11f * p.x);
    Float3 c = Lerp(new Float3(0.95f, 0.91f, 0.63f), new Float3(0.25f, 0.87f, 0.85f), p.y);
    c += 0.5f * Exp(-10f * Length(p - new Float2(0.32f, 0.87f)));
    for (int j = 0; j < 6; j++)
    {
        float layer = (float)j;
        float z = layer / 5f;
        float x = p.x + 0.066f * Sin(t * 0.33f) * (z + 0.2f);
        float hill = 0.66f - z * 0.56f + 0.092f * Sin(4f * x + layer * 1.67f);
        float blade = x * 370f + gust * (p.y - hill) * 52f;
        float grass = Hash(Floor(blade)) * (1f - Abs(Frac(blade) - 0.5f) * 2f);
        float haze = 0.72f * (1f - z) * (1f - z);
        Float3 mist = new Float3(0.51f, 0.84f, 0.79f);
        if (p.y < hill + 0.027f * grass)
        {
            Float3 lawn = Lerp(new Float3(0.12f, 0.32f, 0.13f), new Float3(0.69f, 0.8f, 0.29f),
                Saturate(0.41f + 0.31f * Sin(x * 17f + layer) + grass * 0.29f + 0.06f * gust));
            c = Lerp(lawn, mist, haze);
        }
        float stride = 0.075f + z * z * 0.32f;
        float u = x / stride + 13f * layer;
        float seed = Hash(Floor(u) + 3f);
        Float2 q = new Float2(Frac(u) - 0.5f, (p.y - hill + 0.03f) / stride);
        float h = (1.05f + 0.76f * seed) * U.Height;
        float y = q.y / h;
        q.x -= (gust + 0.65f * Sin(t * 2f + seed * 19f)) * 0.043f * y * y;
        float shadow = Length(new Float2(q.x + q.y * 1.25f, q.y * 2.2f));
        c *= 1f - 0.48f * (1f - Smoothstep(0.13f, 0.47f, shadow));
        if (y > 0f && y < 1f)
        {
            if (y < 0.5f && Abs(q.x) < 0.049f + 0.05f * Exp(-y * 24f))
            {
                c = Lerp(new Float3(0.33f, 0.17f, 0.1f) * (1f + 5f * q.x), mist, haze);
            }
            float branch = y * 6f + 0.5f * Abs(q.x) + 0.04f * Sin(14f * y + t * 3f) * U.Wind;
            float detail = 0.5f + 0.5f * Sin(87f * q.x + 12f * y + 8f * seed);
            float tier = Frac(branch + detail * 0.13f);
            float width = (1f - y) * (0.56f - 0.22f * tier) + 0.018f * detail;
            if (y > 0.17f + 0.045f * detail && Abs(q.x) < width)
            {
                float light = Saturate(0.18f + q.x + y * 0.31f + tier * 0.37f + detail * 0.11f);
                Float3 leaf = Lerp(new Float3(0.014f, 0.066f, 0.11f), new Float3(0.12f, 0.57f, 0.49f), light);
                leaf += new Float3(0.36f, 0.35f, 0.09f) * Smoothstep(0.66f, 1f, light) * seed;
                c = Lerp(leaf, mist, haze);
            }
        }
    }
    return new Float4(c * Lerp(new Float3(1f), new Float3(0.68f, 0.54f, 0.92f), U.Dusk), 1f);
}
