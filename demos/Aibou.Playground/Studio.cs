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
using static Aibou.Playground.Paint;

namespace Aibou.Playground;

sealed class Studio
{
    public const uint Main = 1, Hand = 2, Apertures = 4, World = Main | 8 | 16;
    public static uint HalfMask(Gate gate, Vector3 eye) => gate.Signed(eye) < 0 ? World & ~Main : World;
    readonly RenderScene scene;
    readonly Dictionary<Paint, AssetHandle<AibouMaterial>> palette = [];
    readonly Dictionary<Form, AssetHandle<AibouMesh>> meshes = [];
    readonly Dictionary<(Form, Paint, uint), Batch> pools = [];

    sealed class Batch
    {
        public readonly List<uint> Handles = [];
        public int Live;
    }

    public Studio(RendererSubsystem renderer, ContentManager content, Plaza map)
    {
        scene = renderer.Scene;
        foreach (var shape in Enum.GetValues<Form>())
        {
            meshes[shape] = content.RegisterMesh(Mesh(shape));
        }

        foreach (var paint in Enum.GetValues<Paint>())
        {
            var material = Material(renderer, paint);
            palette[paint] = content.RegisterMaterial(material);
            if (paint is BlueWindow or OrangeWindow)
            {
                var instance = renderer.Materials!.Resolve(palette[paint], material);
                instance.RenderState = RenderStateKey.CreateStencilWrite(0xff);
                instance.StencilRef = paint == BlueWindow ? (byte)1 : (byte)2;
            }
        }
        foreach (var piece in map.Scenery)
        {
            scene.AddInstance(meshes[piece.Form], palette[piece.Paint], piece.World, viewMask: World);
        }
    }

    public void Draw(Form form, Paint paint, Matrix4x4 world, uint mask = World)
    {
        var key = (form, paint, mask);
        if (!pools.TryGetValue(key, out var pool))
        {
            pools.Add(key, pool = new());
        }

        if (pool.Live < pool.Handles.Count)
        {
            scene.UpdateTransform(pool.Handles[pool.Live], world);
        }
        else
        {
            pool.Handles.Add(scene.AddInstance(meshes[form], palette[paint], world, viewMask: mask));
        }

        pool.Live++;
    }

    public void End()
    {
        foreach (var pool in pools.Values)
        {
            for (int i = pool.Live; i < pool.Handles.Count; i++)
            {
                scene.RemoveInstance(pool.Handles[i]);
            }

            pool.Handles.RemoveRange(pool.Live, pool.Handles.Count - pool.Live);
            pool.Live = 0;
        }
    }

    static AibouMaterial Material(RendererSubsystem renderer, Paint paint)
    {
        int hex = paint switch
        {
            Ink => 0x161935,
            Marine => 0x274170,
            Steel => 0x637b9a,
            China => 0xfffaff,
            Paper => 0xfff2dc,
            Concrete => 0xd4d5da,
            Paving => 0x8d9bb3,
            Gold => 0xffb329,
            Scarlet => 0xf23144,
            Brick => 0x973447,
            Salmon => 0xf16352,
            Peach => 0xffc49e,
            Lagoon => 0x159694,
            Pool => 0x67ebff,
            Glass => 0x4280ad,
            Lawn => 0x86cf54,
            Leaf => 0x4cb767,
            Lime => 0xb8e952,
            Pine => 0x2c9460,
            PineLight => 0x72c84d,
            Bark => 0x803e48,
            Cedar => 0xbe6838,
            Sand => 0xffbf61,
            Blossom => 0xff71ab,
            Petal => 0xffbadc,
            Lilac => 0xba87ff,
            Jelly => 0x44ffd3,
            Cloud => 0xfffbff,
            Hill => 0x69a3b9,
            Mist => 0x9bc7d8,
            Lamp => 0xffefb2,
            Cyan => 0x11efff,
            Amber => 0xff7317,
            Pink => 0xff2681,
            Ice => 0x65cfff,
            Water => 0x11ccdf,
            Azure => 0x1286ff,
            Sunset => 0xff640a,
            Ray => 0x23edff,
            Flux => 0xff9418,
            BlueWindow or OrangeWindow => 0x8cc8fa,
            _ => throw new ArgumentOutOfRangeException(nameof(paint))
        };
        Vector3 color = new Vector3(hex >> 16, hex >> 8 & 255, hex & 255) / 255;
        color *= color;
        float glow = paint switch
        {
            Lamp => 1.6f,
            Cyan or Pink or Amber => 2.2f,
            China => .45f,
            Pool or Gold or Glass or Mist or Petal => .13f,
            Cloud or BlueWindow or OrangeWindow => .55f,
            _ => 0
        };
        bool toon = paint is Jelly or Lilac or Peach or Blossom or PineLight or Petal or Scarlet;
        string? template = paint is >= Ice and <= Flux or Salmon or Lagoon ? Graph(renderer, paint, color) : null;
        return new()
        {
            Name = paint.ToString(),
            ShaderTemplate = template,
            ShadingModel = toon ? MaterialShadingModel.MToon : MaterialShadingModel.PbrMetallicRoughness,
            CullMode = MaterialCullMode.Back,
            Scalars =
            {
                [Metallic] = paint is Steel or Glass ? .55f : 0,
                [Roughness] = paint is Glass or Steel ? .26f : .76f,
                [Toony] = .81f, [RimPower] = 2.4f, [OutlineWidth] = .009f
            },
            Vectors =
            {
                [BaseColor] = new(color, 1), [Emissive] = new(color * glow, 1),
                [ShadeColor] = new(color * new Vector3(.57f, .46f, .74f), 1),
                [RimColor] = new(.16f, .1f, .17f, 1), [OutlineColor] = new(.032f, .023f, .067f, 1)
            }
        };
    }

    static string Graph(RendererSubsystem renderer, Paint paint, Vector3 tint)
    {
        string name = $"Playground/{paint}";
        var g = new ShaderGraphBuilder(name);
        var baseColor = g.Constant(tint);
        var pos = g.WorldPos();
        var t = g.Time();
        var uv = g.Uv0();
        if (paint == Water)
        {
            var caustic = g.Sin(pos.X * 3.7f + t * 1.5f + g.Sin(pos.Z * 4f + t))
                        + g.Cos(pos.Z * 5f + t * 1.9f + g.Sin(pos.X * 2.4f - t));
            var crest = g.Saturate((caustic - 1.49f) * 3f);
            var ripple = g.Sin(g.Length(g.Float2(pos.X, pos.Z + 10f)) * 11f - t * 3.3f);
            var sea = g.Lerp(g.Constant(new Vector3(.005f, .2f, .46f)), baseColor,
                .45f + caustic * .16f + ripple * .12f);
            g.Surface(albedo: sea, metallic: .18f, roughness: .21f,
                emissive: sea * .36f + g.Constant(new Vector3(.56f, .94f, 1)) * (crest + g.Fresnel(2f) * .27f), alpha: 1f);
        }
        else if (paint is Azure or Sunset)
        {
            var p = uv * new Vector2(2) - Vector2.One;
            var r = g.Length(p);
            var a = r * 11f - t * 2.7f;
            var swirl = g.Sin(17f * (p.X * g.Cos(a) + p.Y * g.Sin(a)) + r * 8f);
            var rim = g.Saturate((r - .76f) * 6f);
            var energy = .1f + .21f * (1f + swirl) + 1.6f * rim + .23f * g.Sin(r * 33f - t * 4f);
            g.Surface(albedo: baseColor * .07f, metallic: 0f, roughness: .9f,
                emissive: baseColor * energy + g.Constant(Vector3.One) * (rim * rim * .42f), alpha: 1f);
        }
        else if (paint is Salmon or Lagoon)
        {
            var row = pos.Y * 3.6f;
            var col = (pos.X + pos.Z) * 1.36f + g.Floor(row) * .5f;
            var seam = g.Saturate((g.Frac(row) - .91f) * 16f) + g.Saturate((g.Frac(col) - .955f) * 35f);
            var brick = baseColor * (.91f + .08f * g.Sin(g.Floor(row) + g.Floor(col) * 4f));
            g.Surface(albedo: g.Lerp(brick, g.Constant(new Vector3(.81f, .73f, .64f)), seam * .34f),
                metallic: 0f, roughness: .87f, emissive: brick * .075f, alpha: 1f);
        }
        else
        {
            var waves = .5f + .5f * g.Sin((paint == Ice ? pos.Y : uv.Y) * 32f - t * 13f);
            var glow = paint == Ice ? .28f + waves * .3f + g.Fresnel(2f) : 1.5f + waves * 2.6f;
            g.Surface(albedo: baseColor, metallic: .13f, roughness: .27f,
                emissive: baseColor * glow, alpha: 1f);
        }
        var shader = renderer.ShaderLibrary!.RegisterShaderGraph(g.Build(), ShadingModelId.Pbr);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate(name, shader, ShadingModelId.Pbr));
        return name;
    }

    public static AibouMesh Mesh(Form shape)
    {
        List<AibouVertex> verts = [];
        List<uint> indices = [];
        void Vertex(Vector3 p, Vector3 n, Vector3 tangent, float u, float v) => verts.Add(new()
        {
            Position = p,
            Normal = n,
            Tangent = new(tangent, 1),
            TexCoord = new(u, v),
            Color = Vector4.One
        });
        void Triangle(int a, int b, int c)
        {
            var p = verts[a];
            var q = verts[b];
            var r = verts[c];
            Vector3 face = Vector3.Cross(q.Position - p.Position, r.Position - p.Position);
            if (face.LengthSquared() < 1e-12f)
            {
                return;
            }

            if (Vector3.Dot(face, p.Normal + q.Normal + r.Normal) <= 0)
            {
                throw new InvalidOperationException($"Non-CCW triangle: {shape}");
            }

            indices.Add((uint)a);
            indices.Add((uint)b);
            indices.Add((uint)c);
        }
        if (shape == Form.Box)
        {
            foreach (var n in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ })
            {
                var u = new Vector3(n.Z, n.X, n.Y);
                var v = Vector3.Cross(n, u);
                int k = verts.Count;
                Vertex(n - u - v, n, u, 0, 0);
                Vertex(n + u - v, n, u, 1, 0);
                Vertex(n + u + v, n, u, 1, 1);
                Vertex(n - u + v, n, u, 0, 1);
                Triangle(k, k + 1, k + 2);
                Triangle(k, k + 2, k + 3);
            }
        }
        else if (shape == Form.Disc)
        {
            Vertex(Vector3.Zero, Vector3.UnitZ, Vector3.UnitX, .5f, .5f);
            for (int i = 0; i <= 64; i++)
            {
                var (s, c) = SinCos(Tau * i / 64);
                Vertex(new(c, s, 0), Vector3.UnitZ, Vector3.UnitX, .5f + c * .5f, .5f + s * .5f);
                if (i > 0)
                {
                    Triangle(0, i, i + 1);
                }
            }
        }
        else
        {
            List<(float Radius, float Y, float Nx, float Ny)> profile = [];
            if (shape == Form.Drum)
            {
                profile.AddRange([(0, 1, 0, 1), (1, 1, 0, 1), (1, 1, 1, 0), (1, -1, 1, 0), (1, -1, 0, -1), (0, -1, 0, -1)]);
            }
            else if (shape == Form.Cone)
            {
                profile.AddRange([(0, 1, 1, .5f), (1, -1, 1, .5f), (1, -1, 0, -1), (0, -1, 0, -1)]);
            }
            else
            {
                for (int i = 0; i <= 12; ++i)
                {
                    var (s, c) = SinCos(i * (shape == Form.Ball ? PI : Tau) / 12);
                    profile.Add(shape == Form.Ball ? (Max(0, s), c, s, c) : (.95f + .05f * s, .05f * c, s, c));
                }
            }

            int steps = shape == Form.Ring ? 48 : 20;
            for (int row = 0; row < profile.Count; row++)
            {
                for (int j = 0; j <= steps; j++)
                {
                    var (radius, y, nx, ny) = profile[row];
                    float u = j / (float)steps;
                    var (s, c) = SinCos(Tau * u);
                    int d = verts.Count;
                    Vertex(new(c * radius, y, s * radius), Vector3.Normalize(new(c * nx, ny, s * nx)),
                        new(-s, 0, c), u, row / (profile.Count - 1f));
                    if (row == 0 || j == 0)
                    {
                        continue;
                    }

                    int a = d - steps - 2;
                    Triangle(a, a + 1, d);
                    Triangle(a, d, d - 1);
                }
            }
        }
        return new()
        {
            Name = shape.ToString(),
            Vertices = verts.ToArray(),
            Indices = indices.ToArray(),
            Bounds = new BoundingBox(-Vector3.One, Vector3.One),
            Lods = [new() { IndexCount = (uint)indices.Count }]
        };
    }
}
