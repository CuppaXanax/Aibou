using System.Reflection;
using System.Security.Cryptography;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Modeling.Anime;
using Aibou.Modeling.HardSurface;

namespace Aibou.Modeling.Studio;

/// <summary>Content-keyed authoring parts with optional refresh of one named part.</summary>
public sealed class StudioParts(PartCache cache, Assembly assembly, string? refresh)
{
    /// <summary>Build and cache the engine's simplified index ranges per part.</summary>
    public bool Levels { get; init; }

    /// <summary>Hashes embedded source names in the character assembly, excluding unrelated parts.</summary>
    public AibouMesh Build(string name, Func<PartCache, AibouMesh> build, params string[] sources)
    {
        string revision = $"{typeof(HeadShape).Module.ModuleVersionId}:{typeof(Tooling).Module.ModuleVersionId}:{typeof(GeometryPreprocessor).Module.ModuleVersionId}:" + string.Concat(sources.Select(source =>
        {
            string resource = assembly.GetManifestResourceNames().Single(r => r.EndsWith($".{source}.cs", StringComparison.Ordinal));
            using Stream stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException(resource);
            return Convert.ToHexString(SHA256.HashData(stream));
        }));
        AibouMesh mesh = cache.Part(name, revision, () => build(cache), refresh == name);
        return Levels ? cache.Part(name + ".lod", revision, () =>
            GeometryPreprocessor.BuildLodsAndMeshlets(name, mesh.Vertices, mesh.Indices), refresh == name) : mesh;
    }
}
