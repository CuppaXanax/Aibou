using System.CommandLine;

namespace Aibou.Tool;

internal static class CookCommand
{
    public static Command Create()
    {
        Command command = new("cook", "Cook project content through the Aibou SDK target.");
        Option<string?> project = ToolOptions.Project();
        Option<string> configuration = new("--configuration")
        {
            DefaultValueFactory = _ => "Debug"
        };
        Option<string?> rid = new("--rid");
        Option<bool> force = new("--force");
        Option<int?> jobs = new("--jobs", "-j")
        {
            Description = "How many CPU cores to cook with. Defaults to all of them."
        };
        command.Options.Add(project);
        command.Options.Add(configuration);
        command.Options.Add(rid);
        command.Options.Add(force);
        command.Options.Add(jobs);
        command.SetAction(async (parseResult, cancellationToken) =>
            await RunAsync(
                parseResult.GetValue(project),
                parseResult.GetValue(configuration) ?? "Debug",
                parseResult.GetValue(rid),
                parseResult.GetValue(force),
                parseResult.GetValue(jobs),
                cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(
        string? projectArgument,
        string configuration,
        string? rid,
        bool force,
        int? jobs = null,
        CancellationToken cancellationToken = default)
    {
        if (jobs < 1)
        {
            throw new ArgumentException("--jobs must be at least 1.");
        }

        if (!configuration.Equals("Debug", StringComparison.OrdinalIgnoreCase) &&
            !configuration.Equals("Release", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("--configuration must be Debug or Release.");
        }

        configuration = configuration.Equals("Debug", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
        string project = ToolPaths.ResolveProject(projectArgument);
        string projectDirectory = Path.GetDirectoryName(project)!;
        List<string> propertyArguments = [$"-p:Configuration={configuration}"];
        if (rid is not null)
        {
            propertyArguments.Add($"-p:RuntimeIdentifier={rid}");
        }

        if (jobs is not null)
        {
            propertyArguments.Add($"-p:AibouCookJobs={jobs}");
        }

        string cookOutput = await ResolveCookOutputAsync(project, propertyArguments, projectDirectory, cancellationToken);
        string stamp = Path.Combine(cookOutput, ".cook.stamp");
        if (force && File.Exists(stamp))
        {
            File.Delete(stamp);
        }

        List<string> arguments = ["msbuild", project, "-restore", "-t:AibouCookContent"];
        arguments.AddRange(propertyArguments);
        arguments.Add("-nologo");
        await ToolProcess.RunAsync("dotnet", arguments, projectDirectory, cancellationToken);

        string packageDirectory = Path.Combine(cookOutput, "package");
        if (!File.Exists(Path.Combine(packageDirectory, "manifest.json")))
        {
            throw new InvalidOperationException(
                $"The Aibou SDK cook target did not produce '{packageDirectory}\\manifest.json'. Check that the project uses Aibou.Sdk.");
        }

        Console.WriteLine(packageDirectory);
        return 0;
    }

    private static async Task<string> ResolveCookOutputAsync(
        string project,
        IReadOnlyList<string> properties,
        string projectDirectory,
        CancellationToken cancellationToken)
    {
        List<string> arguments = ["msbuild", project, "-getProperty:AibouCookOutput"];
        arguments.AddRange(properties);
        arguments.Add("-nologo");
        string output = await ToolProcess.CaptureAsync(
            "dotnet",
            arguments,
            cancellationToken: cancellationToken);

        string cookOutput = output.Trim();
        if (string.IsNullOrWhiteSpace(cookOutput))
        {
            throw new InvalidOperationException(
                $"MSBuild did not define AibouCookOutput for '{project}'. Ensure Aibou.Sdk is imported.");
        }

        return Path.GetFullPath(cookOutput, projectDirectory);
    }
}
