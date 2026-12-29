using System.CommandLine;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Aibou.Tool;

internal static class PublishCommand
{
    private static readonly string[] SupportedRids = ["win-x64", "win-arm64", "linux-x64", "linux-arm64", "browser-wasm"];

    internal static bool IsSupportedRid(string rid) => SupportedRids.Contains(rid, StringComparer.Ordinal);

    public static Command Create()
    {
        Command command = new("publish", "Publish, verify and zip a game.");
        Option<string?> project = ToolOptions.Project();
        Option<string> rid = ToolOptions.Rid();
        Option<string?> expectedPixel = new("--expect-pixel");
        command.Options.Add(project);
        command.Options.Add(rid);
        command.Options.Add(expectedPixel);
        command.SetAction(async (parseResult, cancellationToken) =>
            await RunAsync(
                parseResult.GetValue(project),
                parseResult.GetValue(rid) ?? "win-x64",
                parseResult.GetValue(expectedPixel),
                cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(
        string? projectArgument,
        string rid,
        string? expectedPixel = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupportedRid(rid))
        {
            throw new ArgumentException($"Unsupported RID '{rid}'. Use win-x64, win-arm64, linux-x64, linux-arm64, or browser-wasm.");
        }

        if (expectedPixel is not null)
        {
            if (rid == "browser-wasm")
            {
                throw new ArgumentException("--expect-pixel is only supported for native publish targets.");
            }
            if (expectedPixel.Length != 8 || expectedPixel.Any(static value => !Uri.IsHexDigit(value)))
            {
                throw new ArgumentException("--expect-pixel must contain exactly eight hexadecimal RGBA digits, for example 6495EDFF.");
            }

            expectedPixel = expectedPixel.ToUpperInvariant();
        }

        string project = ToolPaths.ResolveProject(projectArgument);
        string projectName = Path.GetFileNameWithoutExtension(project);
        string projectDirectory = Path.GetDirectoryName(project)!;
        string releaseRoot = Path.Combine(projectDirectory, "artifacts", "publish", rid);
        string payload = rid == "browser-wasm"
            ? Path.Combine(releaseRoot, "wwwroot")
            : Path.Combine(releaseRoot, "build");
        if (Directory.Exists(releaseRoot))
        {
            Directory.Delete(releaseRoot, recursive: true);
        }
        Directory.CreateDirectory(releaseRoot);

        List<string> publishArguments =
        [
            "publish", project, "--configuration", "Release",
            "--output", rid == "browser-wasm" ? releaseRoot : payload,
            "-p:AibouPackagedProject=" + projectName,
            "-r", rid
        ];
        if (rid == "browser-wasm")
        {
            publishArguments.Add("-p:CopyOutputSymbolsToPublishDirectory=false");
        }
        else
        {
            publishArguments.Add("--self-contained");
            publishArguments.Add("true");
        }
        await ToolProcess.RunAsync("dotnet", publishArguments, cancellationToken: cancellationToken);

        string zip = Path.Combine(releaseRoot, $"{projectName}-{rid}.zip");
        if (rid == "browser-wasm")
        {
            EnsureWebPayload(payload);
            await BrowserSmokeCommand.RunAsync(payload);
        }
        else
        {
            string executable = ResolvePublishedHost(payload, projectName, rid);
            if (ShouldRunStrictHostVerify(rid))
            {
                await RunStrictHostVerifyAsync(executable, payload, releaseRoot, expectedPixel, cancellationToken);
            }
            else
            {
                Console.WriteLine($"Skipping native host verification for {rid}: it cannot run on this OS/architecture.");
            }
            StoreSymbols(payload, Path.Combine(releaseRoot, "symbols"));
        }

        if (File.Exists(zip))
        {
            File.Delete(zip);
        }
        ZipFile.CreateFromDirectory(payload, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
        Console.WriteLine($"Ready: {zip}{Environment.NewLine}Unpacked: {payload}");
        return 0;
    }

    internal static string ResolvePublishedHost(string payload, string projectName, string rid)
    {
        string executable = Path.Combine(payload, rid.StartsWith("win-", StringComparison.Ordinal) ? projectName + ".exe" : projectName);
        if (File.Exists(executable))
        {
            return executable;
        }

        string dll = Path.Combine(payload, projectName + ".dll");
        if (!File.Exists(dll))
        {
            throw new FileNotFoundException($"Published host '{projectName}' was not found in '{payload}'.");
        }

        return dll;
    }

    internal static bool ShouldRunStrictHostVerify(string rid) => IsHostCompatible(
        rid,
        OperatingSystem.IsWindows(),
        OperatingSystem.IsLinux(),
        RuntimeInformation.ProcessArchitecture);

    internal static bool IsHostCompatible(string rid, bool isWindows, bool isLinux, Architecture architecture) => rid switch
    {
        "win-x64" => isWindows && architecture == Architecture.X64,
        "win-arm64" => isWindows && architecture == Architecture.Arm64,
        "linux-x64" => isLinux && architecture == Architecture.X64,
        "linux-arm64" => isLinux && architecture == Architecture.Arm64,
        _ => false
    };

    private static async Task RunStrictHostVerifyAsync(
        string executable,
        string workingDirectory,
        string resultDirectory,
        string? expectedPixel,
        CancellationToken cancellationToken)
    {
        string resultPath = Path.Combine(resultDirectory, $".aibou-verify-{Guid.NewGuid():N}.json");
        List<string> arguments = [executable];
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            arguments.Insert(0, "dotnet");
        }

        arguments.Add("--aibou-run");
        arguments.Add("verify");
        arguments.Add("--aibou-software");
        arguments.Add("--aibou-result");
        arguments.Add(resultPath);
        if (expectedPixel is not null)
        {
            arguments.Add("--aibou-expect-pixel");
            arguments.Add(expectedPixel);
        }

        string command = arguments[0];
        IEnumerable<string> commandArguments = arguments.Skip(1);
        try
        {
            ToolProcessResult result = await ToolProcess.RunCaptureWithTimeoutAsync(
                command,
                commandArguments,
                workingDirectory,
                TimeSpan.FromMinutes(5),
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                Console.Write(result.StandardOutput);
            }
            if (!string.IsNullOrWhiteSpace(result.StandardError))
            {
                Console.Error.Write(result.StandardError);
            }

            PrintVerifyChecks(resultPath);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"Packaged verify mode exited with code {result.ExitCode}.");
            }
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                "Packaged verify mode exceeded its five-minute timeout; the game process tree was stopped. Fix the startup/rendering stall and retry publish.",
                exception);
        }
        finally
        {
            if (File.Exists(resultPath))
            {
                File.Delete(resultPath);
            }
        }
    }

    private static void PrintVerifyChecks(string resultPath)
    {
        if (!File.Exists(resultPath))
        {
            throw new InvalidDataException(
                $"Packaged verify mode did not write its result file '{resultPath}'. Ensure the game uses GameApplication.RunMain().");
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(resultPath));
        if (!document.RootElement.TryGetProperty("checks", out JsonElement checks) ||
            checks.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"Packaged verify result '{resultPath}' has no checks array.");
        }

        foreach (JsonElement check in checks.EnumerateArray())
        {
            string name = check.GetProperty("name").GetString() ?? "(unnamed)";
            bool passed = check.GetProperty("passed").GetBoolean();
            string detail = check.GetProperty("detail").GetString() ?? "";
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}: {detail}");
        }
    }

    private static void StoreSymbols(string payload, string symbolsDirectory)
    {
        string[] symbols = Directory.GetFiles(payload, "*.pdb", SearchOption.TopDirectoryOnly);
        if (symbols.Length == 0)
        {
            return;
        }

        Directory.CreateDirectory(symbolsDirectory);
        foreach (string symbol in symbols)
        {
            File.Move(symbol, Path.Combine(symbolsDirectory, Path.GetFileName(symbol)), overwrite: true);
        }
    }

    private static void EnsureWebPayload(string payload)
    {
        string[] required =
        [
            "index.html",
            "main.js",
            "_framework/dotnet.js",
            "_content/Aibou.RHI.WebGpu/aibou-webgpu.js",
            "_content/Aibou.RHI.WebGpu/state.js",
            "_content/Aibou.Audio.WebAudio/aibou-audio.js"
        ];
        foreach (string file in required)
        {
            string fullPath = Path.Combine(payload, file.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Browser publish is missing '{file}' under '{payload}'.");
            }
        }
    }
}
