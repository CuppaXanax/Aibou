using System.CommandLine;
using System.IO.Compression;

namespace Aibou.Tool;

internal static class PublishCommand
{
    private static readonly string[] SupportedRids = ["win-x64", "win-arm64", "browser-wasm"];

    public static Command Create()
    {
        Command command = new("publish", "Publish, smoke-check and zip a game.");
        Option<string?> project = ToolOptions.Project();
        Option<string> rid = ToolOptions.Rid();
        command.Options.Add(project);
        command.Options.Add(rid);
        command.SetAction(async (parseResult, _) =>
            await RunAsync(parseResult.GetValue(project), parseResult.GetValue(rid) ?? "win-x64"));
        return command;
    }

    internal static async Task<int> RunAsync(string? projectArgument, string rid)
    {
        if (!SupportedRids.Contains(rid, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unsupported RID '{rid}'. Use win-x64, win-arm64, or browser-wasm.");
        }

        string project = Path.GetFullPath(projectArgument ?? ToolPaths.FindProject());
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("Game project was not found.", project);
        }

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
        await ToolProcess.RunAsync("dotnet", publishArguments);

        string zip = Path.Combine(releaseRoot, $"{projectName}-{rid}.zip");
        if (rid == "browser-wasm")
        {
            EnsureWebPayload(payload);
            await ShaderPackaging.CaptureAsync(project, rid, payload);
            await BrowserSmokeCommand.RunAsync(payload, capture: false);
        }
        else
        {
            string executable = ResolvePublishedHost(payload, projectName);
            await ShaderPackaging.CaptureAsync(project, rid, payload, executable);
            await RunStrictHostSmokeAsync(executable, payload);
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

    private static string ResolvePublishedHost(string payload, string projectName)
    {
        string executable = Path.Combine(payload, projectName + ".exe");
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

    private static async Task RunStrictHostSmokeAsync(string executable, string workingDirectory)
    {
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            await ToolProcess.RunAsync("dotnet", [executable, "--smoke", "--software"], workingDirectory);
            return;
        }

        await ToolProcess.RunAsync(executable, ["--smoke", "--software"], workingDirectory);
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
            "_content/Aibou.Rhi.WebGpu/aibou-webgpu.js",
            "_content/Aibou.Rhi.WebGpu/state.js",
            "_content/Aibou.Audio.Web/aibou-audio.js"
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
