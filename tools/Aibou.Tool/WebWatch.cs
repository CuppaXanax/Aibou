using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;

namespace Aibou.Tool;

internal static class WebWatch
{
    private static readonly TimeSpan DebounceInterval = TimeSpan.FromMilliseconds(300);
    private static readonly HashSet<string> IgnoredSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "artifacts",
        ".git",
        ".vs",
        ".vscode",
        "node_modules",
        "TestResults"
    };

    public static async Task<int> RunAsync(string project, int port, CancellationToken cancellationToken)
    {
        string projectDirectory = Path.GetDirectoryName(project)!;
        string watchRoot = Directory.GetParent(projectDirectory)?.FullName
            ?? throw new InvalidOperationException($"Could not determine the watch root for '{projectDirectory}'.");
        Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });
        long lastChangeTimestamp = 0;
        using FileSystemWatcher watcher = new(watchRoot)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024
        };
        FileSystemEventHandler changed = (_, eventArgs) => SignalChange(eventArgs.FullPath);
        RenamedEventHandler renamed = (_, eventArgs) => SignalChange(eventArgs.FullPath);
        watcher.Changed += changed;
        watcher.Created += changed;
        watcher.Deleted += changed;
        watcher.Renamed += renamed;
        watcher.Error += (_, _) => SignalChange(watchRoot);
        watcher.EnableRaisingEvents = true;

        void SignalChange(string path)
        {
            if (path.Equals(watchRoot, StringComparison.OrdinalIgnoreCase) || IsRelevantChange(watchRoot, path))
            {
                Interlocked.Exchange(ref lastChangeTimestamp, Stopwatch.GetTimestamp());
                changes.Writer.TryWrite(true);
            }
        }

        ToolProcessOutput firstBuild = await BuildAsync(project, cancellationToken);
        if (firstBuild.ExitCode != 0)
        {
            return 1;
        }

        string outputRoot = await GetOutputRootAsync(project, cancellationToken);
        EnsureIndexExists(outputRoot);
        using CancellationTokenSource watchCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using WebServer server = new(outputRoot, port, development: true);
        Task serverTask = server.RunAsync(watchCancellation.Token);
        Console.WriteLine(
            $"Serving {outputRoot} at http://127.0.0.1:{port}/ — watching {watchRoot} (Ctrl+C to stop)");
        Task rebuildTask = RunRebuildLoopAsync(
            project,
            server,
            changes.Reader,
            () => Volatile.Read(ref lastChangeTimestamp),
            watchCancellation.Token);
        try
        {
            await serverTask;
        }
        finally
        {
            watchCancellation.Cancel();
            changes.Writer.TryComplete();
            watcher.Dispose();
            await rebuildTask;
        }

        return 0;
    }

    internal static bool IsRelevantChange(string watchRoot, string fullPath)
    {
        string relativePath;
        try
        {
            string canonicalRoot = Path.GetFullPath(watchRoot);
            string canonicalPath = Path.GetFullPath(fullPath);
            relativePath = Path.GetRelativePath(canonicalRoot, canonicalPath);
            if (Path.IsPathRooted(relativePath) ||
                relativePath.Equals("..", StringComparison.Ordinal) ||
                relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
            {
                return false;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }

        string[] segments = relativePath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in segments)
        {
            if (IgnoredSegments.Contains(segment))
            {
                return false;
            }
        }

        string fileName = Path.GetFileName(relativePath);
        return !fileName.StartsWith('~') &&
            !fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
            !fileName.EndsWith(".swp", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RunRebuildLoopAsync(
        string project,
        WebServer server,
        ChannelReader<bool> changes,
        Func<long> getLastChangeTimestamp,
        CancellationToken cancellationToken)
    {
        try
        {
            while (await changes.WaitToReadAsync(cancellationToken))
            {
                await WaitForQuietPeriodAsync(changes, getLastChangeTimestamp, cancellationToken);
                await server.NotifyAsync("building", "");
                Stopwatch timer = Stopwatch.StartNew();
                ToolProcessOutput build;
                try
                {
                    build = await BuildAsync(project, cancellationToken);
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or Win32Exception)
                {
                    Console.WriteLine("Build failed");
                    await server.NotifyAsync("error", exception.Message);
                    continue;
                }

                timer.Stop();
                if (build.ExitCode != 0)
                {
                    Console.WriteLine("Build failed");
                    await server.NotifyAsync("error", FormatBuildOutput(build.Lines));
                    continue;
                }

                try
                {
                    string outputRoot = await GetOutputRootAsync(project, cancellationToken);
                    EnsureIndexExists(outputRoot);
                    server.SetRoot(outputRoot);
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or KeyNotFoundException or ArgumentException or NotSupportedException)
                {
                    Console.WriteLine("Build failed");
                    await server.NotifyAsync("error", exception.Message);
                    continue;
                }

                Console.WriteLine($"Rebuilt in {timer.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}s");
                await server.NotifyAsync("reload", "");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task WaitForQuietPeriodAsync(
        ChannelReader<bool> changes,
        Func<long> getLastChangeTimestamp,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            while (changes.TryRead(out _))
            {
            }

            long lastChange = getLastChangeTimestamp();
            TimeSpan remaining = DebounceInterval - Stopwatch.GetElapsedTime(lastChange);
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, cancellationToken);
            }

            while (changes.TryRead(out _))
            {
            }

            if (getLastChangeTimestamp() == lastChange)
            {
                return;
            }
        }
    }

    private static async Task<ToolProcessOutput> BuildAsync(string project, CancellationToken cancellationToken) =>
        await ToolProcess.RunStreamingCaptureAsync(
            "dotnet",
            ["build", project, "-c", "Debug", "-nologo"],
            Path.GetDirectoryName(project),
            cancellationToken);

    private static async Task<string> GetOutputRootAsync(string project, CancellationToken cancellationToken)
    {
        string output = await ToolProcess.CaptureAsync(
            "dotnet",
            ["msbuild", project, "-c", "Debug", "-getProperty:OutDir", "-nologo"],
            cancellationToken: cancellationToken);
        using JsonDocument document = JsonDocument.Parse(output);
        string outputDirectory = document.RootElement
            .GetProperty("Properties")
            .GetProperty("OutDir")
            .GetString()
            ?? throw new InvalidOperationException($"MSBuild returned no OutDir for '{project}'.");
        string projectDirectory = Path.GetDirectoryName(project)!;
        string absoluteOutputDirectory = Path.GetFullPath(outputDirectory.Trim(), projectDirectory);
        return Path.Combine(absoluteOutputDirectory, "wwwroot");
    }

    private static void EnsureIndexExists(string outputRoot)
    {
        string indexPath = Path.Combine(outputRoot, "index.html");
        if (!File.Exists(indexPath))
        {
            throw new DirectoryNotFoundException(
                $"The Web build output does not contain index.html at '{indexPath}'.");
        }
    }

    private static string FormatBuildOutput(IReadOnlyList<string> lines)
    {
        string[] errors = lines
            .Where(static line => line.Contains(": error ", StringComparison.Ordinal))
            .TakeLast(40)
            .ToArray();
        return string.Join(Environment.NewLine, errors.Length > 0 ? errors : lines.TakeLast(40));
    }
}
