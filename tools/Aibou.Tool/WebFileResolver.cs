namespace Aibou.Tool;

internal interface IWebFileResolver
{
    bool TryResolve(string relativeUrlPath, out string fullPath);
}

internal sealed class DirectoryResolver : IWebFileResolver
{
    private readonly string _root;

    public DirectoryResolver(string root, bool requireExists = true)
    {
        _root = Path.GetFullPath(root);
        if (requireExists && !Directory.Exists(_root))
        {
            throw new DirectoryNotFoundException($"Web output directory '{_root}' does not exist.");
        }
    }

    public bool TryResolve(string relativeUrlPath, out string fullPath)
    {
        if (!ToolPaths.TryResolveUnderRoot(_root, relativeUrlPath, out fullPath) || !File.Exists(fullPath))
        {
            fullPath = string.Empty;
            return false;
        }

        return true;
    }
}

internal sealed class DevelopmentResolver : IWebFileResolver
{
    private readonly StaticWebAssetsManifest _manifest;
    private readonly DirectoryResolver _fallback;

    public DevelopmentResolver(StaticWebAssetsManifest manifest, string fallbackRoot)
    {
        _manifest = manifest;
        _fallback = new DirectoryResolver(fallbackRoot, requireExists: false);
    }

    public bool TryResolve(string relativeUrlPath, out string fullPath) =>
        _manifest.TryResolve(relativeUrlPath, out fullPath) ||
        _fallback.TryResolve(relativeUrlPath, out fullPath);
}
