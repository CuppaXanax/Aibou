// Adapted from Anime Pilot src/player/toon.ts and paint/hair.ts (MIT).
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Anime;

/// <summary>Shared CPU and generated Standard material for drawn surfaces.</summary>
[AibouShader("Anime")]
[ShaderSurface("Anime", ShaderSurfaceFamily.Standard)]
public static partial class AnimeSurface
{
    /// <summary>Keep a temple lock on its arc rather than letting interpolation cut through the scalp.
    /// Runs on the morphed position before the skeleton, including in the outline pass.</summary>
    [VertexModifier(.025f)]
    public static Float3 Displace(Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time,
        Float4 custom0, Float4 custom1, Float4 custom2, Float4 custom3)
    {
        float t = Abs(custom0.x);
        if (texCoord.x > 15f && texCoord.x < 25f && t > .001f && t < .999f)
        {
            Float3 a = new Float3(restPosition.x, 0f, restPosition.z);
            Float3 p = new Float3(position.x, 0f, position.z);
            Float3 b = a + (p - a) / t;
            float radius = Length(p);
            float lift = Clamp(Lerp(Length(a), Length(b), t) - radius, 0f, .025f);
            return p * (lift / Max(.001f, radius));
        }
        return new Float3(0f);
    }

    /// <summary>Applies vertex colours and the optional expression texture.</summary>
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        Float3 lookup = Lookup(input);
        Float4 face = SurfaceResources.SampleCustom0(new Float2(lookup.x, lookup.y));
        face = new Float4(face.xyz, face.w * lookup.z);
        return Paint(input, face);
    }

    /// <summary>Maps rest UV to an atlas position and opacity, using the current head-relative view and expression.</summary>
    public static Float3 Lookup(SurfaceValues s)
    {
        Float4 pose = s.Custom0;
        Float4 marks = s.Custom1;
        float x = s.TexCoord.x - marks.x;
        float y = s.TexCoord.y;
        float side = x < 0f ? -1f : 1f;
        float near = Saturate(side * pose.x);
        float dx = Abs(x) / Max(marks.y, .001f) - 1f;
        float height = Max(.001f, marks.z - marks.w);
        float dy = (y - marks.z) / height;
        float opacity = 1f;
        float layer = 0f;
        if (Abs(x) < 1.92f * marks.y)
        {
            if (dy > -.38f && dx > -.7f)
            {
                opacity = 1f - Smoothstep(.70f, .89f, -side * pose.x);
                float blink = Saturate(pose.z);
                float rise = near * (.053f + .17f * dx * dx);
                float lid = -.14f + .44f * dx * dx;
                float local = dy - rise - .02f * pose.w * (1f - Smoothstep(-.22f, 0f, dy));
                float squeeze = Max(.12f, 1f - blink);
                float mapped = lid + (local - lid) / squeeze;
                if (local > .33f)
                {
                    mapped = local - .024f * blink;
                }
                else if (blink > .84f)
                {
                    layer = 1f;
                    mapped = local;
                }
                else if (mapped > .33f || mapped < -.34f)
                {
                    opacity = 0f;
                }
                y = marks.z + height * mapped;
                x -= side * marks.y * near * (.055f * dx + .04f) * (1f - Smoothstep(.25f, .43f, Abs(local)));
            }
            else if (dy < -.72f)
            {
                float t = Saturate(Abs(x) / Max(.001f, .32f * marks.y));
                y -= height * pose.w * (.055f * t * t - .009f);
                x *= 1f - .1f * pose.w;
                opacity = 1f - Smoothstep(.85f, 1.15f, -side * pose.y);
            }
            else if (dy < -.31f)
            {
                x -= marks.y * .16f * Saturate(pose.y * 1.45f);
                opacity = 1f - Smoothstep(.58f, .83f, Abs(pose.x));
            }
        }
        return new Float3(Saturate(marks.x + x), .5f * (Clamp(y, .001f, .999f) + layer), opacity);
    }

    /// <summary>CPU and GPU share the paint function. Face texture RGB is linear; alpha marks drawn features.</summary>
    public static SurfaceValues Paint(SurfaceValues input, Float4 face)
    {
        SurfaceValues result = input;
        result.BaseColor = input.VertexColor.xyz;
        if (input.TexCoord1.x > 3.5f)
        {
            result.BaseColor = Lerp(result.BaseColor, face.xyz, face.w);
        }
        return result;
    }

    /// <summary>Combines tone thresholds, directional visibility and local lights.</summary>
    [SurfaceLighting]
    public static Float3 Light(SurfaceValues s, LightValues lights)
    {
        float kind = s.TexCoord1.x;
        float open = s.TexCoord1.y;
        Float3 paint = s.BaseColor;
        Float3 ambient = lights.AmbientIrradiance * .13f;
        Float3 skinShade = s.Custom2.xyz;
        Float3 clothShade = s.Custom3.xyz;
        if (kind > 3.5f)
        {
            float clear = Smoothstep(.779f, .793f, open);
            // A broad plane, not individual nose and lip normals, controls the drawn face.
            Float3 forward = new Float3(Sin(s.Custom3.w), 0f, Cos(s.Custom3.w));
            float key = Smoothstep(-.65f, .52f, Dot(forward, lights.LightDirection));
            float direct = (.68f + .32f * key) * (.966f + .034f * Saturate(lights.Shadow));
            Float3 fill = Lerp(skinShade, new Float3(1f), clear);
            return paint * fill * (lights.LightColor * direct + ambient + lights.LocalLights * .12f);
        }
        Float3 n = s.Normal;
        Float3 v = lights.ViewDirection;
        float facing = Saturate(Dot(n, v));
        float deep = 1f - Smoothstep(.08f, .5f, open);
        float cloth = Step(.5f, kind) * (1f - Step(1.5f, kind));
        float turn = Dot(n, lights.LightDirection) * .5f + .5f + (open - .5f) * Lerp(.9f, .45f, cloth);
        float lit = Smoothstep(Lerp(.47f, .425f, cloth), Lerp(.57f, .59f, cloth), turn);
        lit *= Lerp(1f, Smoothstep(.15f, .85f, lights.Shadow), Lerp(.75f, .38f, cloth));
        lit *= 1f - .75f * deep * cloth;
        float dark = 1f - Smoothstep(.10f, .30f, Dot(paint, new Float3(.2126f, .7152f, .0722f)));
        Float3 shade = clothShade * .82f;
        Float3 contact = clothShade;
        float rim = Smoothstep(.60f, .80f, 1f - facing);
        Float3 shine = new Float3(0f);
        if (kind < .5f)
        {
            shade = Lerp(skinShade, new Float3(1f), .2f);
            contact = Lerp(skinShade, new Float3(1f), .32f);
            rim *= .2f;
        }
        else if (kind < 1.5f)
        {
            shade = clothShade * Lerp(1f, .8f, dark);
            shade *= Lerp(.90f, 1.12f, Smoothstep(.45f, .90f, facing));
        }
        else if (kind < 2.5f)
        {
            float h = Dot(n, Normalize(v + lights.LightDirection));
            shine = (paint * .9f + new Float3(.035f)) * Smoothstep(.90f, .95f, h) * (.35f + .65f * lit);
        }
        else
        {
            // Hair UVs: x follows the comb, y is signed distance from the highlight in band widths.
            float u = s.TexCoord.x;
            float comb = u > 5f && u < 15f ? s.RestPosition.x * 10f : u;
            float ridge = .12f * Sin(comb * 31f) + .07f * Sin(comb * 127f) + .04f * Sin(comb * 251f);
            float band = Abs(s.TexCoord.y + ridge + .45f * v.y);
            float pale = 1f - Smoothstep(.95f, 1.04f, band + .12f * Sin(comb * 71f));
            paint *= 1f + pale * .99f;
            if (u > 5f && u < 45f)
            {
                float edge = Abs(Frac(u) - .5f);
                float stroke = Smoothstep(.465f, .482f, edge) * Smoothstep(.55f, .61f, open);
                paint *= 1f - .78f * stroke;
            }
            contact = clothShade * .84f;
            shade = Lerp(clothShade, new Float3(1f), .6f);
            lit = .9f + .1f * lit;
            rim *= .1f;
        }
        Float3 color = paint * (Lerp(shade * (.92f + .12f * n.y), new Float3(1f), lit) * lights.LightColor + ambient);
        color *= Lerp(new Float3(1f), contact, deep);
        color += (paint * (.10f + .30f * lit) + new Float3(.020f, .024f, .036f) * dark) * rim;
        return color + shine + lights.LocalLights * (.22f + .75f * rim);
    }
}
