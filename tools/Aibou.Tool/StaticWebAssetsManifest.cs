using System.Text.Json;

namespace Aibou.Tool;

internal sealed class StaticWebAssetsManifest
{
    private readonly string[] _contentRoots;
    private readonly JsonElement _root;

    private StaticWebAssetsManifest(string[] contentRoots, JsonElement root)
    {
        _contentRoots = contentRoots;
        _root = root;
    }

    public static StaticWebAssetsManifest Load(string path)
    {
        string manifestPath = Path.GetFullPath(path);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        JsonElement documentRoot = document.RootElement;
        JsonElement rootsElement = documentRoot.GetProperty("ContentRoots");
        string manifestDirectory = Path.GetDirectoryName(manifestPath)!;
        string[] contentRoots = rootsElement
            .EnumerateArray()
            .Select(root => root.GetString()
                ?? throw new InvalidDataException($"Static Web Assets manifest '{manifestPath}' contains a null content root."))
            .Select(root => Path.GetFullPath(root, manifestDirectory))
            .ToArray();

        return new StaticWebAssetsManifest(contentRoots, documentRoot.GetProperty("Root").Clone());
    }

    public bool TryResolve(string relativeUrlPath, out string fullPath)
    {
        fullPath = string.Empty;
        string normalizedPath = DecodeUrlPath(relativeUrlPath).TrimStart('/');
        string[] segments = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        JsonElement node = _root;
        JsonElement patternsNode = default;
        bool hasPatternsNode = HasPatterns(node);
        if (hasPatternsNode)
        {
            patternsNode = node;
        }

        int matchedSegments = 0;
        while (matchedSegments < segments.Length &&
            TryGetChild(node, segments[matchedSegments], out JsonElement child))
        {
            node = child;
            matchedSegments++;
            if (HasPatterns(node))
            {
                patternsNode = node;
                hasPatternsNode = true;
            }
        }

        if (matchedSegments == segments.Length &&
            TryGetAsset(node, out int contentRootIndex, out string? subPath) &&
            TryResolveUnderContentRoot(contentRootIndex, subPath, out fullPath))
        {
            return true;
        }

        return hasPatternsNode &&
            TryResolvePattern(patternsNode, segments, out fullPath);
    }

    private bool TryResolvePattern(JsonElement node, string[] segments, out string fullPath)
    {
        fullPath = string.Empty;
        if (!node.TryGetProperty("Patterns", out JsonElement patterns) ||
            patterns.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement pattern in patterns.EnumerateArray())
        {
            if (!pattern.TryGetProperty("Pattern", out JsonElement patternElement) ||
                patternElement.ValueKind != JsonValueKind.String ||
                !pattern.TryGetProperty("Depth", out JsonElement depthElement) ||
                !depthElement.TryGetInt32(out int depth) ||
                !pattern.TryGetProperty("ContentRootIndex", out JsonElement rootIndexElement) ||
                !rootIndexElement.TryGetInt32(out int contentRootIndex) ||
                depth < 0 ||
                depth > segments.Length)
            {
                continue;
            }

            string patternName = patternElement.GetString()!;
            int remainingSegments = segments.Length - depth;
            if (patternName == "**" && remainingSegments >= 1)
            {
                string subPath = string.Join(Path.DirectorySeparatorChar, segments.Skip(depth));
                if (TryResolveUnderContentRoot(contentRootIndex, subPath, out fullPath))
                {
                    return true;
                }
            }
            else if (patternName == "*" && remainingSegments == 1)
            {
                if (TryResolveUnderContentRoot(contentRootIndex, segments[depth], out fullPath))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool TryResolveUnderContentRoot(int contentRootIndex, string? subPath, out string fullPath)
    {
        fullPath = string.Empty;
        if ((uint)contentRootIndex >= (uint)_contentRoots.Length ||
            string.IsNullOrEmpty(subPath) ||
            !ToolPaths.TryResolveUnderRoot(_contentRoots[contentRootIndex], subPath, out string candidate) ||
            !File.Exists(candidate))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    private static bool HasPatterns(JsonElement node) =>
        node.TryGetProperty("Patterns", out JsonElement patterns) &&
        patterns.ValueKind == JsonValueKind.Array &&
        patterns.GetArrayLength() > 0;

    private static bool TryGetChild(JsonElement node, string name, out JsonElement child)
    {
        if (node.TryGetProperty("Children", out JsonElement children) &&
            children.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in children.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    child = property.Value;
                    return true;
                }
            }
        }

        child = default;
        return false;
    }

    private static bool TryGetAsset(JsonElement node, out int contentRootIndex, out string? subPath)
    {
        contentRootIndex = 0;
        subPath = null;
        if (!node.TryGetProperty("Asset", out JsonElement asset) ||
            asset.ValueKind != JsonValueKind.Object ||
            !asset.TryGetProperty("ContentRootIndex", out JsonElement rootIndexElement) ||
            !rootIndexElement.TryGetInt32(out contentRootIndex) ||
            !asset.TryGetProperty("SubPath", out JsonElement subPathElement) ||
            subPathElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        subPath = subPathElement.GetString();
        return !string.IsNullOrEmpty(subPath);
    }

    private static string DecodeUrlPath(string path)
    {
        string decoded = path;
        while (true)
        {
            string next = Uri.UnescapeDataString(decoded);
            if (string.Equals(next, decoded, StringComparison.Ordinal))
            {
                return decoded;
            }

            decoded = next;
        }
    }
}
