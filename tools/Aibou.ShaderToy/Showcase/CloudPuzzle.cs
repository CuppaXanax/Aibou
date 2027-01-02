[Slider(0f, 1f, 0.66f)] public float Pieces;
[Slider(0f, 1f, 0.62f)] public float Turn;
[Slider(0f, 2f, 0.6f)] public float Breeze;

static float Hash(Float2 p)
{
    Float2 q = Frac(p * new Float2(0.1237f, 0.3171f));
    q += Dot(q, new Float2(q.y, q.x) + 27.3f);
    return Frac((q.x + q.y) * q.x);
}

// A round knob on a narrow neck, reaching in from the cell edge at along = 0.5.
static bool Tab(float along, float across)
{
    float knob = Length(new Float2(along - 0.325f, across)) - 0.125f;
    float neck = Max(Abs(across) - 0.045f - 0.9f * Abs(along - 0.41f) * Abs(along - 0.41f) * 6f, 0.33f - along);
    return Min(knob, neck) < 0f;
}

static bool OnBoard(Float2 cell)
{
    return Min(cell.x, cell.y) > -0.5f && Max(cell.x, cell.y) < 5.5f;
}

static float Clouds(Float2 p)
{
    float n = 0f;
    float amp = 0.55f;
    for (int i = 0; i < 5; i++)
    {
        Float2 g = Floor(p);
        Float2 f = Frac(p);
        f = f * f * (3f - 2f * f);
        float a = Lerp(Hash(g), Hash(g + new Float2(1f, 0f)), f.x);
        float b = Lerp(Hash(g + new Float2(0f, 1f)), Hash(g + 1f), f.x);
        n += amp * Lerp(a, b, f.y);
        amp *= 0.5f;
        p = new Float2(p.y + p.x * 1.8f, p.y * 1.8f - p.x);
    }
    return n;
}

static Float4 Image(Float2 uv)
{
    float t = U.Time;
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    Float2 wind = new Float2(t * U.Breeze * 0.23f, 0f);
    float clouds = Clouds(p * 4.6f + wind);
    Float3 sky = Lerp(new Float3(0f, 0.59f, 0.97f), new Float3(0.3f, 1f, 0.94f), uv.y);
    sky = Lerp(sky, new Float3(0.93f, 1f, 0.98f), Smoothstep(0.51f, 0.62f, clouds));
    float yaw = U.Turn * Sin(0.6f * t);
    float lean = 0.21f * Cos(t * 0.5f);
    Float2 q = new Float2(p.x + lean * p.y, p.y - lean * p.x);
    q /= 0.78f + q.x * yaw * 0.51f;
    q.x /= Cos(yaw);
    Float2 b = Abs(q) - 0.5f;
    float border = Max(b.x, b.y);
    Float2 g = q * 6f + 3f;
    Float2 cell = Floor(g);
    Float2 f = Frac(g) - 0.5f;
    Float2 sign = Sign(f);
    Float2 cut = Abs(f);
    Float2 x = new Float2(sign.x, 0f);
    Float2 y = new Float2(0f, sign.y);
    if (Tab(cut.x, f.y) && OnBoard(cell + x) && Sign(Hash(cell + x * 0.5f) - 0.5f) == sign.x)
    {
        cell += x;
    }
    else if (Tab(cut.y, f.x) && OnBoard(cell + y) && Sign(Hash(cell + y * 0.5f) - 0.5f) == sign.y)
    {
        cell += y;
    }
    float seed = Hash(cell + 6f);
    float inside = Step(seed, U.Pieces + 0.14f * Sin(t + 0.8f * cell.y));
    float seam = Saturate(Length(Fwidth(cell)));
    float fire = Clouds(q * 5f - wind);
    Float3 sunset = Lerp(new Float3(0.19f, 0.006f, 0.19f), new Float3(0.75f, 0.025f, 0.41f), 0.8f * uv.y);
    sunset = Lerp(sunset, new Float3(1f, 0.64f, 0.09f) * fire * 1.65f, Smoothstep(0.48f, 0.66f, fire));
    Float3 c = Lerp(sky, sunset * (0.88f + seed * 0.14f) - 0.1f * seam, inside * Step(border, 0f));
    return new Float4(c + 0.55f * Exp(-Abs(border) * 540f), 1f);
}
