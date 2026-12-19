using System.CommandLine;
using System.Text.Json;

namespace Aibou.Tool;

internal static class WatchCommand
{
    public static Command Create()
    {
        Command command = new("watch", "Watch a desktop game project and run it with .NET Hot Reload.");
        Option<string?> project = ToolOptions.Project();
        command.Options.Add(project);
        command.SetAction(async (parseResult, cancellationToken) =>
            await RunAsync(parseResult.GetValue(project), cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(string? projectArgument, CancellationToken cancellationToken = default)
    {
        string project = ToolPaths.ResolveProject(projectArgument);
        if (await IsWebProjectAsync(project, cancellationToken))
        {
            throw new NotSupportedException(
                "Web watch is not supported yet; use 'aibou serve <wwwroot>' to serve a browser build.");
        }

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

    private static async Task<bool> IsWebProjectAsync(string project, CancellationToken cancellationToken)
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
