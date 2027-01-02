[Slider(-2f, 2f, 0.58f)] public float Tumble;
[Slider(0f, 2f, 1.13f)] public float Heat;
[Slider(0.2f, 1.3f, 1f)] public float Scale;

static Float3 Turn(Float3 p, float t)
{
    Float3 q = new Float3(p.x * Cos(t) - p.z * Sin(t), p.y, p.z * Cos(t) + p.x * Sin(t));
    float a = 0.74f * t;
    return new Float3(q.x, q.y * Cos(a) - q.z * Sin(a), q.z * Cos(a) + q.y * Sin(a));
}

static float Digit(Float2 p, int n)
{
    int bits = 63;
    if (n == 1) bits = 6;
    if (n == 2) bits = 91;
    if (n == 3) bits = 79;
    if (n == 4) bits = 102;
    if (n == 5) bits = 109;
    if (n == 6) bits = 125;
    if (n == 7) bits = 7;
    if (n == 8) bits = 127;
    if (n == 9) bits = 111;
    float d = 8f;
    for (int i = 0; i < 7; i++)
    {
        if ((bits & (1 << i)) != 0)
        {
            Float2 a = new Float2(0f, 0f);
            if (i == 0) a.y = -2f;
            if (i == 3) a.y = 2f;
            if (i == 1 || i == 2) a.x = 1f;
            if (i == 4 || i == 5) a.x = -1f;
            if (i == 1 || i == 5) a.y = -1f;
            if (i == 2 || i == 4) a.y = 1f;
            Float2 b = Abs(p - a);
            Float2 extent = a.x == 0f ? new Float2(0.83f, 0f) : new Float2(0f, 0.83f);
            d = Min(d, Length(Max(b - extent, new Float2(0f, 0f))));
        }
    }
    return 1f - Smoothstep(0.17f, 0.33f, d);
}

static Float3 Plane(int i, int kind)
{
    float x = (i & 1) == 0 ? 1f : -1f;
    float y = (i & 2) == 0 ? 1f : -1f;
    float z = (i & 4) == 0 ? 1f : -1f;
    if (kind == 1)
    {
        if (i < 2) return new Float3(x, 0f, 0f);
        if (i < 4) return new Float3(0f, x, 0f);
        return new Float3(0f, 0f, x);
    }
    if (kind == 4 || (kind == 2 && i < 8)) return Normalize(new Float3(x, y, z));
    float golden = kind == 2 ? 2.618034f : 1.618034f;
    Float3 v = Normalize(new Float3(x, y * golden, 0f));
    int k = kind == 2 ? i - 8 : i;
    if (k < 4) return v;
    if (k < 8) return new Float3(v.y, 0f, v.x);
    return new Float3(0f, v.x, v.y);
}

static Float3 Die(Float2 p, int kind, Float3 bg)
{
    float t = U.Tumble * U.Time + (float)kind * 7.18f;
    Float3 o = Turn(new Float3(p, -4f), t);
    Float3 ray = Turn(new Float3(0f, 0f, 1f), t);
    int faces = 12;
    if (kind == 1) faces = 6;
    if (kind == 2) faces = 20;
    if (kind == 4) faces = 8;
    float enter = -10f;
    float exit = 10f;
    float second = -10f;
    int face = 0;
    for (int i = 0; i < faces; i++)
    {
        Float3 n = Plane(i, kind);
        float slope = Dot(ray, n);
        float h = (1f - Dot(o, n)) / slope;
        if (slope < 0f)
        {
            second = Max(second, Min(h, enter));
            if (h > enter)
            {
                face = i;
                enter = h;
            }
        }
        else exit = Min(exit, h);
    }
    if (exit < enter) return bg;
    Float3 hit = o + enter * ray;
    Float3 normal = Plane(face, kind);
    Float3 side = Normalize(Cross(normal, new Float3(0.12f, 1f, 0.075f)));
    Float2 q = new Float2(Dot(hit, side), Dot(hit, Cross(side, normal)));
    float edge = Min(enter - second, exit - enter);
    float a = Atan2(p.y, p.x) + Dot(hit, ray) * 0.32f;
    float r = Length(p + 0.17f * q);
    float fire = Sin(5f * a + 1.7f * Sin(4f * a - U.Time) + 0.59f * Sin(17f * a + U.Time + r * 4f));
    float heat = U.Heat * Exp(-2.1f * r) * (1.13f + fire * 0.72f);
    Float3 col = new Float3(0.21f, 0.009f, 0.035f) + new Float3(heat * 2.6f, heat * heat, heat * heat * heat * 0.29f);
    col += new Float3(1f, 0.54f, 0.1f) * Exp(-23f * edge);
    col += 0.75f * Pow(Saturate(Dot(normal, Turn(Normalize(new Float3(-0.41f, -0.57f, -0.71f)), t))), 22f);
    Float2 text = q * (kind == 2 ? 12f : 8f);
    int value = face + 1;
    float white = Digit(text, value);
    if (value >= 10)
    {
        white = Max(Digit(text + new Float2(1.38f, 0f), value / 10), Digit(text - new Float2(1.38f, 0f), value % 10));
    }
    col *= 1f - 0.66f * Exp(-2.8f * Dot(q, q));
    return Lerp(col, new Float3(1f, 1f, 1f), white);
}

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    Float3 c = new Float3(0.035f, 0.02f, 0.055f) + 0.12f * Exp(-6f * Dot(p, p));
    for (int i = 0; i < 5; i++)
    {
        Float2 center = new Float2(0f, 0f);
        if (i != 2) center = new Float2(i % 2 == 0 ? -0.266f : 0.266f, i < 2 ? -0.255f : 0.255f);
        if (i > 2) center.x = -center.x;
        float size = i == 2 ? 0.158f : 0.112f;
        Float2 local = (p - center) / (size * U.Scale);
        c += new Float3(0.45f, 0.05f, 0.023f) * Exp(-0.78f * Dot(local, local));
        if (Dot(local, local) < 3.1f) c = Die(local, i, c);
    }
    return new Float4(c, 1f);
}
