using System.CommandLine;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Aibou.Tool;

internal static class DoctorCommand
{
    public static Command Create()
    {
        Command command = new("doctor", "Check Aibou development prerequisites.");
        command.SetAction(async (_, _) => await RunAsync());
        return command;
    }

    private static async Task<int> RunAsync()
    {
        bool ready = true;
        string sdkOutput = await ToolProcess.CaptureAsync("dotnet", ["--list-sdks"], throwOnFailure: false);
        bool hasSdk = sdkOutput.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Any(static line => line.TrimStart().StartsWith("11.", StringComparison.Ordinal));
        Report(hasSdk, ".NET SDK 11", hasSdk ? "found" : "Install .NET SDK 11.0.101 or a later 11.0 feature band.");
        ready &= hasSdk;

        string workloads = await ToolProcess.CaptureAsync("dotnet", ["workload", "list"], throwOnFailure: false);
        bool hasWasm = workloads.Contains("wasm-tools", StringComparison.OrdinalIgnoreCase);
        Report(hasWasm, "browser-wasm workload", hasWasm ? "installed" : "Run: dotnet workload install wasm-tools");
        ready &= hasWasm;

        bool browser = await ProbeBrowserAsync();
        Report(browser, "WebGPU browser", browser
            ? "available"
            : "Install current Microsoft Edge or Chrome; set AIBOU_BROWSER to its executable path.");
        ready &= browser;

        (bool packagesResolved, string packageMessage) = CheckAibouPackages();
        Report(packagesResolved, "Aibou NuGet packages", packageMessage);
        ready &= packagesResolved;

        (bool dxcRequired, bool dxcFound, string dxcMessage) = await CheckDxcAsync();
        Report(!dxcRequired || dxcFound, "Aibou SDK DXC", dxcMessage);
        ready &= !dxcRequired || dxcFound;

        bool butler = ToolPaths.FindExecutable("butler") is not null;
        Report(butler, "itch.io butler", butler ? "found" : "Optional: install butler and run 'butler login' before deploying.");
        bool steamcmd = ToolPaths.FindExecutable("steamcmd") is not null;
        Report(steamcmd, "SteamCMD", steamcmd ? "found" : "Optional: install SteamCMD and authenticate before deploying.");

        Console.WriteLine(ready ? "Ready for Aibou development." : "Resolve the required items above.");
        return ready ? 0 : 1;
    }

    private static async Task<(bool Required, bool Found, string Message)> CheckDxcAsync()
    {
        string[] projectFiles = Directory.GetFiles(Environment.CurrentDirectory, "*.csproj", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                                  && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        List<string> missing = [];
        bool required = false;
        foreach (string projectFile in projectFiles)
        {
            string output = await ToolProcess.CaptureAsync(
                "dotnet",
                ["msbuild", projectFile, "-getProperty:AibouCookTarget,AibouDxcExecutable"],
                throwOnFailure: false);
            try
            {
                using JsonDocument document = JsonDocument.Parse(output);
                JsonElement properties = document.RootElement.GetProperty("Properties");
                string target = properties.GetProperty("AibouCookTarget").GetString() ?? string.Empty;
                string path = properties.GetProperty("AibouDxcExecutable").GetString() ?? string.Empty;
                if (target is not ("windows" or "linux"))
                {
                    continue;
                }

                required = true;
                if (!File.Exists(path))
                {
                    missing.Add($"{Path.GetFileName(projectFile)}: {path}");
                }
            }
            catch (JsonException)
            {
                // Projects without the Aibou SDK do not expose these properties.
            }
            catch (KeyNotFoundException)
            {
                // Projects without the Aibou SDK do not expose these properties.
            }
        }

        if (!required)
        {
            return (false, true, "not required (no Aibou SDK Windows/Linux project found).");
        }
        if (missing.Count == 0)
        {
            return (true, true, "found in the restored Microsoft.Direct3D.DXC package.");
        }
        return (true, false, $"Missing DXC: {string.Join(", ", missing)}. Run 'dotnet restore' to fetch Microsoft.Direct3D.DXC, or set AibouDxcExecutable.");
    }

    private static (bool Resolved, string Message) CheckAibouPackages()
    {
        string root = Environment.CurrentDirectory;
        string[] projectFiles = Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                                  && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Dictionary<string, HashSet<string>> requiredByProject = new(StringComparer.OrdinalIgnoreCase);
        foreach (string projectFile in projectFiles)
        {
            XDocument project = XDocument.Load(projectFile);
            HashSet<string> required = new(StringComparer.OrdinalIgnoreCase);
            foreach (XElement reference in project.Descendants().Where(static element => element.Name.LocalName == "PackageReference"))
            {
                string? packageId = (string?)reference.Attribute("Include") ?? (string?)reference.Attribute("Update");
                if (packageId?.StartsWith("Aibou.", StringComparison.OrdinalIgnoreCase) == true)
                {
                    required.Add(packageId);
                }
            }
            if (required.Count != 0)
            {
                requiredByProject.Add(projectFile, required);
            }
        }

        if (requiredByProject.Count == 0)
        {
            return (true, "No Aibou package references found in this directory.");
        }

        List<string> missing = [];
        foreach ((string projectFile, HashSet<string> required) in requiredByProject)
        {
            string assetsFile = Path.Combine(Path.GetDirectoryName(projectFile)!, "obj", "project.assets.json");
            if (!File.Exists(assetsFile))
            {
                missing.AddRange(required.Select(packageId => $"{packageId} ({Path.GetFileName(projectFile)}: not restored)"));
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assetsFile));
            if (!document.RootElement.TryGetProperty("libraries", out JsonElement libraries))
            {
                missing.AddRange(required.Select(packageId => $"{packageId} ({Path.GetFileName(projectFile)}: no package assets)"));
                continue;
            }

            HashSet<string> resolved = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                string packageId = library.Name.Split('/', 2)[0];
                if (packageId.StartsWith("Aibou.", StringComparison.OrdinalIgnoreCase))
                {
                    resolved.Add(packageId);
                }
            }
            HashSet<string> requested = ReadRestoredAibouReferences(document.RootElement, required);
            missing.AddRange(requested.Except(resolved, StringComparer.OrdinalIgnoreCase)
                .Select(packageId => $"{packageId} ({Path.GetFileName(projectFile)})"));
        }

        string[] orderedMissing = missing
            .OrderBy(static packageId => packageId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (orderedMissing.Length == 0)
        {
            int packageCount = requiredByProject.Values.Sum(static packageIds => packageIds.Count);
            return (true, $"Resolved {packageCount} Aibou package reference(s).");
        }

        string help = $"Missing: {string.Join(", ", orderedMissing)}. Run 'dotnet restore'. For a workspace feed, add it with: dotnet nuget add source \"C:\\path\\to\\Aibou\\artifacts\\packages\" --name AibouWorkspace";
        return (false, help);
    }

    private static HashSet<string> ReadRestoredAibouReferences(
        JsonElement assets,
        HashSet<string> projectReferences)
    {
        HashSet<string> requested = new(StringComparer.OrdinalIgnoreCase);
        if (assets.TryGetProperty("projectFileDependencyGroups", out JsonElement groups))
        {
            foreach (JsonProperty group in groups.EnumerateObject())
            {
                foreach (JsonElement dependency in group.Value.EnumerateArray())
                {
                    string? packageId = dependency.GetString()?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (packageId?.StartsWith("Aibou.", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        requested.Add(packageId);
                    }
                }
            }
        }

        return requested.Count == 0 ? projectReferences : requested;
    }

    private static async Task<bool> ProbeBrowserAsync()
    {
        int port = ToolPaths.GetFreePort();
        using HttpListener listener = new();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        Task response = RespondToProbeAsync(listener);
        try
        {
            await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
            CdpSession session = browser.Session;
            await session.SendAsync("Page.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
            await session.SendAsync("Runtime.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
            await session.SendAsync(
                "Page.navigate",
                new CdpNavigateParameters($"http://127.0.0.1:{port}/"),
                CdpJsonContext.Default.CdpNavigateParameters);
            await response;
            JsonElement frameTreeResult = await session.SendAsync(
                "Page.getFrameTree",
                new CdpEmptyParameters(),
                CdpJsonContext.Default.CdpEmptyParameters);
            CdpFrameTreeResponse frameTree = JsonSerializer.Deserialize(
                frameTreeResult.GetRawText(),
                CdpJsonContext.Default.CdpFrameTreeResponse)
                ?? throw new InvalidDataException("DevTools returned an invalid frame tree.");
            JsonElement contextResult = await session.SendAsync(
                "Page.createIsolatedWorld",
                new CdpCreateWorldParameters(frameTree.FrameTree.Frame.Id, "AibouDoctor", true),
                CdpJsonContext.Default.CdpCreateWorldParameters);
            CdpCreateWorldResponse context = JsonSerializer.Deserialize(
                contextResult.GetRawText(),
                CdpJsonContext.Default.CdpCreateWorldResponse)
                ?? throw new InvalidDataException("DevTools did not create an execution context.");
            JsonElement result = await session.SendAsync(
                "Runtime.evaluate",
                new CdpEvaluateParameters("Boolean(navigator.gpu)", context.ExecutionContextId, true, true),
                CdpJsonContext.Default.CdpEvaluateParameters);
            return result.TryGetProperty("result", out JsonElement value) &&
                   value.TryGetProperty("value", out JsonElement gpu) &&
                   gpu.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"WebGPU browser probe failed: {exception.Message}");
            return false;
        }
        finally
        {
            listener.Close();
            try
            {
                await response;
            }
            catch (HttpListenerException)
            {
            }
        }
    }

    private static async Task RespondToProbeAsync(HttpListener listener)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        context.Response.ContentType = "text/html; charset=utf-8";
        byte[] response = Encoding.UTF8.GetBytes("<!doctype html><title>Aibou WebGPU probe</title>");
        await context.Response.OutputStream.WriteAsync(response);
        context.Response.Close();
    }

    private static void Report(bool success, string name, string detail) =>
        Console.WriteLine($"{(success ? "[ok]" : "[missing]")} {name}: {detail}");
}
