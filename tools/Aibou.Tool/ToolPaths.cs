using System.Net;
using System.Net.Sockets;

namespace Aibou.Tool;

internal static class ToolPaths
{
    internal const string SearchPathVariable = "PATH";

    private static readonly IReadOnlyDictionary<string, string> MimeTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".html"] = "text/html; charset=utf-8",
            [".js"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8",
            [".json"] = "application/json",
            [".wasm"] = "application/wasm",
            [".dat"] = "application/octet-stream",
            [".pdb"] = "application/octet-stream",
            [".pak"] = "application/octet-stream",
            [".bin"] = "application/octet-stream",
            [".png"] = "image/png",
            [".svg"] = "image/svg+xml",
            [".woff2"] = "font/woff2"
        };

    public static string FindProject()
    {
        string[] projects = Directory.GetFiles(Environment.CurrentDirectory, "*.csproj", SearchOption.TopDirectoryOnly);
        return projects.Length switch
        {
            1 => projects[0],
            0 => throw new FileNotFoundException("No .csproj in the current directory. Supply --project <game.csproj>. Candidates: (none)."),
            _ => throw new InvalidOperationException(
                $"More than one .csproj found in the current directory. Supply --project <game.csproj>. Candidates:{Environment.NewLine}{string.Join(Environment.NewLine, projects.Select(static path => $"  {Path.GetFileName(path)}"))}")
        };
    }

    public static string ResolveProject(string? projectArgument)
    {
        string project = Path.GetFullPath(projectArgument ?? FindProject());
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("Game project was not found.", project);
        }

        return project;
    }

    public static string? FindExecutable(string name)
    {
        string? path = Environment.GetEnvironmentVariable(SearchPathVariable);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string[] suffixes = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : ["", ".sh"];
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string suffix in suffixes)
            {
                string candidate = Path.Combine(directory, name + suffix);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static int GetFreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static string GetMimeType(string path) =>
        MimeTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");

    public static bool TryResolveUnderRoot(string root, string requestPath, out string fullPath)
    {
        fullPath = string.Empty;
        try
        {
            DirectoryInfo rootInfo = new(Path.GetFullPath(root));
            string canonicalRoot = rootInfo.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? rootInfo.FullName;
            string decodedPath = DecodeRequestPath(requestPath).TrimStart('/', '\\');
            string candidate = Path.GetFullPath(Path.Combine(canonicalRoot, decodedPath));
            string relative = Path.GetRelativePath(canonicalRoot, candidate);
            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (Path.IsPathRooted(relative) ||
                relative == ".." ||
                relative.StartsWith($"..{Path.DirectorySeparatorChar}", comparison) ||
                relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", comparison))
            {
                return false;
            }

            if (ContainsReparsePoint(canonicalRoot, relative))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool ContainsReparsePoint(string root, string relative)
    {
        string current = root;
        string[] parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current))
            {
                continue;
            }

            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static string DecodeRequestPath(string requestPath)
    {
        string decoded = requestPath;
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
