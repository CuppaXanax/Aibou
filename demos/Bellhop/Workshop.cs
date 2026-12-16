using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using static System.MathF;
using static Aibou.Content.Assets.MaterialParameterNames;

namespace Bellhop;

enum Form { Puff, Block, Tin, Bell, Halo, Pin }
enum Dye { Ink, Night, Plum, Wine, Velvet, Coral, Cream, Gold, Lamp, Jade, Lagoon, Mint, Lilac, Blush, Alarm, Spirit, Snow }

sealed class Workshop
{
    readonly RenderScene scene;
    readonly Dictionary<Form, AssetHandle<AibouMesh>> shapes = [];
    readonly Dictionary<Dye, AssetHandle<AibouMaterial>> dyes = [];
    readonly Dictionary<(Form, Dye), Batch> groups = [];
    readonly MaterialInstance spirit;
    readonly MaterialParamId clock;
    const string Luster = "Hotel/MotherOfPearl";

    sealed class Batch
    {
        public readonly List<uint> Ids = [];
        public int Used;
    }

    public Workshop(RendererSubsystem renderer, ContentManager content)
    {
        scene = renderer.Scene;
        foreach (var shape in Enum.GetValues<Form>())
        {
            shapes[shape] = content.RegisterMesh(Carve(shape));
        }

        var graph = new ShaderGraphBuilder(Luster);
        var time = graph.Param("Tide", 0f);
        var pearl = graph.Param("Pearl", new Vector3(.05f, .84f, .79f));
        var moon = graph.Param("Moon", new Vector3(1f, .85f, .45f));
        var band = .5f + .5f * graph.Sin(graph.WorldPos().Y * 8f - time * 4f);
        var shine = graph.Fresnel(1.8f);
        graph.Surface(albedo: graph.Lerp(pearl, moon, shine), metallic: .13f, roughness: .28f,
            emissive: pearl * (.38f + band * .25f) + moon * (shine * 1.25f), alpha: 1f);
        var shader = renderer.ShaderLibrary!.RegisterShaderGraph(graph.Build(), ShadingModelId.Pbr);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate(Luster, shader, ShadingModelId.Pbr));

        var palette = Palette(portable: false);
        foreach (var (dye, material) in palette)
        {
            dyes[dye] = content.RegisterMaterial(material);
        }

        spirit = renderer.Materials.Resolve(dyes[Dye.Spirit], palette[Dye.Spirit]);
        if (!spirit.Template.TryGetParameterId("Tide", out clock))
        {
            throw new InvalidOperationException("Pearlescence clock was not registered.");
        }
    }

    internal static Dictionary<Dye, AibouMaterial> Palette(bool portable)
    {
        Dictionary<Dye, AibouMaterial> palette = [];
        Paint(Dye.Ink, 0x151129, flat: true);
        Paint(Dye.Night, 0x25234a);
        Paint(Dye.Plum, 0x583565);
        Paint(Dye.Wine, 0x801442);
        Paint(Dye.Velvet, 0xba2455);
        Paint(Dye.Coral, 0xff4054, toon: true);
        Paint(Dye.Cream, 0xffedcb, toon: true);
        Paint(Dye.Gold, 0xffad32, .13f);
        Paint(Dye.Lamp, 0xffca54, 1.7f);
        Paint(Dye.Jade, 0x205064);
        Paint(Dye.Lagoon, 0x277587);
        Paint(Dye.Mint, 0x50ffe0, .7f);
        Paint(Dye.Lilac, 0xaa8df4, toon: true);
        Paint(Dye.Blush, 0xfe7892, .2f);
        Paint(Dye.Alarm, 0xff1244, 2.7f);
        Paint(Dye.Snow, 0xfffcf1, .85f);
        Paint(Dye.Spirit, 0x44ffdb, portable ? .38f : 0);
        return palette;

        void Paint(Dye dye, uint hex, float glow = 0, bool toon = false, bool flat = false)
        {
            var rgb = new Vector3(hex >> 16, hex >> 8 & 255, hex & 255) / 255;
            rgb *= rgb;
            palette[dye] = new AibouMaterial
            {
                Name = dye.ToString(),
                ShaderTemplate = !portable && dye == Dye.Spirit ? Luster : null,
                ShadingModel = portable ? MaterialShadingModel.PbrMetallicRoughness : flat ? MaterialShadingModel.Unlit :
                    toon ? MaterialShadingModel.MToon : MaterialShadingModel.PbrMetallicRoughness,
                CullMode = MaterialCullMode.Back,
                Scalars =
                {
                    [Metallic] = dye == Dye.Gold ? .35f : 0,
                    [Roughness] = dye == Dye.Gold ? .26f : .79f,
                    [Toony] = .83f, [RimPower] = 2.8f, [OutlineWidth] = .014f,
                },
                Vectors =
                {
                    [BaseColor] = new(rgb, 1), [Emissive] = new(rgb * glow, 1),
                    [RimColor] = new(.16f, .1f, .07f, 1), [ShadeColor] = new(rgb * new Vector3(.6f, .4f, .76f), 1),
                    [OutlineColor] = new(.013f, .007f, .03f, 1)
                }
            };
        }
    }

    // Retain generational handles by mesh/paint. A changing number of sparks doesn't rebind every actor.
    public void Draw(Form form, Dye dye, Matrix4x4 world)
    {
        var key = (form, dye);
        if (!groups.TryGetValue(key, out var batch))
        {
            groups.Add(key, batch = new());
        }

        if (batch.Used == batch.Ids.Count)
        {
            batch.Ids.Add(scene.AddInstance(shapes[form], dyes[dye], world));
        }
        else
        {
            scene.UpdateTransform(batch.Ids[batch.Used], world);
        }

        batch.Used++;
    }

    public void Finish(float time)
    {
        spirit.SetScalar(clock, time);
        foreach (var batch in groups.Values)
        {
            for (int i = batch.Used; i < batch.Ids.Count; i++)
            {
                scene.RemoveInstance(batch.Ids[i]);
            }

            batch.Ids.RemoveRange(batch.Used, batch.Ids.Count - batch.Used);
            batch.Used = 0;
        }
    }

    internal static AibouMesh Carve(Form shape)
    {
        List<AibouVertex> vertices = [];
        List<uint> indices = [];
        if (shape == Form.Block)
        {
            foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    Vector3 normal = axis * sign;
                    Vector3 u = new(axis.Z, axis.X, axis.Y), v = Vector3.Cross(normal, u);
                    uint n = (uint)vertices.Count;
                    Add(normal - u - v, normal, u, 0, 0);
                    Add(normal + u - v, normal, u, 1, 0);
                    Add(normal + u + v, normal, u, 1, 1);
                    Add(normal - u + v, normal, u, 0, 1);
                    Face(n, n + 1, n + 2);
                    Face(n, n + 2, n + 3);
                }
            }
        }
        else
        {
            // Meridians run from north to south. Duplicate rim points split the normal at cap edges.
            (float R, float Y, float Nr, float Ny)[] profile = shape switch
            {
                Form.Tin => [(0, 1, 0, 1), (1, 1, 0, 1), (1, 1, 1, 0), (1, -1, 1, 0), (1, -1, 0, -1), (0, -1, 0, -1)],
                Form.Pin => [(0, 1, 1, .5f), (1, -1, 1, .5f), (1, -1, 0, -1), (0, -1, 0, -1)],
                Form.Bell => [(0,1,0,1),(.4f,.93f,.35f,.94f),(.65f,.65f,.85f,.5f),(.78f,-.26f,1,.1f),
                    (1,-.74f,.95f,.32f),(1,-.9f,1,0),(.95f,-1,.4f,-.9f),(0,-1,0,-1)],
                Form.Halo => Enumerable.Range(0, 9).Select(i =>
                {
                    var (s, c) = SinCos(i * Tau / 8);
                    return (.94f + .06f * s, .06f * c, s, c);
                }).ToArray(),
                _ => Enumerable.Range(0, 13).Select(i =>
                {
                    var (s, c) = SinCos(i * PI / 12);
                    return (Max(0, s), c, s, c);
                }).ToArray()
            };
            int slices = shape == Form.Halo ? 48 : 20;
            for (int i = 0; i < profile.Length; i++)
            {
                for (int j = 0; j <= slices; j++)
                {
                    var (r, y, nr, ny) = profile[i];
                    float u = j / (float)slices;
                    var (s, c) = SinCos(u * Tau);
                    Add(new(c * r, y, s * r), Vector3.Normalize(new(c * nr, ny, s * nr)), new(-s, 0, c), u, i / (profile.Length - 1f));
                    if (i == 0 || j == 0)
                    {
                        continue;
                    }

                    uint d = (uint)vertices.Count - 1, a = d - (uint)slices - 2;
                    Face(a, a + 1, d);
                    Face(a, d, d - 1);
                }
            }
        }
        return new()
        {
            Name = shape.ToString(),
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Bounds = new BoundingBox(-Vector3.One, Vector3.One),
            Lods = [new() { IndexCount = (uint)indices.Count }]
        };

        void Add(Vector3 point, Vector3 normal, Vector3 tangent, float u, float v) => vertices.Add(new()
        {
            Position = point,
            Normal = normal,
            Tangent = new(tangent, 1),
            TexCoord = new(u, v),
            Color = Vector4.One
        });

        void Face(uint a, uint b, uint c)
        {
            var p = vertices[(int)a];
            var q = vertices[(int)b];
            var r = vertices[(int)c];
            Vector3 cross = Vector3.Cross(q.Position - p.Position, r.Position - p.Position);
            if (cross.LengthSquared() < 1e-12f)
            {
                return;
            }

            if (Vector3.Dot(cross, p.Normal + q.Normal + r.Normal) <= 0)
            {
                throw new InvalidOperationException($"Inward face on {shape}.");
            }

            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }
    }
}
