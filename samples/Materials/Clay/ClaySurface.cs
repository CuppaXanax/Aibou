using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Samples.Materials;

[ShaderModule]
internal static class ClaySurface
{
    internal const uint Shape = 1u, Ridges = 2u, Polish = 4u, Pores = 8u, Highlights = 16u;
    internal const uint Pigment = 32u, Wax = 64u, Tools = 128u;
    internal const uint All = Shape | Ridges | Polish | Pores | Highlights | Pigment | Wax | Tools;

    internal static float Hash(Float3 cell)
    {
        Float3 q = Frac(cell * new Float3(.1031f, .103f, .0973f));
        q += new Float3(Dot(q, q.yzx + new Float3(33.33f)));
        return Frac((q.x + q.y) * q.z);
    }

    internal static float Knead(Float3 p)
    {
        Float3 cell = Floor(p);
        Float3 t = Frac(p);
        t = t * t * (new Float3(3f) - t * 2f);
        Float3 x = new Float3(1f, 0f, 0f);
        Float3 y = new Float3(0f, 1f, 0f);
        Float3 z = new Float3(0f, 0f, 1f);
        return Lerp(
            Lerp(Lerp(Hash(cell), Hash(cell + x), t.x), Lerp(Hash(cell + y), Hash(cell + x + y), t.x), t.y),
            Lerp(Lerp(Hash(cell + z), Hash(cell + x + z), t.x), Lerp(Hash(cell + y + z), Hash(cell + x + y + z), t.x), t.y), t.z);
    }

    // Improved Perlin's edge gradients. Hash lattice corners, not the sample position.
    static float Gradient(uint hash, Float3 d)
    {
        hash = (hash ^ (hash >> 16)) * 2246822519u;
        uint h = (hash ^ (hash >> 13)) & 15u;
        float u = h < 8u ? d.x : d.y;
        float v = h < 4u ? d.y : (h == 12u || h == 14u ? d.x : d.z);
        return ((h & 1u) == 0u ? u : -u) + ((h & 2u) == 0u ? v : -v);
    }

    internal static float Perlin(Float3 p)
    {
        Float3 cell = Floor(p) + new Float3(64f);
        Float3 f = Frac(p);
        Float3 t = f * f * f * (f * (f * 6f - new Float3(15f)) + new Float3(10f));
        uint dx = 73856093u;
        uint dy = 19349663u;
        uint dz = 83492791u;
        uint h = (uint)(int)cell.x * dx + (uint)(int)cell.y * dy + (uint)(int)cell.z * dz;
        Float3 x = new Float3(1f, 0f, 0f);
        Float3 y = new Float3(0f, 1f, 0f);
        Float3 z = new Float3(0f, 0f, 1f);
        float a = Lerp(Gradient(h, f), Gradient(h + dx, f - x), t.x);
        float b = Lerp(Gradient(h + dy, f - y), Gradient(h + dy + dx, f - y - x), t.x);
        float c = Lerp(Gradient(h + dz, f - z), Gradient(h + dz + dx, f - z - x), t.x);
        float d = Lerp(Gradient(h + dz + dy, f - z - y), Gradient(h + dz + dy + dx, f - z - y - x), t.x);
        return Lerp(Lerp(a, b, t.y), Lerp(c, d, t.y), t.z);
    }

    // Fade the stroke along its travel and gather displaced clay on the leading edge only.
    internal static float Stroke(Float3 p, Float3 center, Float3 axis, float width, float reach)
    {
        Float3 q = p - center;
        float along = Dot(q, axis) / reach;
        float across = Dot(q, Normalize(Cross(center, axis))) / width + .46f * along * along;
        float pressure = 1f - Smoothstep(.04f, 1f, along * along + Dot(q, q));
        float trough = Smoothstep(-1.4f, 0f, across) * (1f - Smoothstep(.12f, .91f, across));
        float lip = 1f - Smoothstep(0f, .4f, Abs(across - .91f));
        return pressure * (trough - .24f * lip);
    }

    internal static float Clouds(Float3 p)
    {
        Float3 q = p * 4f + new Float3(2.31f, 1.73f, .37f);
        return Perlin(q) + .34f * Perlin(q.zxy * 2f) + .11f * Perlin(q.yzx * 4f);
    }

    internal static float ToolMarks(Float3 p)
    {
        float relief = 0f;
        relief += .011f * Stroke(p, new Float3(-.47f, -.4f, .79f), Normalize(new Float3(-.74f, -.32f, -.6f)), .14f, .49f);
        relief += .016f * Stroke(p, new Float3(.29f, .11f, .94f), Normalize(new Float3(-.12f, 1f, -.12f)), .22f, .92f);
        relief += .007f * Stroke(p, new Float3(-.13f, .47f, .87f), Normalize(new Float3(.51f, -.74f, .48f)), .13f, .32f);
        return relief;
    }

    // Positive is an indentation: add to a signed distance or subtract along the outward normal.
    internal static float Sculpt(Float3 p) => .011f * Clouds(p) + ToolMarks(p);

    internal static Float3 Weights(Float3 n)
    {
        Float3 w = n * n;
        w *= w;
        return w / (w.x + w.y + w.z);
    }

    internal static Float2 Impression(GpuTexture2D<Float4> tile, GpuSampler sampler, Float3 p, Float3 w,
        bool ridges, bool pores)
    {
        Float3 uv = Frac(p * .38f + new Float3(.59f, .32f, .72f));
        Float4 ink = tile.SampleLevel(sampler, uv.yz, 0f) * w.x
            + tile.SampleLevel(sampler, uv.zx, 0f) * w.y
            + tile.SampleLevel(sampler, uv.xy, 0f) * w.z;
        return DecodePrint(ink, ridges, pores);
    }

    internal static Float2 ImpressionCustom0(Float3 p, Float3 w, bool ridges, bool pores)
    {
        Float3 uv = Frac(p * .38f + new Float3(.59f, .32f, .72f));
        Float4 ink = SurfaceResources.SampleCustom0(uv.yz) * w.x
            + SurfaceResources.SampleCustom0(uv.zx) * w.y
            + SurfaceResources.SampleCustom0(uv.xy) * w.z;
        return DecodePrint(ink, ridges, pores);
    }

    static Float2 DecodePrint(Float4 ink, bool ridges, bool pores)
    {
        float polish = Smoothstep(.31f, .88f, ink.y + ink.z * .65f);
        float height = ridges ? .0034f * ink.x - .0018f * ink.z : 0f;
        if (pores)
        {
            height += .0041f * ink.w;
        }
        return new Float2(height, polish);
    }

    internal static Float4 Bump(Float3 n, float facing, Float2 k, Float2 a, Float2 b, Float2 c, Float2 d,
        bool varyPolish)
    {
        Float3 slope = (k.xyy * a.x + k.yyx * b.x + k.yxy * c.x + k.xxx * d.x) / (4f * k.x * k.x);
        float polish = Saturate(.25f * (a.y + b.y + c.y + d.y));
        n = Normalize(n - (slope - n * Dot(n, slope)) * Smoothstep(.12f, .55f, facing));
        return new Float4(n, varyPolish ? polish : .32f);
    }

    internal static float Sheen(float facing, float polish, float key) =>
        (.08f + .21f * polish) * Pow(1f - Saturate(facing), 1.4f) * (1f - key);

    // Profile components: kneading strength, impression depth, roughness, light wrap.
    internal static Float4 Soft() => new Float4(.34f, .74f, .65f, .35f);
    internal static Float4 Firm() => new Float4(.43f, .72f, .55f, .24f);
    internal static Float4 Burnished() => new Float4(.21f, .41f, .39f, .14f);

    internal static float Displacement(Float3 p, Float4 profile, uint layers)
    {
        float depth = (layers & Shape) != 0u ? .011f * profile.x * Clouds(p) : 0f;
        if ((layers & Tools) != 0u)
        {
            depth += profile.y * ToolMarks(p);
        }
        return -depth;
    }

    // Derivatives of (rest position, signed height) recover the displaced slope without
    // replacing the mesh's smooth normal with a per-triangle geometric normal.
    internal static Float3 DisplacedNormal(Float3 n, Float4 dx, Float4 dy)
    {
        Float3 a = Cross(dy.xyz, n);
        Float3 b = Cross(n, dx.xyz);
        float det = Dot(dx.xyz, a);
        if (Abs(det) < 1e-10f)
        {
            return n;
        }
        return Normalize(n - (a * dx.w + b * dy.w) / det);
    }

    static Float2 Detail(GpuTexture2D<Float4> tile, GpuSampler sampler, Float3 p, Float3 w, Float4 profile, uint layers)
    {
        Float2 mark = Impression(tile, sampler, p, w, (layers & Ridges) != 0u, (layers & Pores) != 0u);
        return KneadPrint(mark, p, profile, layers);
    }

    static Float2 DetailCustom0(Float3 p, Float3 w, Float4 profile, uint layers)
    {
        Float2 mark = ImpressionCustom0(p, w, (layers & Ridges) != 0u, (layers & Pores) != 0u);
        return KneadPrint(mark, p, profile, layers);
    }

    static Float2 KneadPrint(Float2 mark, Float3 p, Float4 profile, uint layers)
    {
        mark.x *= profile.y;
        if ((layers & Shape) != 0u)
        {
            mark.x += .007f * profile.x * Knead(p * 12.5f);
        }
        return mark;
    }

    // Supply the rest position in material units and its screen footprint in the same units.
    internal static Float4 Finish(GpuTexture2D<Float4> tile, GpuSampler sampler, Float3 p, Float3 n,
        float facing, float footprint, Float4 profile, uint layers)
    {
        Float3 w = Weights(n);
        float spacing = Clamp(footprint * .45f, .0018f, .016f);
        Float2 k = new Float2(spacing, -spacing);
        Float4 surface = Bump(n, facing, k,
            Detail(tile, sampler, p + k.xyy, w, profile, layers), Detail(tile, sampler, p + k.yyx, w, profile, layers),
            Detail(tile, sampler, p + k.yxy, w, profile, layers), Detail(tile, sampler, p + k.xxx, w, profile, layers),
            (layers & Polish) != 0u);
        float fade = 1f - Smoothstep(.018f, .064f, footprint);
        return new Float4(Normalize(Lerp(n, surface.xyz, fade)), Lerp(.32f, surface.w, fade));
    }

    internal static Float4 FinishCustom0(Float3 p, Float3 n, float facing, float footprint, Float4 profile, uint layers)
    {
        Float3 w = Weights(n);
        float spacing = Clamp(footprint * .45f, .0018f, .016f);
        Float2 k = new Float2(spacing, -spacing);
        Float4 surface = Bump(n, facing, k,
            DetailCustom0(p + k.xyy, w, profile, layers), DetailCustom0(p + k.yyx, w, profile, layers),
            DetailCustom0(p + k.yxy, w, profile, layers), DetailCustom0(p + k.xxx, w, profile, layers),
            (layers & Polish) != 0u);
        float fade = 1f - Smoothstep(.018f, .064f, footprint);
        return new Float4(Normalize(Lerp(n, surface.xyz, fade)), Lerp(.32f, surface.w, fade));
    }

    internal static Float3 ApplyPigment(Float3 p, Float3 albedo, uint layers)
    {
        if ((layers & Pigment) != 0u)
        {
            float fleck = Knead(p * 3.7f) + .37f * Knead(p * 17f) - .685f;
            albedo *= new Float3(1f) + new Float3(.048f, .066f, .081f) * fleck;
        }
        return albedo;
    }

    // Studio approximation in display RGB. Directions and normal must share a coordinate frame.
    internal static Float3 Shade(Float3 p, Float3 albedo, Float4 profile, uint layers, Float4 finish,
        Float3 view, Float3 key, Float3 fill, Float3 back, float curvature, float occlusion)
    {
        Float3 n = finish.xyz;
        float facing = Saturate(Dot(n, view));
        float polish = finish.w;
        float wax = (layers & Wax) != 0u ? profile.w * (1f + .45f * Saturate(curvature)) : 0f;
        float incidence = Dot(n, key);
        float diffuse = Smoothstep(-.14f - wax, 1.06f, incidence);
        float bounce = Saturate(Dot(n, fill));
        float rim = Pow(Saturate(Dot(n, back)), 3f);
        albedo = ApplyPigment(p, albedo, layers);
        Float3 light = new Float3(.402f, .356f, .36f) + new Float3(.694f, .695f, .665f) * diffuse
            + new Float3(.276f, .31f, .365f) * bounce;
        Float3 color = albedo * light;
        color += new Float3(1f, .61f, .32f) * wax * (.24f * (1f - diffuse) + rim * .55f) * albedo;
        if ((layers & Highlights) != 0u)
        {
            float roughness = Clamp(profile.z + (.32f - polish) * .32f, .24f, .9f);
            Float3 halfVector = view + key;
            float h = Saturate(Dot(n, halfVector) / Max(Length(halfVector), .0001f));
            float spec = Pow(h, 6f / (roughness * roughness)) * (.15f + .29f * polish) * (1f - roughness);
            float edge = Sheen(facing, polish, diffuse);
            color += new Float3(1f, .962f, .879f) * (spec + rim * (.31f + .32f * polish));
            color += new Float3(.72f, .81f, .96f) * edge * (.28f + bounce);
        }
        return Saturate(color * occlusion);
    }
}
