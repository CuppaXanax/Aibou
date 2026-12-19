using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Aibou.Content.Generator;

/// <summary>Builds typed descriptors, dependency tables and a dependency-ordered load plan.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ContentManifestGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor DependencyError = new(
        "AIBOUCFG001", "Invalid asset dependency", "{0}", "Aibou.Content", DiagnosticSeverity.Error, true);

    private const string Manager = "global::Aibou.Content.IContentManager";
    private const string Token = "global::System.Threading.CancellationToken";
    private const string Task = "global::System.Threading.Tasks.ValueTask";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        Configuration.Register(context, ".aibou-content.json", Emit);

    private sealed class Entry(XElement item, int id)
    {
        internal int Id { get; } = id;
        internal string Name { get; } = Configuration.Identifier(item.Required("name"));
        internal string Uri { get; } = item.Required("uri");
        internal string Kind { get; } = item.Required("kind");
        internal string[] References { get; } = item.Items("dependsOn", optional: true).Select(d => d.Text()).ToArray();
        internal List<Entry> Dependencies { get; } = new();
        internal List<Entry> Dependents { get; } = new();
        internal string Group => Kind switch
        {
            "Model" => "Models",
            "Mesh" => "Meshes",
            "Texture" => "Textures",
            "Material" => "Materials",
            "Audio" => "Audio",
            "Shader" => "Shaders",
            _ => throw new FormatException($"Unknown asset kind '{Kind}'.")
        };
        internal string Path => Group + "." + Name;
        internal string Type => Kind switch
        {
            "Audio" => "global::Aibou.Audio.SoundHandle",
            "Shader" => "global::Aibou.Rendering.Shaders.ShaderAsset",
            _ => "global::Aibou.Content.Assets.Aibou" + Kind
        };
        internal bool External => Kind is "Mesh" or "Audio" or "Shader";
        internal bool HasHandle => Kind is not ("Audio" or "Shader");
        internal string Storage => HasHandle ? $"global::Aibou.Content.AssetHandle<{Type}>" : Type;
    }

    private static Entry[] Order(Entry[] entries)
    {
        var names = new Dictionary<string, Entry?>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (names.ContainsKey(entry.Path) || entry.Name == entry.Group)
            {
                throw new FormatException($"Duplicate or reserved asset name '{entry.Path}'.");
            }
            names.Add(entry.Path, entry);
            names[entry.Name] = names.ContainsKey(entry.Name) ? null : entry;
        }

        var ready = new Queue<Entry>();
        var remaining = new int[entries.Length + 1];
        foreach (var entry in entries)
        {
            if (names.ContainsKey(entry.Path + "Uri"))
            {
                throw new FormatException($"Asset '{entry.Path}Uri' conflicts with a URI constant.");
            }
            foreach (string reference in entry.References)
            {
                if (!names.TryGetValue(reference, out var dependency) || dependency is null)
                {
                    throw new Configuration.Error(DependencyError,
                        $"Asset '{entry.Path}' has a missing or ambiguous dependency '{reference}'.");
                }
                entry.Dependencies.Add(dependency);
                dependency.Dependents.Add(entry);
            }
            remaining[entry.Id] = entry.Dependencies.Count;
            if (entry.Dependencies.Count == 0)
            {
                ready.Enqueue(entry);
            }
        }

        var sorted = new List<Entry>(entries.Length);
        while (ready.Count != 0)
        {
            var entry = ready.Dequeue();
            sorted.Add(entry);
            foreach (var dependent in entry.Dependents)
            {
                if (--remaining[dependent.Id] == 0)
                {
                    ready.Enqueue(dependent);
                }
            }
        }
        if (sorted.Count != entries.Length)
        {
            var blocked = entries.Where(e => remaining[e.Id] > 0).Select(e => e.Path);
            throw new Configuration.Error(DependencyError, $"Dependency cycle blocks: {string.Join(", ", blocked)}.");
        }
        return sorted.ToArray();
    }

    private static void Emit(XElement root, string name, StringBuilder source)
    {
        var entries = root.Items("assets").Select((item, i) => new Entry(item, i + 1)).ToArray();
        var sorted = Order(entries);
        if (name is "Asset" or "AssetDescriptor" or "AssetKind" or "All" or "GetDependencies" or "Loaded"
            or "IExternalLoader" or "LoadAllAsync" || entries.Any(e => e.Group == name))
        {
            throw new FormatException($"Manifest class '{name}' conflicts with a generated member.");
        }
        source.AppendLine("""
                public enum AssetKind { Model, Mesh, Texture, Material, Audio, Shader }

                public readonly record struct Asset
                {
                    internal Asset(int id, string name, string uri, AssetKind kind, int offset, int count)
                    {
                        Id = id;
                        Name = name;
                        Uri = uri;
                        Kind = kind;
                        Offset = offset;
                        Count = count;
                    }
                    internal int Id { get; }
                    internal int Offset { get; }
                    internal int Count { get; }
                    public string Name { get; }
                    public string Uri { get; }
                    public AssetKind Kind { get; }
                }

                public readonly record struct AssetDescriptor<T>
                {
                    internal AssetDescriptor(Asset asset) => Asset = asset;
                    internal Asset Asset { get; }
                    public string Name => Asset.Name;
                    public string Uri => Asset.Uri;
                    public AssetKind Kind => Asset.Kind;
                    public static implicit operator Asset(AssetDescriptor<T> descriptor) => descriptor.Asset;
                }
            """);
        int offset = 0;
        var dependencies = new List<string>();
        foreach (var group in entries.GroupBy(e => e.Group))
        {
            source.AppendLine($"    public static class {group.Key}").AppendLine("    {");
            foreach (var entry in group)
            {
                source.AppendLine($"        public const string {entry.Name}Uri = {Configuration.Literal(entry.Uri)};")
                    .AppendLine($"        public static readonly AssetDescriptor<{entry.Type}> {entry.Name} = new(")
                    .AppendLine($"            new Asset({entry.Id}, \"{entry.Name}\", {entry.Name}Uri, AssetKind.{entry.Kind}, {offset}, {entry.Dependencies.Count}));");
                dependencies.AddRange(entry.Dependencies.Select(d => d.Path));
                offset += entry.Dependencies.Count;
            }
            source.AppendLine("    }");
        }
        source.AppendLine($"    private static readonly Asset[] s_all = [{string.Join(", ", entries.Select(e => e.Path))}];")
            .AppendLine($"    private static readonly Asset[] s_dependencies = [{string.Join(", ", dependencies)}];")
            .AppendLine("    public static global::System.ReadOnlySpan<Asset> All => s_all;")
            .AppendLine("    public static global::System.ReadOnlySpan<Asset> GetDependencies(Asset asset) =>")
            .AppendLine("        new(s_dependencies, asset.Offset, asset.Count);");
        EmitLoader(source, sorted);
    }

    private static void EmitLoader(StringBuilder source, Entry[] sorted)
    {
        var kinds = sorted.GroupBy(e => e.Kind).ToArray();
        var external = kinds.Select(group => group.First()).Where(e => e.External).ToArray();
        if (external.Length != 0)
        {
            // These assets have no URI loader on IContentManager. Make missing integrations a compile error.
            source.AppendLine("    public interface IExternalLoader").AppendLine("    {");
            foreach (var entry in external)
            {
                source.AppendLine($"        {Task}<{entry.Storage}> Load{entry.Kind}Async(AssetDescriptor<{entry.Type}> asset, {Token} cancellationToken);");
            }
            source.AppendLine("    }");
        }
        string loader = external.Length == 0 ? "" : ", IExternalLoader external";
        string asyncModifier = sorted.Length == 0 ? "" : "async ";
        source.AppendLine($"    public static {asyncModifier}{Task}<Loaded> LoadAllAsync({Manager} content{loader}, {Token} cancellationToken = default, Loaded reuse = default)")
            .AppendLine("    {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(content);")
            .AppendLine("        cancellationToken.ThrowIfCancellationRequested();");
        if (sorted.Length == 0)
        {
            source.AppendLine("        return default;").AppendLine("    }").AppendLine("    public readonly struct Loaded { }");
            return;
        }
        if (external.Length != 0)
        {
            source.AppendLine("        global::System.ArgumentNullException.ThrowIfNull(external);");
        }
        // Even a cache hit in the engine's Task-based loaders can allocate. Validate a caller-owned
        // snapshot rather than sharing mutable handles across managers or reissuing warm loads.
        source.AppendLine("        if (global::System.Object.ReferenceEquals(content, reuse.Content)");
        if (external.Length != 0)
        {
            source.AppendLine("            && global::System.Object.ReferenceEquals(external, reuse.External)");
        }
        foreach (var entry in sorted)
        {
            source.AppendLine($"            && reuse.TryGet({entry.Path}, out _)");
        }
        source.AppendLine("           )").AppendLine("        {").AppendLine("            return reuse;").AppendLine("        }")
            .AppendLine("        var loaded = new Loaded { Content = content };");
        if (external.Length != 0)
        {
            source.AppendLine("        loaded.External = external;");
        }
        foreach (var entry in sorted)
        {
            string call = entry.External ? $"external.Load{entry.Kind}Async({entry.Path}" : $"content.Load{entry.Kind}Async({entry.Path}Uri";
            source.AppendLine($"        loaded.Asset{entry.Id} = await {call}, cancellationToken).ConfigureAwait(false);");
        }
        source.AppendLine("        return loaded;").AppendLine("    }")
            .AppendLine("    public struct Loaded").AppendLine("    {")
            .AppendLine($"        internal {Manager}? Content;");
        if (external.Length != 0)
        {
            source.AppendLine("        internal IExternalLoader? External;");
        }
        foreach (var entry in sorted)
        {
            source.AppendLine($"        internal {entry.Storage}{(entry.Kind == "Shader" ? "?" : "")} Asset{entry.Id};");
        }
        foreach (var group in kinds)
        {
            var first = group.First();
            string nullable = first.Kind == "Audio" ? "" : "?";
            string annotation = first.Kind == "Audio" ? "" : "[global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] ";
            source.AppendLine($"        public readonly bool TryGet(AssetDescriptor<{first.Type}> descriptor, {annotation}out {first.Type}{nullable} value)")
                .AppendLine("        {")
                .AppendLine("            var stored = descriptor.Asset.Id switch")
                .AppendLine("            {");
            foreach (var entry in group)
            {
                source.AppendLine($"                {entry.Id} => Asset{entry.Id},");
            }
            source.AppendLine("                _ => default").AppendLine("            };");
            if (first.HasHandle)
            {
                source.AppendLine("            value = null;")
                    .AppendLine($"            return stored.IsValid && Content is not null && Content.TryGet{first.Kind}(stored, out value) && value is not null;");
            }
            else
            {
                source.AppendLine("            value = stored;")
                    .AppendLine(first.Kind == "Audio" ? "            return value.IsValid;" : "            return value is not null;");
            }
            source.AppendLine("        }");
        }
        source.AppendLine("    }");
    }
}
