using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Aibou.Tool;

/// <summary>Builds a game and starts it paused, waiting for the other session commands.</summary>
internal static partial class PlayCommand
{
    private const int LogTailLines = 20;
    private const int DefaultStartTimeoutSeconds = 120;
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(250);

    public static Command Create()
    {
        Command command = new("play", "Start a game paused and windowless, to drive with advance, inspect, choose, capture and stop.");
        Option<string?> project = ToolOptions.Project();
        Option<string> configuration = new("--configuration", "-c")
        {
            Description = "The build configuration.",
            DefaultValueFactory = static _ => "Debug"
        };
        Option<int?> seed = new("--seed") { Description = "Seed for SimulationRandom. Defaults to 1, so runs repeat." };
        Option<string?> record = new("--record") { Description = "Save this session's seed, inputs and choices to a file as it runs." };
        Option<string?> replay = new("--replay") { Description = "Replay a file saved by --record as the game advances." };
        Option<bool> software = new("--software") { Description = "Render on the CPU, for machines without a usable GPU." };
        Option<bool> noBuild = new("--no-build") { Description = "Start the existing build." };
        Option<int> timeout = new("--timeout")
        {
            Description = "Seconds to wait for the game to start.",
            DefaultValueFactory = static _ => DefaultStartTimeoutSeconds
        };
        Argument<string[]> gameArguments = new("game-arguments")
        {
            Description = "Arguments for the game, after --.",
            Arity = ArgumentArity.ZeroOrMore
        };
        Option<string> session = SessionOutput.SessionOption();
        Option<bool> json = SessionOutput.JsonOption();
        foreach (Option option in (Option[])[project, configuration, seed, record, replay, software, noBuild, timeout, session, json])
        {
            command.Options.Add(option);
        }
        command.Arguments.Add(gameArguments);
        command.Validators.Add(result =>
        {
            if (result.GetResult(replay) is not null && (result.GetResult(record) is not null || result.GetResult(seed) is not null))
            {
                result.AddError("--replay uses the recording's own seed and inputs, so it cannot be combined with --record or --seed.");
            }
        });
        timeout.Validators.Add(result =>
        {
            if (result.Tokens.Count == 1 && int.TryParse(result.Tokens[0].Value, out int seconds) && seconds <= 0)
            {
                result.AddError("--timeout must be at least 1 second.");
            }
        });
        SessionOutput.SetAction(
            command,
            json,
            async (parseResult, cancellationToken) =>
            {
                List<string> arguments = [];
                AddOption(arguments, "--aibou-seed", parseResult.GetValue(seed)?.ToString(CultureInfo.InvariantCulture));
                AddOption(arguments, "--aibou-record", FullPath(parseResult.GetValue(record)));
                AddOption(arguments, "--aibou-replay", ExistingFile(parseResult.GetValue(replay)));
                if (parseResult.GetValue(software))
                {
                    arguments.Add("--aibou-software");
                }
                arguments.AddRange(parseResult.GetValue(gameArguments) ?? []);
                return await RunAsync(
                    parseResult.GetValue(project),
                    parseResult.GetValue(configuration)!,
                    parseResult.GetValue(session)!,
                    build: !parseResult.GetValue(noBuild),
                    TimeSpan.FromSeconds(parseResult.GetValue(timeout)),
                    arguments,
                    cancellationToken);
            },
            static result =>
            {
                SessionOutput.PrintStatus(result);
                Console.WriteLine($"Paused as session '{(string?)result["session"]}'. Game output: {(string?)result["log"]}");
            });
        return command;
    }

    private static async Task<JsonObject> RunAsync(
        string? projectArgument,
        string configuration,
        string session,
        bool build,
        TimeSpan timeout,
        List<string> gameArguments,
        CancellationToken cancellationToken)
    {
        string project;
        try
        {
            project = ToolPaths.ResolveProject(projectArgument);
        }
        catch (Exception exception) when (exception is FileNotFoundException or InvalidOperationException)
        {
            throw new ToolException("project_not_found", exception.Message);
        }

        string pipe = SessionClient.PipeName(session);
        if (await IsRunningAsync(session, cancellationToken))
        {
            throw new ToolException(
                "session_exists",
                $"A game is already running as session '{session}'.",
                "Run 'aibou stop' first, or pass a different --session.");
        }

        if (build)
        {
            await BuildAsync(project, configuration, cancellationToken);
        }
        string target = await GetTargetAsync(project, configuration, cancellationToken);
        string host = Path.ChangeExtension(target, OperatingSystem.IsWindows() ? ".exe" : null);
        ProcessStartInfo startInfo = new(File.Exists(host) ? host : "dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(project)!,
            CreateNoWindow = true
        };
        if (!File.Exists(host))
        {
            startInfo.ArgumentList.Add(target);
        }
        foreach (string argument in (string[])["--aibou-run", "session", "--aibou-session", pipe, .. gameArguments])
        {
            startInfo.ArgumentList.Add(argument);
        }

        string log = SessionClient.LogPath(session);
        JsonObject status = await StartAsync(startInfo, session, log, timeout, cancellationToken);
        status["session"] = session;
        status["log"] = log;
        return status;
    }

    private static async Task<JsonObject> StartAsync(
        ProcessStartInfo startInfo,
        string session,
        string log,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        using Process process = StartDetached(startInfo, log);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                try
                {
                    return await SessionClient.SendAsync(
                        session, new JsonObject { ["command"] = "status" }, deadline.Token, ProbeTimeout);
                }
                catch (ToolException exception) when (exception.Code is "session_not_found" or "session_lost")
                {
                    if (process.HasExited)
                    {
                        throw StartFailed($"The game exited with code {process.ExitCode} before it was ready.", "start_failed", log);
                    }
                    deadline.Token.ThrowIfCancellationRequested();
                }
                catch (ToolException exception)
                {
                    // The game is up but its startup failed. Pass on why, and do not leave it running.
                    await SessionCommands.StopAsync(session, deadline.Token);
                    exception.Error["log"] = log;
                    throw;
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw StartFailed(
                $"The game was not ready within {timeout.TotalSeconds:0} seconds, so it was stopped.",
                "start_timeout",
                log,
                "The game must use GameApplicationBuilder.Create(args) and GameApplication.RunMain(). If it only starts slowly, raise --timeout.");
        }
    }

    // The game outlives this command, so it must not hold the terminal's or a calling script's output open.
    private static Process StartDetached(ProcessStartInfo startInfo, string log)
    {
        using SafeFileHandle input = File.OpenNullHandle();
        using SafeFileHandle output = File.OpenHandle(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        startInfo.StandardInputHandle = input;
        startInfo.StandardOutputHandle = output;
        startInfo.StandardErrorHandle = output;
        startInfo.InheritedHandles = [];
        startInfo.StartDetached = true;
        return Process.Start(startInfo) ?? throw new ToolException("start_failed", $"Could not start '{startInfo.FileName}'.");
    }

    private static ToolException StartFailed(string message, string code, string log, string? hint = null)
    {
        ToolException exception = new(code, message, hint);
        exception.Error["log"] = log;
        using StreamReader reader = new(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        exception.Error["output"] = new JsonArray(
            [.. reader.ReadToEnd().Split('\n').Select(static line => line.TrimEnd()).Where(static line => line.Length > 0)
                .TakeLast(LogTailLines).Select(static line => JsonValue.Create(line))]);
        return exception;
    }

    private static async Task<bool> IsRunningAsync(string session, CancellationToken cancellationToken)
    {
        try
        {
            await SessionClient.SendAsync(session, new JsonObject { ["command"] = "status" }, cancellationToken, ProbeTimeout);
            return true;
        }
        catch (ToolException exception)
        {
            // Any answer, even an error, means a game holds the name.
            return exception.Code is not ("session_not_found" or "session_lost");
        }
    }

    private static async Task BuildAsync(string project, string configuration, CancellationToken cancellationToken)
    {
        ToolProcessResult result = await ToolProcess.RunCaptureWithTimeoutAsync(
            "dotnet",
            ["build", project, "--configuration", configuration, "--nologo", "--verbosity", "quiet"],
            workingDirectory: null,
            BuildTimeout,
            cancellationToken);
        if (result.ExitCode == 0)
        {
            return;
        }

        JsonArray diagnostics = ParseBuildErrors(result.StandardOutput + "\n" + result.StandardError);
        ToolException exception = new("build_failed", $"'{Path.GetFileName(project)}' does not build.");
        if (diagnostics.Count > 0)
        {
            exception.Error["diagnostics"] = diagnostics;
        }
        else
        {
            exception.Error["output"] = new JsonArray(
                [.. (result.StandardOutput + result.StandardError).Split('\n').Select(static line => line.TrimEnd())
                    .Where(static line => line.Length > 0).TakeLast(LogTailLines).Select(static line => JsonValue.Create(line))]);
        }
        throw exception;
    }

    internal static JsonArray ParseBuildErrors(string output)
    {
        JsonArray diagnostics = [];
        HashSet<string> seen = [];
        foreach (string line in output.Split('\n'))
        {
            // MSBuild repeats each error in its summary and for every project that needed the failed one.
            Match match = BuildErrorPattern().Match(line.Trim());
            if (!match.Success || !seen.Add($"{match.Groups["file"]}|{match.Groups["line"]}|{match.Groups["column"]}|{match.Groups["code"]}|{match.Groups["message"]}"))
            {
                continue;
            }

            JsonObject diagnostic = new()
            {
                ["file"] = match.Groups["file"].Value.Trim(),
                ["code"] = match.Groups["code"].Value,
                ["message"] = match.Groups["message"].Value
            };
            if (match.Groups["line"].Success)
            {
                diagnostic["line"] = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture);
            }
            if (match.Groups["column"].Success)
            {
                diagnostic["column"] = int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture);
            }
            diagnostics.Add((JsonNode)diagnostic);
        }
        return diagnostics;
    }

    [GeneratedRegex(@"^(?<file>.+?)(?:\((?<line>\d+)(?:,(?<column>\d+))?[^)]*\))?\s*: error (?<code>[A-Za-z]+\d+)\s*: (?<message>.*?)(?:\s\[[^\]]+\])?$", RegexOptions.CultureInvariant)]
    private static partial Regex BuildErrorPattern();

    private static async Task<string> GetTargetAsync(string project, string configuration, CancellationToken cancellationToken)
    {
        ToolProcessResult result = await ToolProcess.RunCaptureWithTimeoutAsync(
            "dotnet",
            ["msbuild", project, "-getProperty:TargetPath,OutputType", $"-p:Configuration={configuration}", "-nologo"],
            workingDirectory: null,
            BuildTimeout,
            cancellationToken);
        JsonNode? properties = result.ExitCode == 0 ? JsonNode.Parse(result.StandardOutput)?["Properties"] : null;
        string? target = (string?)properties?["TargetPath"];
        if (string.IsNullOrEmpty(target) || (string?)properties?["OutputType"] is not ("Exe" or "WinExe"))
        {
            throw new ToolException(
                "not_a_game", $"'{Path.GetFileName(project)}' is not a desktop executable.", "Pass the game's Windows or Linux host with --project.");
        }
        return File.Exists(target)
            ? target
            : throw new ToolException("not_built", $"'{target}' does not exist.", "Run without --no-build.");
    }

    private static void AddOption(List<string> arguments, string name, string? value)
    {
        if (value is not null)
        {
            arguments.Add(name);
            arguments.Add(value);
        }
    }

    // The game runs in its project directory, not in the caller's.
    private static string? FullPath(string? path) => path is null ? null : Path.GetFullPath(path);

    private static string? ExistingFile(string? path)
    {
        string? full = FullPath(path);
        return full is null || File.Exists(full)
            ? full
            : throw new ToolException("recording_not_found", $"There is no recording at '{full}'.");
    }
}
