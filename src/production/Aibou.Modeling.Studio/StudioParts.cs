using System.Reflection;
using System.Security.Cryptography;
using Aibou.Content.Assets;
using Aibou.Modeling.Anime;
using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Studio;

/// <summary>Content-keyed authoring parts with optional refresh of one named part.</summary>
public sealed class StudioParts(PartCache cache, Assembly assembly, string? refresh)
{
    /// <summary>Hashes embedded source names in the character assembly, excluding unrelated parts.</summary>
    public AibouMesh Build(string name, Func<PartCache, AibouMesh> build, params string[] sources)
    {
        string revision = typeof(HeadShape).Module.ModuleVersionId + string.Concat(sources.Select(source =>
        {
            string resource = assembly.GetManifestResourceNames().Single(r => r.EndsWith($".{source}.cs", StringComparison.Ordinal));
            using Stream stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException(resource);
            return Convert.ToHexString(SHA256.HashData(stream));
        }));
        return cache.Part(name, revision, () => build(cache), refresh == name);
    }
}
