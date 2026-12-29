using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Drawing;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.RHI.Materials;
using Aibou.Surfaces;
using static System.Numerics.Matrix4x4;
using static Aibou.Content.Assets.MaterialParameterNames;
using Paint = Aibou.Content.AssetHandle<Aibou.Content.Assets.AibouMaterial>;

namespace PocketDesk;

internal sealed class Assembly(RenderScene scene)
{
    readonly List<(uint Id, Matrix4x4 Local)> pieces = [];
    readonly HashSet<Paint> materials = [];
    readonly List<SurfaceId> surfaces = [];
    public void Add(uint id, Matrix4x4 local, Paint material)
    {
        pieces.Add((id, local));
        materials.Add(material);
    }
    public void AddSurface(SurfaceId surface) => surfaces.Add(surface);
    public void Move(Matrix4x4 parent)
    {
        foreach (var (id, local) in pieces)
        {
            scene.UpdateTransform(id, local * parent);
        }
    }

    public void Dispose(Parts parts)
        => Dispose(
            id => scene.RemoveInstance(id),
            parts.ReleaseMaterial,
            parts.ReleaseSurface);

    internal void Dispose(Action<uint> removeInstance, Action<Paint> releaseMaterial, Action<SurfaceId> releaseSurface)
    {
        foreach (var (id, _) in pieces)
        {
            removeInstance(id);
        }
        foreach (Paint material in materials)
        {
            releaseMaterial(material);
        }
        foreach (SurfaceId surface in surfaces)
        {
            releaseSurface(surface);
        }
        pieces.Clear();
        materials.Clear();
        surfaces.Clear();
    }
}

internal sealed class Parts(RendererSubsystem renderer, ContentManager content, IDrawingSurfaceFactory drawing) : IDisposable
{
    readonly Dictionary<Mould, AssetHandle<AibouMesh>> meshes = [];
    readonly SurfaceGpuUploader gpu = new(renderer.RHIDevice);
    int serial = 100;
    public RenderScene Scene => renderer.Scene;
    public Assembly? Parent { get; set; }
    public Matrix4x4 Local { get; set; } = Identity;

    public void Dispose() => gpu.Dispose();
    public void ReleaseMaterial(Paint material) => renderer.Materials?.RemoveInstance(material);
    public void ReleaseSurface(SurfaceId surface) => gpu.Release(surface);
    public void Refresh(PixelSurface surface) => gpu.Sync(surface);

    public Paint Finish(Vector3 color, float rough = .58f, float metal = 0, float glow = 0,
        ISurface? surface = null, string? template = null, float opacity = 1)
    {
        var material = new AibouMaterial
        {
            Name = $"PocketDesk-{++serial}",
            ShaderTemplate = template,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            BlendMode = opacity < 1 ? MaterialBlendMode.AlphaBlend : MaterialBlendMode.Opaque,
            CullMode = MaterialCullMode.Back,
            Scalars = { [Metallic] = metal, [Roughness] = rough },
            Vectors = { [BaseColor] = new(color, opacity), [Emissive] = new(color * glow, 1) }
        };
        var handle = content.RegisterMaterial(material);
        if (surface != null)
        {
            var texture = gpu.Sync(surface);
            renderer.Materials!.Resolve(handle, material).SetTexture(MaterialTextureSlot.BaseColor, texture,
                renderer.RHIDevice.GetBindlessIndex(texture).Index);
        }
        return handle;
    }

    public Paint Sticker(byte[] rgba)
    {
        var id = new SurfaceId(++serial);
        var surface = new PixelSurface(id, "Cartridge label", 512, 512);
        rgba.CopyTo(surface.WriteRgba8Pixels());
        surface.MarkDirty(new(0, 0, 512, 512));
        Parent?.AddSurface(id);
        return Finish(Vector3.One, .49f, surface: surface);
    }

    public void Print(string text, Vector3 paper, Vector3 ink, float x, float y, float z,
        float width, float depth, float yaw = 0, float rough = .58f)
    {
        // Built-in PBR decodes BaseColor textures from sRGB; the plastic swatches are linear.
        static DrawingBrush Swatch(Vector3 v) => DrawingBrush.Solid(new(
            MathF.Pow(v.X, 1 / 2.2f), MathF.Pow(v.Y, 1 / 2.2f), MathF.Pow(v.Z, 1 / 2.2f)));
        var run = new BasicDrawingTextShaper().Shape(text, new(new VectorBuiltinFontFace(), 94, DrawingColor.White));
        int pixels = (int)run.Glyphs.Span[^1].Position.X + 66;
        using var label = drawing.CreateSurface(new(++serial), text, pixels, 88);
        label.Render(c =>
        {
            c.FillRoundedRect(new(new(0, 0, pixels, 88), 0, 0), Swatch(paper));
            c.DrawGlyphRun(run, new(0, 83), Swatch(ink));
        });
        Block(Finish(Vector3.One, rough, surface: label), x, y, z, width, .004f, depth, .004f, .001f, yaw);
    }

    public void Block(Paint paint, float x, float y, float z, float w, float h, float d,
        float radius = .025f, float bevel = .012f, float yaw = 0, float chin = 0, bool curvedBase = false)
    {
        float r = Math.Min(radius, Math.Min(w, d) * .4999f);
        var shape = new Mould(w, h, d, r, Math.Min(bevel, Math.Min(r * .95f, h * .49f)), chin, curvedBase);
        if (!meshes.TryGetValue(shape, out var mesh))
        {
            meshes[shape] = mesh = content.RegisterMesh(shape.Bake($"Mould-{meshes.Count}"));
        }

        var world = CreateRotationY(yaw) * CreateTranslation(x, y, z) * Local;
        var id = Scene.AddInstance(mesh, paint, world);
        Parent?.Add(id, world, paint);
    }
}
