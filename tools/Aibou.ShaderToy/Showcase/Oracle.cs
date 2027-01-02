[Slider(-2f, 2f, 0.49f)] public float Spin;
[Slider(1.01f, 2.1f, 1.54f)] public float Index;
[Slider(0f, 2f, 0.89f)] public float Iridescence;

static Float3 Turn(Float3 p, float t)
{
    Float3 v = new Float3(Cos(t) * p.x - Sin(t) * p.z, p.y, Sin(t) * p.x + Cos(t) * p.z);
    float a = 0.46f * Sin(t * 1.72f);
    return new Float3(v.x, Cos(a) * v.y - Sin(a) * v.z, Sin(a) * v.y + Cos(a) * v.z);
}

static float Skull(Float2 p)
{
    Float2 q = new Float2(Abs(p.x), p.y);
    float dome = Length(q + new Float2(0f, 0.12f)) - 0.69f;
    float jaw = Max(q.x - 0.41f, Abs(q.y - 0.43f) - 0.31f);
    float eye = Length(q - new Float2(0.3f, 0f)) - 0.22f;
    float nose = Max(q.x - 0.076f, Abs(q.y - 0.25f) - 0.098f);
    float teeth = Max(Abs(q.x - 0.146f) - 0.042f, 0.516f - q.y);
    return Max(Min(dome, jaw), -Min(eye, Min(nose, teeth)));
}

static Float3 Studio(Float3 ray)
{
    float panel = Pow(Saturate(Cos(13f * ray.x + ray.z * 6f)), 16f);
    return new Float3(0.11f, 0.17f, 0.26f) + panel * 0.54f + Smoothstep(0.47f, 0.57f, Abs(ray.y));
}

static Float3 Core(Float3 hit, Float3 ray)
{
    float h = Dot(hit, ray);
    float det = h * h + 0.73f - Dot(hit, hit);
    if (det < 0f) return Studio(ray);
    Float3 n = Normalize(hit - ray * (h + Sqrt(det)));
    Float3 c = new Float3(0.029f, 0.014f, 0.062f);
    Float2 p = n.xy * 1.64f;
    if (Abs(n.x) > Abs(n.z)) p = new Float2(n.z, n.y) * 1.64f;
    float eight = Abs(Length(new Float2(p.x, Abs(p.y) - 0.269f)) - 0.28f) - 0.094f;
    float mark = Max(Length(p) - 0.89f, -eight);
    if (Abs(n.x) > Abs(n.z)) mark = Skull(p);
    c += 0.93f * (1f - Smoothstep(-0.016f, 0.016f, mark));
    c += 0.24f * Studio(Reflect(ray, n)) * Pow(1f + Dot(ray, n), 1.7f);
    return c;
}

static Float4 Image(Float2 uv)
{
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    float t = U.Time * U.Spin;
    Float3 origin = Turn(new Float3(0f, 0f, -5.6f), t);
    Float3 ray = Turn(Normalize(new Float3(p, 1.46f)), t);
    Float3 c = new Float3(0.046f, 0.042f, 0.098f) + new Float3(0.17f, 0.25f, 0.29f) * Exp(-6f * Dot(p, p));
    float front = 0f;
    float back = 12f;
    float other = 0f;
    Float3 normal = ray;
    for (int i = 0; i < 12; i++)
    {
        float x = (i & 1) == 0 ? 1f : -1f;
        float y = (i & 2) == 0 ? 1f : -1f;
        Float3 n = Normalize(new Float3(x, 1.618034f * y, 0f));
        if (i >= 4) n = new Float3(n.z, n.x, n.y);
        if (i >= 8) n = new Float3(n.z, n.x, n.y);
        float slope = Dot(n, ray);
        float distance = (1.04f - Dot(n, origin)) / slope;
        if (slope < 0f)
        {
            other = Max(other, Min(front, distance));
            if (distance > front)
            {
                front = distance;
                normal = n;
            }
        }
        else back = Min(back, distance);
    }
    if (front < back)
    {
        Float3 hit = origin + ray * front;
        Float3 refracted = Refract(ray, normal, 1f / U.Index);
        float edge = Min(front - other, back - front);
        float fresnel = Pow(1f + Dot(ray, normal), 2f);
        Float3 rainbow = 0.54f + 0.45f * Cos(5f * hit + new Float3(0f, 2f, 4f) + t);
        c = Core(hit, refracted);
        c = Lerp(c, Studio(Reflect(ray, normal)), 0.052f + 0.54f * fresnel);
        c += U.Iridescence * rainbow * (0.14f + 0.24f * fresnel + 1.07f * Exp(-18f * edge));
        c += 0.71f * Exp(-78f * edge);
    }
    return new Float4(c, 1f);
}
