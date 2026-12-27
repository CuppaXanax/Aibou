using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering.Domains;

/// <summary>Submits graph-backed transparent primitives. Reuse one per renderer; returned IDs belong to its render scene.</summary>
public sealed class MaterialDomainDraws
{
    private readonly RendererSubsystem _renderer;
    private readonly IContentManager _content;
    private readonly AssetHandle<AibouMesh> _quad;

    /// <summary>Registers a shared proxy quad with the renderer's content manager.</summary>
    public MaterialDomainDraws(RendererSubsystem renderer, IContentManager content)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(content);
        _renderer = renderer;
        _content = content;
        _quad = content.RegisterMesh(new AibouMesh
        {
            Name = "MaterialDomainQuad",
            Vertices = [Corner(0, 1), Corner(1, 1), Corner(1, 0), Corner(0, 0)],
            Indices = [0, 1, 2, 0, 2, 3],
            Bounds = new BoundingBox(new(-0.5f), new(0.5f))
        });
    }

    /// <summary>Builds a textured, unlit graph with a linear base tint and opacity (extinction per world unit for volumes).</summary>
    public static ShaderGraph CreateGraph(string name, MaterialDomain domain)
    {
        if (domain is not (MaterialDomain.Decal or MaterialDomain.Volume or MaterialDomain.Particle or MaterialDomain.Canvas))
        {
            throw new ArgumentOutOfRangeException(nameof(domain));
        }
        var graph = new ShaderGraphBuilder(name, domain);
        Expr<Vector2> uv = graph.Uv0();
        Expr<Vector4> texture = graph.Sample("BaseColor", uv);
        Expr<Vector4> tint = graph.MaterialBaseColor();
        graph.Surface(albedo: graph.Pow(graph.Max(texture.Rgb, 0f), 2.2f) * tint.Rgb, alpha: texture.A * tint.A,
            emissive: graph.MaterialEmissive() * graph.Pow(graph.Max(graph.Sample("Emissive", uv).Rgb, 0f), 2.2f));
        return graph.Build();
    }

    /// <summary>Projects local XY along local Z onto opaque receivers inside a transformed centered unit cube.</summary>
    public uint AddDecal(AssetHandle<AibouMaterial> material, Matrix4x4 boxToWorld) =>
        AddBox(material, MaterialDomain.Decal, boxToWorld);

    /// <summary>Integrates a homogeneous medium inside a transformed centered unit cube, clipped by opaque depth.</summary>
    public uint AddVolume(AssetHandle<AibouMaterial> material, Matrix4x4 boxToWorld) =>
        AddBox(material, MaterialDomain.Volume, boxToWorld);

    /// <summary>Adds a camera-facing, depth-tested billboard with world-space dimensions.</summary>
    public uint AddParticle(AssetHandle<AibouMaterial> material, Vector3 center, Vector2 size)
    {
        ValidateSize(size);
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y) || !float.IsFinite(center.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(center));
        }
        return Add(material, MaterialDomain.Particle,
            Matrix4x4.CreateScale(size.X, size.Y, 1f) * Matrix4x4.CreateTranslation(center));
    }

    /// <summary>Adds a depth-independent UI rectangle in viewport-local render pixels, with Y increasing downwards.</summary>
    public uint AddCanvas(AssetHandle<AibouMaterial> material, Vector2 topLeft, Vector2 size)
    {
        ValidateSize(size);
        if (!float.IsFinite(topLeft.X) || !float.IsFinite(topLeft.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(topLeft));
        }
        return Add(material, MaterialDomain.Canvas, Matrix4x4.CreateScale(size.X, -size.Y, 1f)
            * Matrix4x4.CreateTranslation(new Vector3(topLeft + size * 0.5f, 0f)));
    }

    private uint AddBox(AssetHandle<AibouMaterial> material, MaterialDomain domain, Matrix4x4 boxToWorld)
    {
        if (!_renderer.Options.EnableDepthPrePass)
        {
            throw new InvalidOperationException($"{domain} requires RendererOptions.EnableDepthPrePass.");
        }
        if (!Matrix4x4.Decompose(boxToWorld, out Vector3 scale, out _, out Vector3 center) ||
            !float.IsFinite(center.LengthSquared()) || !float.IsFinite(scale.LengthSquared()) ||
            MathF.Min(MathF.Abs(scale.X), MathF.Min(MathF.Abs(scale.Y), MathF.Abs(scale.Z))) < 0.00001f ||
            boxToWorld.M14 != 0 || boxToWorld.M24 != 0 || boxToWorld.M34 != 0 || boxToWorld.M44 != 1)
        {
            throw new ArgumentException("Expected a finite, non-degenerate scale/rotation/translation.", nameof(boxToWorld));
        }
        return Add(material, domain, boxToWorld);
    }

    private uint Add(AssetHandle<AibouMaterial> material, MaterialDomain domain, Matrix4x4 transform)
    {
        if (!_content.TryGetMaterial(material, out var asset) || asset is null)
        {
            throw new ArgumentException("Material handle is not loaded.", nameof(material));
        }
        var registry = _renderer.Materials ?? throw new InvalidOperationException("Start the renderer before submitting draws.");
        MaterialDomain actual = registry.Resolve(material, asset).Template.Domain;
        if (actual != domain && actual != MaterialDomain.Surface)
        {
            throw new ArgumentException($"Expected a {domain} graph, got {actual}.", nameof(material));
        }
        return _renderer.Scene.AddDomainInstance(_quad, material, transform, domain);
    }

    private static void ValidateSize(Vector2 size)
    {
        if (!float.IsFinite(size.X) || !float.IsFinite(size.Y) || size.X <= 0 || size.Y <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
    }

    private static AibouVertex Corner(float u, float v) => new()
    {
        Position = new Vector3(u - 0.5f, 0.5f - v, 0),
        Normal = Vector3.UnitZ,
        Tangent = new Vector4(1, 0, 0, 1),
        TexCoord = new Vector2(u, v)
    };
}
