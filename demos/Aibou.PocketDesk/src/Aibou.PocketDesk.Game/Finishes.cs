using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI.Shaders.Graph;
using Aibou.Surfaces;

namespace PocketDesk;

internal sealed class Lcd
{
    public PixelSurface Surface { get; } = new(new(10), "Pocket LCD", 160, 144, SurfaceAlphaMode.Straight);
    readonly ushort[] previous = new ushort[160 * 144];
    public int Palette { get; set; }

    public void Scan(byte[]? frame, ushort[]? rgb555 = null)
    {
        var pixels = Surface.WriteRgba8Pixels();
        if (rgb555 != null)
        {
            // Alpha tags native color. Blend before upload so both modes use one 160x144 texture.
            for (int i = 0; i < previous.Length; i++)
            {
                int now = rgb555[i], last = previous[i];
                for (int channel = 0; channel < 3; channel++)
                {
                    int shift = channel * 5;
                    int value = 7 * ((now >> shift) & 31) + ((last >> shift) & 31);
                    pixels[4 * i + channel] = (byte)(value * 255 / 248);
                }
                pixels[4 * i + 3] = 0;
                previous[i] = rgb555[i];
            }
            Surface.MarkDirty(new(0, 0, 160, 144));
            return;
        }
        if (frame == null)
        {
            Array.Clear(previous);
        }
        // R and G hold consecutive emulated frames even when the presenter skips a frame.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 1] = pixels[i];
            pixels[i] = frame == null ? (byte)0 : (byte)(frame[i / 4] * 85);
            pixels[i + 2] = frame == null ? (byte)0 : (byte)((Palette + 1) * 85);
            pixels[i + 3] = 255;
        }
        Surface.MarkDirty(new(0, 0, 160, 144));
    }

    public static ShaderGraphBuilder Graph()
    {
        var g = new ShaderGraphBuilder("PocketDesk/LCD");
        var size = new Vector2(160, 144);
        var p = g.Uv0() * size;
        var tex = g.Sample("BaseColor", (g.Floor(p) + new Vector2(.5f)) / size);
        var pocket = g.Saturate(tex.Z * 3 - 1);
        var lit = g.Saturate(tex.Z * 3 - 2);
        Expr<Vector3> Tone(Vector3 olive, Vector3 gray, Vector3 blue) =>
            g.Lerp(g.Lerp(g.Constant(olive), g.Constant(gray), pocket), g.Constant(blue), lit);
        var paper = Tone(new(.46f, .60f, .095f), new(.55f, .59f, .51f), new(.51f, 1.1f, 1.4f));
        var light = Tone(new(.24f, .36f, .045f), new(.28f, .31f, .28f), new(.12f, .48f, .66f));
        var dark = Tone(new(.048f, .125f, .032f), new(.072f, .09f, .08f), new(.012f, .11f, .26f));
        var ink = Tone(new(.008f, .028f, .014f), new(.01f, .016f, .02f), new(.004f, .009f, .039f));
        Expr<Vector3> Palette(Expr<float> shade) => g.Lerp(g.Lerp(g.Lerp(paper, light,
            g.Saturate(shade * 3)), dark, g.Saturate(shade * 3 - 1)), ink, g.Saturate(shade * 3 - 2));
        var phosphor = g.Lerp(Palette(tex.X), Palette(tex.Y), .19f);
        var cell = g.Abs(g.Frac(p) - new Vector2(.5f));
        var grid = g.Saturate((cell.X - .38f) * 10) + g.Saturate((cell.Y - .38f) * 10);
        var border = g.Saturate(p.X * .3f) * g.Saturate(p.Y * .18f) *
            g.Saturate((160 - p.X) * .6f) * g.Saturate((144 - p.Y) * .6f);
        var mono = g.Lerp(g.Constant(new Vector3(.17f, .204f, .087f)), phosphor, g.Saturate(tex.Z * 3));
        var native = g.Pow(tex.Rgb, 2.2f) * .92f + new Vector3(.009f, .012f, .018f);
        var color = g.Lerp(native, mono, tex.A) * (1 - grid * .135f) * (.60f + border * .40f);
        var reflection = g.Saturate((.67f - g.Uv0().X - g.Uv0().Y * .48f) * 28);
        g.Surface(albedo: color * .15f, roughness: .24f, metallic: 0f,
            emissive: color * .78f + g.Constant(Vector3.One) * (reflection * .009f + g.Fresnel(4f) * .21f), alpha: 1f);
        return g;
    }
}

internal static class Finishes
{
    public static string Register(RendererSubsystem renderer, ShaderGraphBuilder graph)
    {
        var definition = graph.Build();
        var graphAsset = ShaderGraphAsset.Create($"pocketdesk:{definition.Name}", definition);
        var asset = renderer.ShaderLibrary!.RegisterShaderGraph(graphAsset, ShadingModelId.Pbr);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate(graph.Name, asset, ShadingModelId.Pbr));
        return graph.Name;
    }

    public static ShaderGraphBuilder Oak()
    {
        var g = new ShaderGraphBuilder("PocketDesk/Oak");
        var p = g.WorldPos();
        var z = p.Z + g.Sin(p.X * .28f + p.Z * 1.4f) * .045f;
        var grain = g.Noise3D(g.Float3(p.X * .24f, z * 5, 1f));
        var fibres = g.Noise3D(g.Float3(p.X * 1.3f, z * 45, 3f));
        var rings = g.Sin(z * 24 + grain * 7 + g.Sin(p.X * .46f + z));
        var stripe = g.Abs(g.Frac((p.X + p.Z * .57f + 1) * .048f) - .5f);
        var sun = g.Saturate((stripe - .085f) * 24);
        var wood = g.Constant(new Vector3(.41f, .167f, .055f)) *
            (.82f + grain * .24f + rings * .063f + fibres * .13f);
        g.Surface(albedo: wood * g.Lerp(g.Constant(new Vector3(.39f, .49f, .65f)), Vector3.One, sun),
            metallic: 0f, roughness: .66f, alpha: 1f);
        return g;
    }
}
