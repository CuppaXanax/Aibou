using System.Diagnostics;
using Aibou.Drawing;
using Microsoft.Win32;

namespace Aibou.Drawing.Fonts;

/// <summary>Discovers installed TrueType fonts on Windows and Linux.</summary>
public static class DrawingSystemFontCatalog
{
    private const int MaximumFontBytes = 64 * 1024 * 1024;
    private const int FontConfigWaitMilliseconds = 3_000;
    private const int FontConfigShutdownWaitMilliseconds = 1_000;

    /// <summary>Enumerates installed TrueType fonts supported by the managed drawing font reader.</summary>
    public static IReadOnlyList<DrawingSystemFont> Discover()
    {
        IEnumerable<string> fontFiles = OperatingSystem.IsWindows()
            ? DiscoverWindowsFontFiles()
            : OperatingSystem.IsLinux()
                ? DiscoverLinuxFontFiles()
                : [];
        StringComparer pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        HashSet<string> seen = new(pathComparer);
        List<DrawingSystemFont> fonts = [];
        foreach (string file in fontFiles)
        {
            if (!file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(file);
                if (!seen.Add(fullPath) || new FileInfo(fullPath).Length is <= 0 or > MaximumFontBytes)
                {
                    continue;
                }

                using TrueTypeFontFace face = new(File.ReadAllBytes(fullPath));
                fonts.Add(new DrawingSystemFont(face.FamilyName, fullPath));
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidDataException or IndexOutOfRangeException or OverflowException)
            {
                continue;
            }
        }

        return fonts.AsReadOnly();
    }

    private static HashSet<string> DiscoverWindowsFontFiles()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        string fontsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (string.IsNullOrEmpty(fontsDirectory))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string userFontsDirectory = string.IsNullOrEmpty(localAppData)
            ? fontsDirectory
            : Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
        HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);
        foreach ((RegistryKey? Key, string Directory) entry in new[]
        {
            (Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"), fontsDirectory),
            (Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"), userFontsDirectory)
        })
        {
            if (entry.Key is null)
            {
                continue;
            }

            using (entry.Key)
            {
                foreach (string valueName in entry.Key.GetValueNames())
                {
                    if (entry.Key.GetValue(valueName) is not string registeredFile)
                    {
                        continue;
                    }

                    string path = Path.IsPathRooted(registeredFile)
                        ? registeredFile
                        : Path.Combine(entry.Directory, registeredFile);
                    if (!Path.IsPathRooted(registeredFile) && !File.Exists(path))
                    {
                        path = Path.Combine(fontsDirectory, registeredFile);
                    }
                    files.Add(path);
                }
            }
        }
        return files;
    }

    private static List<string> DiscoverLinuxFontFiles()
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        return DiscoverWithFallback(DiscoverFontConfigFiles, GetLinuxFallbackDirectories());
    }

    internal static List<string> DiscoverWithFallback(
        Func<List<string>> primaryDiscovery,
        IEnumerable<string> fallbackDirectories)
    {
        ArgumentNullException.ThrowIfNull(primaryDiscovery);
        ArgumentNullException.ThrowIfNull(fallbackDirectories);
        try
        {
            List<string> discovered = primaryDiscovery();
            if (discovered.Count != 0)
            {
                return discovered;
            }
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or
            UnauthorizedAccessException or TimeoutException or ObjectDisposedException)
        {
            Trace.WriteLine($"Fontconfig discovery failed; using standard font directories. {exception.Message}");
        }

        return EnumerateFontFilesFromDirectories(fallbackDirectories);
    }

    internal static List<string> EnumerateFontFilesFromDirectories(IEnumerable<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        List<string> fallbackFiles = [];
        foreach (string directory in directories)
        {
            if (!string.IsNullOrWhiteSpace(directory))
            {
                AddFontFiles(directory, fallbackFiles);
            }
        }
        return fallbackFiles;
    }

    private static List<string> GetLinuxFallbackDirectories()
    {
        List<string> directories = [];
        string root = Path.GetPathRoot(AppContext.BaseDirectory) ?? Path.DirectorySeparatorChar.ToString();
        directories.Add(Path.Combine(root, "usr", "share", "fonts"));
        directories.Add(Path.Combine(root, "usr", "local", "share", "fonts"));
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            directories.Add(Path.Combine(profile, ".local", "share", "fonts"));
            directories.Add(Path.Combine(profile, ".fonts"));
        }
        return directories;
    }

    private static void AddFontFiles(string directory, List<string> destination)
    {
        try
        {
            destination.AddRange(Directory.EnumerateFiles(directory, "*.ttf", SearchOption.AllDirectories));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Could not enumerate installed font directory '{directory}'. {exception.Message}");
        }
    }

    private static List<string> DiscoverFontConfigFiles()
    {
        using Process process = new()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "fc-list",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("--format=%{file}\\n");
        if (!process.Start())
        {
            return [];
        }

        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(FontConfigWaitMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            if (!process.WaitForExit(FontConfigShutdownWaitMilliseconds))
            {
                process.StandardOutput.Dispose();
                ObserveOutputFailure(outputTask);
                throw new TimeoutException($"Fontconfig discovery exceeded {FontConfigWaitMilliseconds} ms.");
            }

            ObserveOutputFailure(outputTask);
            throw new TimeoutException($"Fontconfig discovery exceeded {FontConfigWaitMilliseconds} ms.");
        }

        string output = outputTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            Trace.WriteLine($"Fontconfig discovery exited with code {process.ExitCode}; using standard font directories.");
            return [];
        }

        return output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .ToList();
    }

    private static void ObserveOutputFailure(Task<string> outputTask)
    {
        try
        {
            _ = outputTask.GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Trace.WriteLine($"Fontconfig output ended during process shutdown. {exception.Message}");
        }
    }
}
