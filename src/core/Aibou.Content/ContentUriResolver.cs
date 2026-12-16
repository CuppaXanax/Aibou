using Aibou.Content.Importers;

namespace Aibou.Content;

internal sealed class ContentUriResolver
{
    private readonly List<IContentProvider> _providers = [];
    private readonly List<IAssetImporter> _importers = [];

    internal void Register(IContentProvider provider) => _providers.Insert(0, provider);
    internal void Register(IAssetImporter importer) => _importers.Insert(0, importer);
    internal IContentProvider ResolveProvider(string uri) =>
        _providers.FirstOrDefault(provider => provider.CanHandle(uri))
        ?? throw new InvalidOperationException($"No IContentProvider registered for URI '{uri}'.");
    internal IAssetImporter ResolveImporter(string uri) =>
        _importers.FirstOrDefault(importer => importer.CanImport(uri))
        ?? throw new InvalidOperationException($"No IAssetImporter registered for URI '{uri}'.");
    internal IContentProvider? FindProvider(string uri) => _providers.FirstOrDefault(provider => provider.CanHandle(uri));
    internal IAssetImporter? FindImporter(string uri) => _importers.FirstOrDefault(importer => importer.CanImport(uri));

    internal static string Normalize(string uri) => uri.Replace('\\', '/');

    internal static string ResolveRelative(string baseUri, string relativeUri)
    {
        if (relativeUri.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(relativeUri))
        {
            return Normalize(relativeUri);
        }

        string normalizedBase = Normalize(baseUri);
        int lastSlash = normalizedBase.LastIndexOf('/', StringComparison.Ordinal);
        if (lastSlash < 0)
        {
            return Normalize(relativeUri);
        }

        string combined = normalizedBase[..(lastSlash + 1)] + Normalize(relativeUri);
        int schemeIdx = combined.IndexOf("://", StringComparison.Ordinal);
        string prefix = schemeIdx >= 0 ? combined[..(schemeIdx + 3)] : string.Empty;
        string pathPart = schemeIdx >= 0 ? combined[(schemeIdx + 3)..] : combined;
        var segments = new List<string>();
        foreach (string segment in pathPart.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == ".." && segments.Count > 0)
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }
        return prefix + string.Join('/', segments);
    }
}
