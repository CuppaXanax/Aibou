[Slider(0f, 1.6f, 0.47f)] public float Spin;
[Slider(0f, 2f, 1f)] public float Sheen;
[Slider(0f, 1f, 0.52f)] public float Transparency;

static Float3 Rotate(Float3 p, float a, float b)
{
    Float3 v = new Float3(Cos(a) * p.x - Sin(a) * p.z, p.y, Sin(a) * p.x + Cos(a) * p.z);
    return new Float3(v.x, Cos(b) * v.y - Sin(b) * v.z, Sin(b) * v.y + Cos(b) * v.z);
}

static float Mark(Float2 p)
{
    Float2 q = p + new Float2(0f, 0.258f);
    float arc = Max(Abs(Length(q) - 0.313f) - 0.109f, q.y - 0.013f);
    Float2 a = q - new Float2(0.313f, 0f);
    Float2 dir = new Float2(-0.313f, 0.306f);
    float elbow = Length(a - dir * Saturate(Dot(a, dir) / Dot(dir, dir))) - 0.107f;
    float stem = Max(Abs(p.x) - 0.105f, Abs(p.y - 0.128f) - 0.122f);
    float dot = Max(Abs(p.x), Abs(p.y - 0.468f)) - 0.112f;
    return Min(Min(arc, elbow), Min(stem, dot));
}

static Float3 Face(Float3 hit, float t)
{
    Float3 h = Abs(hit);
    Float2 q = hit.xy;
    if (h.x > h.y && h.x > h.z)
    {
        q = new Float2(hit.z, hit.y);
    }
    else if (h.y > h.z)
    {
        q = new Float2(hit.x, hit.z * Sign(hit.y));
    }
    float edge = Max(Abs(q.x), Abs(q.y));
    float dots = Length(Frac(q * 3.5f) - 0.5f);
    float phase = 2.7f * q.x + q.y + 3f * t + hit.z * 1.9f;
    Float3 film = 0.53f + 0.43f * Cos(phase + new Float3(0f, 2.09f, 4.19f));
    Float3 c = new Float3(0.16f, 0.11f, 0.47f) + film * 0.66f;
    c *= 0.7f + 0.3f * Smoothstep(0.29f, 0.34f, dots);
    c += U.Sheen * (0.57f * Exp(-25f * Abs(edge - 0.91f)) + 0.94f * Exp(-54f * Abs(edge - 0.993f)));
    c += U.Sheen * Pow(Saturate(Sin(phase)), 14f) * 0.6f;
    float d = Mark(q);
    c = Lerp(c, new Float3(0.08f, 0.21f, 0.58f), 1f - Smoothstep(0.05f, 0.06f, d));
    return Lerp(c, new Float3(0.96f, 1f, 1f) - 0.29f * q.y, 1f - Smoothstep(-0.01f, 0.01f, d));
}

static Float4 Image(Float2 uv)
{
    Float2 q = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    float a = U.Time * U.Spin;
    float b = 0.42f + 0.23f * Cos(a);
    Float3 eye = Rotate(new Float3(0f, 0f, -5.8f), a, b);
    Float3 ray = Rotate(Normalize(new Float3(q, 1.48f)), a, b);
    Float3 lo = (-1f - eye) / ray;
    Float3 hi = (1f - eye) / ray;
    Float3 near = Min(lo, hi);
    Float3 far = Max(lo, hi);
    float start = Max(near.x, Max(near.y, near.z));
    float end = Min(far.x, Min(far.y, far.z));
    Float3 c = new Float3(0.035f, 0.024f, 0.12f) + new Float3(0.32f, 0.16f, 0.42f) * Exp(-5f * Dot(q, q));
    if (start < end)
    {
        Float3 front = Face(eye + start * ray, a);
        Float3 back = Face(eye + end * ray, a);
        c = front * 0.92f + back * U.Transparency * 0.39f;
    }
    return new Float4(c, 1f);
}
