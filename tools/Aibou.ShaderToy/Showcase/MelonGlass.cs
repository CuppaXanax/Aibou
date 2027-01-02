[Slider(0.2f, 1.6f, 0.62f)] public float Rotation;
[Slider(4f, 26f, 13f)] public float Cuts;
[Slider(0f, 2f, 1.26f)] public float Gleam;

static Float3 Hash3(Float3 p)
{
    Float3 q = new Float3(Dot(p, new Float3(12.7f, 31.1f, 7.47f)), Dot(p, new Float3(26.9f, 18.3f, 24.6f)),
        Dot(p, new Float3(11.3f, 27.1f, 12.4f)));
    return Frac(new Float3(Sin(q.x), Sin(q.y), Sin(q.z)) * 437.5f);
}

// A sector of the melon: apex at the top, rind along the arc, flat cut faces either side.
static float Wedge(Float3 p)
{
    float sides = 0.82f * Abs(p.x) - 0.57f * p.y;
    float slab = Abs(p.z) - 0.02f - 0.2f * Saturate(p.y);
    return Max(Max(Length(p) - 0.92f, sides), slab * 0.96f);
}

// Splits space into shards. Returns the shard's random value and the distance to its edge.
static Float4 Shard(Float3 p)
{
    Float3 cell = Floor(p);
    float near = 9f;
    float next = 9f;
    Float3 id = new Float3(0f, 0f, 0f);
    for (int i = 0; i < 27; i++)
    {
        int row = i / 3;
        Float3 g = cell + new Float3((float)(i - row * 3) - 1f, (float)(row - row / 3 * 3) - 1f, (float)(row / 3) - 1f);
        Float3 h = Hash3(g);
        Float3 to = g + h - p;
        float d = Dot(to, to);
        if (d < near)
        {
            next = near;
            near = d;
            id = h;
        }
        else if (d < next)
        {
            next = d;
        }
    }
    return new Float4(id.x, id.y, id.z, Sqrt(next) - Sqrt(near));
}

static Float3 Studio(Float3 d)
{
    Float3 c = Lerp(new Float3(0.16f, 0.01f, 0.07f), new Float3(1f, 0.42f, 0.3f), Saturate(0.5f - 0.6f * d.y));
    c += new Float3(1f, 0.8f, 0.34f) * 2.1f * Pow(Saturate(Dot(d, Normalize(new Float3(0.5f, -0.5f, -0.7f)))), 9f);
    return c + new Float3(1f, 0.5f, 0.82f) * 1.3f * Pow(Saturate(Dot(d, Normalize(new Float3(-0.8f, -0.1f, -0.5f)))), 12f);
}

static Float3 Spin(Float3 p, float a)
{
    return new Float3(p.x * Cos(a) + p.z * Sin(a), p.y, p.z * Cos(a) - p.x * Sin(a));
}

static Float3 Crystal(Float3 p, Float3 rd, Float3 n, float turn)
{
    Float3 total = new Float3(0f, 0f, 0f);
    Float3 inward = Normalize(rd - 0.45f * n);
    float weight = 0.62f;
    for (int layer = 0; layer < 3; layer++)
    {
        Float3 q = p + inward * (0.085f * (float)layer);
        Float4 s = Shard(q * (U.Cuts * 0.72f));
        Float3 tilt = new Float3(s.x, s.y, s.z) - 0.5f;
        Float3 facet = Normalize(n + tilt * 2.6f);
        Float3 light = Studio(Spin(Reflect(rd, facet), -turn));
        float rind = Smoothstep(0.765f, 0.775f, Length(q));
        float pale = Smoothstep(0.72f, 0.74f, Length(q)) * (1f - rind);
        Float3 dye = Lerp(new Float3(0.95f, 0.05f, 0.2f), new Float3(0.16f, 0.72f, 0.1f), rind);
        dye = Lerp(dye, new Float3(1f, 0.93f, 0.62f), pale);
        Float3 c = dye * (0.03f + 0.75f * s.y * s.y * s.y) + dye * light * (0.2f + 0.6f * s.x);
        c += light * light * 0.34f * s.z * U.Gleam;
        c += (dye + 0.25f) * 0.34f * U.Gleam * Exp(-38f * s.w);
        total += c * weight;
        weight *= 0.55f;
    }
    return total;
}

static Float4 Image(Float2 uv)
{
    float turn = U.Time * U.Rotation - 2f;
    Float2 p = (uv - 0.5f) * new Float2(U.Aspect, 1f);
    Float3 c = Lerp(new Float3(0.13f, 0.016f, 0.18f), new Float3(1f, 0.56f, 0.41f), Saturate(0.65f - p.y));
    c += new Float3(0.68f, 0.57f, 0.51f) * Exp(-11f * Abs(p.y - 0.12f));
    if (p.y > 0.12f)
    {
        Float2 grid = Abs(Frac(new Float2(p.x, 0.4f) * 5f / (0.19f + p.y)) - 0.5f);
        c = new Float3(0.13f, 0.014f, 0.15f) + 0.12f * Exp(-41f * Min(grid.x, grid.y));
    }
    c += new Float3(0.6f, 0.07f, 0.2f) * Exp(-9f * Dot(p, p));

    Float3 ro = Spin(new Float3(0f, 0.46f, -2.7f), turn);
    Float3 rd = Spin(Normalize(new Float3(p.x, p.y, 2.35f)), turn);
    float travel = 1.6f;
    float closest = 1f;
    for (int i = 0; i < 72; i++)
    {
        float d = Wedge(ro + rd * travel);
        closest = Min(closest, d);
        if (d < 0.0006f || travel > 4f)
        {
            break;
        }
        travel += d;
    }
    if (closest < 0.0006f)
    {
        Float3 hit = ro + rd * travel;
        Float2 e = new Float2(0.0015f, 0f);
        float here = Wedge(hit);
        Float3 n = Normalize(new Float3(Wedge(hit + new Float3(e.x, 0f, 0f)) - here,
            Wedge(hit + new Float3(0f, e.x, 0f)) - here, Wedge(hit + new Float3(0f, 0f, e.x)) - here));
        float rim = Pow(1f - Saturate(-Dot(n, rd)), 4f);
        c = Crystal(hit, rd, n, turn) + new Float3(1f, 0.6f, 0.55f) * rim * 0.5f;
        float inner = Max(0.82f * Abs(hit.x) - 0.57f * hit.y, Length(hit) - 0.92f);
        float face = Abs(Abs(hit.z) - 0.02f - 0.2f * Saturate(hit.y));
        c += new Float3(1f, 0.85f, 0.7f) * 0.7f * Exp(-170f * Max(Abs(inner), face));
    }
    else
    {
        c += new Float3(1f, 0.16f, 0.3f) * 0.3f * Exp(-26f * closest);
    }
    c = c / (1f + 0.22f * c);
    return new Float4(c, 1f);
}
