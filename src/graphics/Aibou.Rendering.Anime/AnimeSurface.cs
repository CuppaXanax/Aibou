// Adapted from Anime Pilot src/player/toon.ts and paint/hair.ts (MIT).
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Anime;

/// <summary>Shared CPU and generated Standard material for drawn surfaces.</summary>
[AibouShader("Anime")]
[ShaderSurface("Anime", ShaderSurfaceFamily.Standard)]
public static partial class AnimeSurface
{
    /// <summary>Applies vertex colours and the optional expression texture.</summary>
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        Float4 face = SurfaceResources.SampleCustom0(input.TexCoord);
        return Paint(input, face);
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
        if (kind > 3.5f)
        {
            float clear = Smoothstep(.782f, .788f, open);
            return paint * Lerp(new Float3(.89f, .69f, .65f), new Float3(1f), clear) + lights.LocalLights * .12f;
        }
        Float3 n = s.Normal;
        Float3 v = lights.ViewDirection;
        float facing = Saturate(Dot(n, v));
        float deep = 1f - Smoothstep(.08f, .5f, open);
        float cloth = Step(.5f, kind) * (1f - Step(1.5f, kind));
        float turn = Dot(n, lights.LightDirection) * .5f + .5f + (open - .5f) * Lerp(.9f, .45f, cloth);
        float lit = Smoothstep(Lerp(.47f, .495f, cloth), Lerp(.57f, .525f, cloth), turn);
        lit *= Lerp(1f, Smoothstep(.15f, .85f, lights.Shadow), Lerp(.75f, .9f, cloth));
        lit *= 1f - .75f * deep * cloth;
        float dark = 1f - Smoothstep(.10f, .30f, Dot(paint, new Float3(.2126f, .7152f, .0722f)));
        Float3 shade = new Float3(.52f, .52f, .64f);
        Float3 contact = new Float3(.66f, .66f, .72f);
        float rim = Smoothstep(.60f, .80f, 1f - facing);
        Float3 shine = new Float3(0f);
        if (kind < .5f)
        {
            shade = new Float3(.93f, .76f, .73f);
            contact = new Float3(.90f, .80f, .77f);
            rim *= .2f;
        }
        else if (kind < 1.5f)
        {
            shade = Lerp(new Float3(.64f, .62f, .78f), new Float3(.50f, .50f, .62f), dark);
            shade *= Lerp(.90f, 1.12f, Smoothstep(.45f, .90f, facing));
            contact = new Float3(.66f, .64f, .74f);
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
            float ridge = .19f * Sin(u * 31f) + .11f * Sin(u * 127f) + .07f * Sin(u * 251f);
            float band = Abs(s.TexCoord.y + ridge + .45f * v.y);
            float pale = 1f - Smoothstep(.83f, 1f, band + .23f * Sin(u * 71f));
            paint *= 1f + pale * 1.15f;
            contact = new Float3(.53f, .54f, .63f);
            shade = new Float3(.78f, .78f, .91f);
            rim *= .1f;
        }
        Float3 color = paint * Lerp(shade * (.92f + .12f * n.y), lights.LightColor, lit);
        color *= Lerp(new Float3(1f), contact, deep);
        color += (paint * (.10f + .30f * lit) + new Float3(.020f, .024f, .036f) * dark) * rim;
        return color + shine + lights.LocalLights * (.22f + .75f * rim);
    }
}
