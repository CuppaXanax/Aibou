using System.CommandLine;
using System.Text;

namespace Aibou.Tool;

internal static class DeployCommand
{
    public static Command Create()
    {
        Command deploy = new("deploy", "Publish and deploy to a distribution platform.");
        deploy.Subcommands.Add(CreateItchCommand());
        deploy.Subcommands.Add(CreateSteamCommand());
        return deploy;
    }

    private static Command CreateItchCommand()
    {
        Command command = new("itch", "Push a build to an itch.io channel with butler.");
        Option<string?> project = ToolOptions.Project();
        Option<string> rid = ToolOptions.Rid();
        Option<string?> destination = new("--itch");
        command.Options.Add(project);
        command.Options.Add(rid);
        command.Options.Add(destination);
        command.SetAction(async (parseResult, _) => await DeployItchAsync(
            parseResult.GetValue(project),
            parseResult.GetValue(rid) ?? "win-x64",
            parseResult.GetValue(destination)));
        return command;
    }

    private static Command CreateSteamCommand()
    {
        Command command = new("steam", "Stage and upload a Windows or Linux build with SteamCMD.");
        Option<string?> project = ToolOptions.Project();
        Option<string> rid = ToolOptions.Rid();
        Option<string?> appId = new("--app-id");
        Option<string?> depotId = new("--depot-id");
        Option<string?> username = new("--steam-user");
        command.Options.Add(project);
        command.Options.Add(rid);
        command.Options.Add(appId);
        command.Options.Add(depotId);
        command.Options.Add(username);
        command.SetAction(async (parseResult, _) => await DeploySteamAsync(
            parseResult.GetValue(project),
            parseResult.GetValue(rid) ?? "win-x64",
            parseResult.GetValue(appId),
            parseResult.GetValue(depotId),
            parseResult.GetValue(username) ?? Environment.GetEnvironmentVariable("STEAM_USERNAME")));
        return command;
    }

    private static async Task<int> DeployItchAsync(string? project, string rid, string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            throw new ArgumentException("Supply --itch owner/slug.");
        }

        int publishResult = await PublishCommand.RunAsync(project, rid);
        if (publishResult != 0)
        {
            return publishResult;
        }

        string projectPath = ToolPaths.ResolveProject(project);
        string release = GetReleaseDirectory(projectPath, rid);
        string payload = rid == "browser-wasm"
            ? Path.Combine(release, "wwwroot")
            : Path.Combine(release, "build");
        string channel = GetItchChannel(rid);
        string butler = ToolPaths.FindExecutable("butler")
            ?? throw new FileNotFoundException("Install itch.io butler and authenticate with 'butler login'.");
        await ToolProcess.RunAsync(butler, ["push", payload, $"{destination}:{channel}"]);
        return 0;
    }

    internal static string GetItchChannel(string rid) => rid switch
    {
        "browser-wasm" => "html5",
        "win-arm64" => "windows-arm64",
        "win-x64" => "windows-x64",
        "linux-x64" => "linux-x64",
        "linux-arm64" => "linux-arm64",
        _ => throw new ArgumentException($"Unsupported itch.io RID '{rid}'.")
    };

    internal static bool IsSupportedSteamRid(string rid) =>
        rid is "win-x64" or "win-arm64" or "linux-x64" or "linux-arm64";

    private static async Task<int> DeploySteamAsync(
        string? project,
        string rid,
        string? appId,
        string? depotId,
        string? username)
    {
        if (!IsSupportedSteamRid(rid))
        {
            throw new ArgumentException("Steam deployment supports win-x64, win-arm64, linux-x64, and linux-arm64; browser-wasm is not supported.");
        }
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(depotId) || string.IsNullOrWhiteSpace(username))
        {
            throw new ArgumentException("Supply --app-id, --depot-id, and --steam-user (or STEAM_USERNAME); passwords are never saved.");
        }

        int publishResult = await PublishCommand.RunAsync(project, rid);
        if (publishResult != 0)
        {
            return publishResult;
        }

        string projectPath = ToolPaths.ResolveProject(project);
        string name = Path.GetFileNameWithoutExtension(projectPath);
        string release = GetReleaseDirectory(projectPath, rid);
        string payload = Path.Combine(release, "build");
        string steamcmd = ToolPaths.FindExecutable("steamcmd")
            ?? throw new FileNotFoundException("Install SteamCMD before deploying.");
        InstallCachedSteamConfig(steamcmd);
        string vdf = Path.Combine(release, "app_build.vdf");
        string contentRoot = Path.GetFileName(payload);
        string outputRoot = Path.Combine(release, "steam-output");
        Directory.CreateDirectory(outputRoot);
        string escapedName = name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        string escapedRoot = contentRoot.Replace("\\", "\\\\", StringComparison.Ordinal);
        string escapedOutput = outputRoot.Replace("\\", "\\\\", StringComparison.Ordinal);
        await File.WriteAllTextAsync(vdf, $$"""
            "AppBuild"
            {
                "AppID" "{{appId}}"
                "Desc" "{{escapedName}} {{rid}}"
                "BuildOutput" "{{escapedOutput}}"
                "ContentRoot" "{{escapedRoot}}"
                "Depots"
                {
                    "{{depotId}}"
                    {
                        "FileMapping"
                        {
                            "LocalPath" "*"
                            "DepotPath" "."
                            "Recursive" "1"
                        }
                    }
                }
            }
            """);
        await ToolProcess.RunAsync(steamcmd, ["+@ShutdownOnFailedCommand", "1", "+login", username, "+run_app_build", vdf, "+quit"]);
        Console.WriteLine("SteamPipe staged a build. Setting a live branch remains a Steamworks decision.");
        return 0;
    }

    private static void InstallCachedSteamConfig(string steamcmd)
    {
        string? steamcmdDirectory = Path.GetDirectoryName(steamcmd);
        if (string.IsNullOrWhiteSpace(steamcmdDirectory))
        {
            return;
        }

        string configPath = Path.Combine(steamcmdDirectory, "config", "config.vdf");
        string? configBase64 = Environment.GetEnvironmentVariable("STEAM_CONFIG_VDF_B64");
        if (!string.IsNullOrWhiteSpace(configBase64))
        {
            string config;
            try
            {
                config = Encoding.UTF8.GetString(Convert.FromBase64String(configBase64));
            }
            catch (FormatException exception)
            {
                throw new ArgumentException("STEAM_CONFIG_VDF_B64 must contain a base64-encoded Steam config.vdf file.", exception);
            }

            if (config.Contains("\"Password\"", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The Steam config supplied through STEAM_CONFIG_VDF_B64 must not contain a password.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.WriteAllText(configPath, config);
            Console.WriteLine("Using cached Steam config.vdf for non-interactive Steam Guard authentication.");
        }
        else if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase) &&
                 !File.Exists(configPath))
        {
            throw new InvalidOperationException(
                "CI Steam deployment needs STEAM_CONFIG_VDF_B64 containing a password-free cached Steam config.vdf. " +
                "Complete Steam Guard authentication once outside CI; never store a Steam password.");
        }
    }

    private static string GetReleaseDirectory(string projectPath, string rid) =>
        Path.Combine(Path.GetDirectoryName(projectPath)!, "artifacts", "publish", rid);
}
