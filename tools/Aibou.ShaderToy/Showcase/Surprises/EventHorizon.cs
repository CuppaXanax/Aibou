[Slider(0.2f, 3f, 1.2f)] public float DiskGlow;
[Slider(-1f, 2f, 1f)] public float Doppler;
[Slider(0f, 1.5f, 0.55f)] public float Bloom;
[Slider(9f, 30f, 17f)] public float Distance;
[Colour(1f, 0.46f, 0.16f)] public Float4 Heat;

static float Hash(Float3 p)
{
    p = Frac(p * 0.1031f);
    p = p + Dot(p, p.zyx + 31.32f);
    return Frac((p.x + p.y) * p.z);
}

static float Value(Float3 p)
{
    Float3 i = Floor(p);
    Float3 f = Frac(p);
    f = f * f * (3f - 2f * f);
    Float2 o = new Float2(1f, 0f);
    return Lerp(
        Lerp(Lerp(Hash(i), Hash(i + o.xyy), f.x), Lerp(Hash(i + o.yxy), Hash(i + o.xxy), f.x), f.y),
        Lerp(Lerp(Hash(i + o.yyx), Hash(i + o.xyx), f.x), Lerp(Hash(i + o.yxx), Hash(i + o.xxx), f.x), f.y), f.z);
}

static float Cloud(Float3 p)
{
    return Value(p) * 0.5f + Value(p * 2.03f + 7f) * 0.27f + Value(p * 4.1f + 3f) * 0.15f + Value(p * 8.3f) * 0.08f;
}

// Background light from the direction a bent ray finally escapes in.
static Float3 Sky(Float3 d)
{
    Float3 colour = new Float3(0f, 0f, 0f);
    for (int layer = 0; layer < 2; layer++)
    {
        float scale = 70f + 90f * (float)layer;
        Float3 p = d * scale;
        Float3 cell = Floor(p);
        float seed = Hash(cell + (float)layer * 17f);
        Float3 centre = new Float3(Hash(cell + 3f), Hash(cell + 5f), Hash(cell + 9f)) * 0.6f + 0.2f;
        float star = Saturate(1f - Length(Frac(p) - centre) * 4.5f);
        float bright = Step(0.93f, seed) * star * star * (1f + 40f * Pow(Saturate((seed - 0.93f) * 14f), 8f));
        colour += bright * Lerp(new Float3(1f, 0.72f, 0.5f), new Float3(0.6f, 0.76f, 1f), Hash(cell + 21f));
    }
    float band = Exp(-9f * Abs(Dot(d, new Float3(0.36f, 0.86f, -0.36f))));
    float dust = Cloud(d * 5f);
    colour += band * dust * dust * new Float3(0.3f, 0.24f, 0.5f);
    colour += Pow(Cloud(d * 2.4f + 11f), 4f) * new Float3(0.05f, 0.16f, 0.3f);
    return colour;
}

static Float4 Disk(Float3 p, Float3 ray)
{
    float r = Length(p.xz);
    float edge = Smoothstep(2.9f, 3.5f, r) * (1f - Smoothstep(8f, 12.5f, r));
    if (edge <= 0f)
    {
        return new Float4(0f, 0f, 0f, 0f);
    }
    // Two phases of sheared gas are cross-faded so the spiral never winds up.
    float cycle = U.Time * 0.09f;
    float gas = 0f;
    float omega = 9f / (r * Sqrt(r));
    for (int i = 0; i < 2; i++)
    {
        float phase = Frac(cycle + 0.5f * (float)i);
        float angle = omega * (phase - 0.5f) * 11f;
        float c = Cos(angle);
        float s = Sin(angle);
        Float2 q = new Float2(c * p.x + s * p.z, c * p.z - s * p.x);
        float rings = Cloud(new Float3(q * 0.45f, r * 2.6f + 31f * (float)i));
        gas += rings * (1f - Abs(2f * phase - 1f));
    }
    gas = Smoothstep(0.22f, 0.78f, gas);
    Float3 flow = Normalize(new Float3(-p.z, 0f, p.x));
    float beta = Sqrt(0.5f / Max(r - 1f, 0.6f)) * U.Doppler;
    float shift = Sqrt(Saturate(1f - beta * beta * 0.9f)) / Max(0.25f, 1f + beta * Dot(flow, ray));
    float heat = Pow(3.2f / r, 0.9f) * shift;
    Float3 tint = Lerp(U.Heat.xyz * new Float3(0.8f, 0.35f, 0.2f), new Float3(1f, 0.93f, 0.86f), Saturate(heat * 0.95f - 0.25f));
    tint = Lerp(tint, new Float3(0.62f, 0.8f, 1.2f), Saturate(heat - 1.15f));
    float power = heat * heat * heat * (0.15f + 2.4f * gas) * U.DiskGlow * 1.8f;
    return new Float4(tint * power, edge * Saturate(0.3f + gas));
}

// Remembers the camera between drags: xy is the pointer position last held down.
static Float4 BufferD(Float2 uv)
{
    Float4 old = D.SampleLevel(Linear, new Float2(0.5f, 0.5f), 0f);
    if (old.w < 0.5f)
    {
        old = new Float4(0.5f, 0.42f, 0f, 1f);
    }
    if (U.Buttons != 0u)
    {
        old = new Float4(U.Mouse * U.InverseResolution, 1f, 1f);
    }
    else
    {
        old = new Float4(old.x, old.y, 0f, 1f);
    }
    return old;
}

static Float4 BufferA(Float2 uv)
{
    Float4 camera = D.SampleLevel(Linear, new Float2(0.5f, 0.5f), 0f);
    if (camera.w < 0.5f)
    {
        camera = new Float4(0.5f, 0.42f, 0f, 1f);
    }
    float yaw = (camera.x - 0.5f) * 6.2831853f + U.Time * 0.025f;
    float pitch = Lerp(-0.1f, 1.25f, 1f - camera.y) * 0.3f - 0.06f;
    Float2 jitter = new Float2(Frac((float)U.Frame * 0.7548777f), Frac((float)U.Frame * 0.5698403f)) - 0.5f;
    Float2 s = (uv + jitter * U.InverseResolution - 0.5f) * new Float2(2f * U.Aspect, -2f);
    Float3 ro = new Float3(Sin(yaw) * Cos(pitch), Sin(pitch), -Cos(yaw) * Cos(pitch)) * U.Distance;
    Float3 forward = Normalize(-ro);
    Float3 right = Normalize(Cross(new Float3(0.12f, 1f, 0f), forward));
    Float3 up = Cross(forward, right);
    Float3 v = Normalize(forward * 2.1f + right * s.x + up * s.y);
    Float3 p = ro;

    // Integrate a null geodesic around a Schwarzschild mass (event horizon at r = 1).
    Float3 h = Cross(p, v);
    float h2 = Dot(h, h);
    Float3 colour = new Float3(0f, 0f, 0f);
    float clear = 1f;
    float captured = 0f;
    for (int i = 0; i < 260; i++)
    {
        float r2 = Dot(p, p);
        float r = Sqrt(r2);
        if (r < 1f)
        {
            captured = 1f;
            break;
        }
        if (r > U.Distance + 6f || clear < 0.01f)
        {
            break;
        }
        float dt = Clamp(0.09f * r, 0.035f, 1.1f);
        dt = Min(dt, Max(0.05f, 0.35f * Abs(p.y) + 0.05f * r));
        Float3 previous = p;
        v += p * (-1.5f * h2 / (r2 * r2 * r)) * dt;
        p += v * dt;
        if (previous.y * p.y < 0f)
        {
            Float3 hit = Lerp(previous, p, previous.y / (previous.y - p.y));
            Float4 disk = Disk(hit, Normalize(v));
            colour += clear * disk.w * disk.xyz;
            clear *= 1f - disk.w * 0.88f;
        }
    }
    if (captured < 0.5f)
    {
        colour += clear * Sky(Normalize(v));
    }
    colour = Min(colour, new Float3(24f, 24f, 24f));
    float keep = U.Frame == 0u ? 0f : (camera.z > 0.5f ? 0.3f : 0.84f);
    return new Float4(Lerp(colour, A.SampleLevel(Linear, uv, 0f).xyz, keep), 1f);
}

static Float4 BufferB(Float2 uv)
{
    Float3 sum = new Float3(0f, 0f, 0f);
    float total = 0f;
    for (int i = -14; i <= 14; i++)
    {
        float x = (float)i;
        float w = Exp(-x * x * 0.018f) + 0.16f * Exp(-x * x * 0.003f);
        Float3 c = A.SampleLevel(Linear, uv + new Float2(x * 0.0042f / U.Aspect, 0f), 0f).xyz;
        sum += w * Max(c - 0.55f, new Float3(0f, 0f, 0f));
        total += w;
    }
    return new Float4(sum / total, 1f);
}

static Float4 BufferC(Float2 uv)
{
    Float3 sum = new Float3(0f, 0f, 0f);
    float total = 0f;
    for (int i = -14; i <= 14; i++)
    {
        float y = (float)i;
        float w = Exp(-y * y * 0.018f) + 0.16f * Exp(-y * y * 0.003f);
        sum += w * B.SampleLevel(Linear, uv + new Float2(0f, y * 0.0042f), 0f).xyz;
        total += w;
    }
    return new Float4(sum / total, 1f);
}

static Float4 Image(Float2 uv)
{
    Float3 c = A.SampleLevel(Linear, uv, 0f).xyz + C.SampleLevel(Linear, uv, 0f).xyz * U.Bloom;
    c = c * (2.51f * c + 0.03f) / (c * (2.43f * c + 0.59f) + 0.14f);
    Float2 q = uv - 0.5f;
    c = Pow(Saturate(c), new Float3(0.4545f, 0.4545f, 0.4545f)) * (1f - 0.55f * Dot(q, q));
    return new Float4(c, 1f);
}
