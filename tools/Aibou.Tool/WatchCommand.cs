using System.CommandLine;
using System.Text.Json;

namespace Aibou.Tool;

internal static class WatchCommand
{
    public static Command Create()
    {
        Command command = new("watch", "Watch a desktop or browser game project.");
        Option<string?> project = ToolOptions.Project();
        Option<int> port = ToolOptions.Port();
        command.Options.Add(project);
        command.Options.Add(port);
        command.SetAction(async (parseResult, cancellationToken) =>
            await RunAsync(parseResult.GetValue(project), parseResult.GetValue(port), cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(
        string? projectArgument,
        int port = ToolOptions.DefaultPort,
        CancellationToken cancellationToken = default)
    {
        string project = ToolPaths.ResolveProject(projectArgument);
        using CancellationTokenSource watchCancellation = new();
        using CancellationTokenSource linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watchCancellation.Token);
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            watchCancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            if (await IsWebProjectAsync(project, linkedCancellation.Token))
            {
                return await WebWatch.RunAsync(project, port, linkedCancellation.Token);
            }

            return await ToolProcess.RunInteractiveAsync(
                "dotnet",
                ["watch", "run", "--project", project, "-c", "Debug"],
                Path.GetDirectoryName(project),
                linkedCancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    internal static async Task<bool> IsWebProjectAsync(string project, CancellationToken cancellationToken)
    {
        string output = await ToolProcess.CaptureAsync(
            "dotnet",
            ["msbuild", project, "-getProperty:UsingMicrosoftNETSdkWebAssembly,RuntimeIdentifier", "-nologo"],
            cancellationToken: cancellationToken);
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement properties = document.RootElement.GetProperty("Properties");
        string? sdk = ReadProperty(properties, "UsingMicrosoftNETSdkWebAssembly");
        string? rid = ReadProperty(properties, "RuntimeIdentifier");
        return string.Equals(sdk, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rid, "browser-wasm", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadProperty(JsonElement properties, string name) =>
        properties.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;
}
