using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Aibou.Tool;

/// <summary>Commands that act on a game started by <see cref="PlayCommand"/>.</summary>
internal static class SessionCommands
{
    private const int DefaultUntilChoiceFrames = 3600;
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    public static IEnumerable<Command> Create() => [CreateAdvance(), CreateInspect(), CreateChoose(), CreateCapture(), CreateStop()];

    private static Command CreateAdvance()
    {
        Command command = new("advance", "Run a playing game forward by simulated frames.");
        Option<int?> frames = new("--frames")
        {
            Description = $"Frames to run. Defaults to 1, or to at most {DefaultUntilChoiceFrames} with --until-choice."
        };
        Option<bool> untilChoice = new("--until-choice") { Description = "Stop as soon as the game offers a choice; fail if it never does." };
        Option<string[]> hold = new("--hold")
        {
            Description = "Keys and mouse buttons to hold for these frames, such as Right,Space or MouseLeft.",
            AllowMultipleArgumentsPerToken = true
        };
        Option<string?> pointer = new("--pointer") { Description = "Move the pointer to x,y in pixels." };
        (Option<string> session, Option<bool> json) = AddCommon(command, frames, untilChoice, hold, pointer);
        SessionOutput.SetAction(
            command,
            json,
            async (parseResult, cancellationToken) =>
            {
                bool until = parseResult.GetValue(untilChoice);
                JsonObject request = new()
                {
                    ["command"] = "advance",
                    ["frames"] = parseResult.GetValue(frames) ?? (until ? DefaultUntilChoiceFrames : 1),
                    ["untilChoice"] = until
                };
                string[] held = (parseResult.GetValue(hold) ?? [])
                    .SelectMany(static value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .ToArray();
                if (held.Length > 0)
                {
                    request["hold"] = new JsonArray([.. held.Select(static name => JsonValue.Create(name))]);
                }
                if (parseResult.GetValue(pointer) is { } position)
                {
                    request["pointer"] = ParsePointer(position);
                }
                return await SessionClient.SendAsync(parseResult.GetValue(session)!, request, cancellationToken);
            },
            static result =>
            {
                string reason = (string?)result["stoppedBy"] switch
                {
                    "choice" => "; the game is waiting for a choice",
                    "exit" => "; the game exited",
                    "cancelled" => "; cancelled",
                    _ => ""
                };
                Console.WriteLine($"Advanced {result["framesAdvanced"]} frames to {SessionOutput.Moment(result)}{reason}");
                SessionOutput.PrintChoices(result);
            });
        return command;
    }

    private static Command CreateInspect()
    {
        Command command = new("inspect", "Show a playing game's frame, time, entities and game state.");
        Option<bool> components = new("--components") { Description = "Include every component value of each entity." };
        Option<string?> entity = new("--entity") { Description = "Only show entities with this exact name." };
        (Option<string> session, Option<bool> json) = AddCommon(command, components, entity);
        SessionOutput.SetAction(
            command,
            json,
            (parseResult, cancellationToken) => SessionClient.SendAsync(
                parseResult.GetValue(session)!,
                new JsonObject
                {
                    ["command"] = "inspect",
                    ["components"] = parseResult.GetValue(components),
                    ["entity"] = parseResult.GetValue(entity)
                },
                cancellationToken),
            static result =>
            {
                SessionOutput.PrintStatus(result);
                foreach ((string name, JsonNode? state) in result["state"] as JsonObject ?? [])
                {
                    if (state is JsonObject && state["entities"] is JsonArray entities)
                    {
                        Console.WriteLine($"{name}: {entities.Count} of {state["entityCount"]} entities");
                        foreach (JsonNode? item in entities)
                        {
                            Console.WriteLine($"  {item!.ToJsonString()}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"{name}: {state?.ToJsonString() ?? "null"}");
                    }
                }
            });
        return command;
    }

    private static Command CreateChoose()
    {
        Command command = new("choose", "Pick one of the choices a playing game is offering.");
        Argument<int?> number = new("number")
        {
            Description = "The choice's number, starting at 1.",
            Arity = ArgumentArity.ZeroOrOne
        };
        Option<string?> id = new("--id") { Description = "The choice's id. Unlike its number, it survives reordering." };
        command.Arguments.Add(number);
        (Option<string> session, Option<bool> json) = AddCommon(command, id);
        command.Validators.Add(result =>
        {
            if (result.GetResult(number)?.Tokens.Count > 0 == result.GetResult(id)?.Tokens.Count > 0)
            {
                result.AddError("Pass either a choice number or --id.");
            }
        });
        SessionOutput.SetAction(
            command,
            json,
            (parseResult, cancellationToken) => SessionClient.SendAsync(
                parseResult.GetValue(session)!,
                new JsonObject
                {
                    ["command"] = "choose",
                    ["number"] = parseResult.GetValue(number),
                    ["id"] = parseResult.GetValue(id)
                },
                cancellationToken),
            static result =>
            {
                Console.WriteLine($"Chose {(string?)result["chosen"]?["text"]} ({(string?)result["chosen"]?["id"]})");
                SessionOutput.PrintChoices(result);
            });
        return command;
    }

    private static Command CreateCapture()
    {
        Command command = new("capture", "Save a playing game's last rendered frame as a PNG.");
        Option<string> output = new("--output", "-o") { Description = "The PNG file to write.", Required = true };
        (Option<string> session, Option<bool> json) = AddCommon(command, output);
        SessionOutput.SetAction(
            command,
            json,
            (parseResult, cancellationToken) => SessionClient.SendAsync(
                parseResult.GetValue(session)!,
                new JsonObject
                {
                    ["command"] = "capture",
                    // The game has its own working directory.
                    ["path"] = Path.GetFullPath(parseResult.GetValue(output)!)
                },
                cancellationToken),
            static result =>
            {
                Console.WriteLine($"{(string?)result["path"]} ({result["width"]}x{result["height"]}, {SessionOutput.Moment(result)})");
                if ((int?)result["droppedDraws"] > 0)
                {
                    Console.Error.WriteLine($"aibou: the renderer skipped {result["droppedDraws"]} draws, so this image is incomplete.");
                }
            });
        return command;
    }

    private static Command CreateStop()
    {
        Command command = new("stop", "End a playing game.");
        (Option<string> session, Option<bool> json) = AddCommon(command);
        SessionOutput.SetAction(
            command,
            json,
            (parseResult, cancellationToken) => StopAsync(parseResult.GetValue(session)!, cancellationToken),
            static result => Console.WriteLine((bool?)result["exited"] == true
                ? "Stopped"
                : $"Stopping; process {result["processId"]} is still shutting down"));
        return command;
    }

    /// <summary>Stops the game and waits for its process, so its files can be rebuilt and its session name reused at once.</summary>
    internal static async Task<JsonObject> StopAsync(string session, CancellationToken cancellationToken)
    {
        JsonObject result = await SessionClient.SendAsync(session, new JsonObject { ["command"] = "stop" }, cancellationToken);
        result["exited"] = await WaitForExitAsync((int)result["processId"]!, cancellationToken);
        return result;
    }

    private static async Task<bool> WaitForExitAsync(int processId, CancellationToken cancellationToken)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            await process.WaitForExitAsync(cancellationToken).WaitAsync(ExitTimeout, cancellationToken);
            return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (Exception exception) when (exception is TimeoutException or Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static JsonArray ParsePointer(string value)
    {
        string[] parts = value.Split(',');
        if (parts.Length == 2
            && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
            && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
            && float.IsFinite(x) && float.IsFinite(y))
        {
            return new JsonArray(x, y);
        }
        throw new ToolException("invalid_arguments", $"'{value}' is not a pointer position.", "Use --pointer x,y, for example --pointer 640,360.");
    }

    private static (Option<string> Session, Option<bool> Json) AddCommon(Command command, params Option[] options)
    {
        Option<string> session = SessionOutput.SessionOption();
        Option<bool> json = SessionOutput.JsonOption();
        foreach (Option option in (Option[])[.. options, session, json])
        {
            command.Options.Add(option);
        }
        return (session, json);
    }
}
