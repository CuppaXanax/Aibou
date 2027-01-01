using System.CommandLine;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Aibou.Tool;

/// <summary>Gives every session command the same results, errors and exit codes, with or without <c>--json</c>.</summary>
internal static class SessionOutput
{
    public const string JsonOptionName = "--json";

    public static Option<bool> JsonOption() => new(JsonOptionName)
    {
        Description = "Print one JSON object to standard output, for success and failure alike."
    };

    public static Option<string> SessionOption() => new("--session")
    {
        Description = "The session name, for running more than one game at a time.",
        DefaultValueFactory = static _ => SessionClient.DefaultSession
    };

    public static void SetAction(
        Command command,
        Option<bool> json,
        Func<ParseResult, CancellationToken, Task<JsonObject>> run,
        Action<JsonObject> print) =>
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            bool asJson = parseResult.GetValue(json);
            try
            {
                JsonObject result = await run(parseResult, cancellationToken);
                if (asJson)
                {
                    Console.WriteLine(result.ToJsonString());
                }
                else
                {
                    print(result);
                }
                return 0;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                WriteError(exception as ToolException ?? new ToolException("tool_error", exception.Message), asJson);
                return 1;
            }
        });

    /// <summary>Reports bad arguments as JSON when they were meant for a session command run with <c>--json</c>.</summary>
    public static bool TryWriteParseErrors(ParseResult parseResult)
    {
        if (parseResult.Errors.Count == 0
            || !parseResult.CommandResult.Command.Options.Any(static option => option.Name == JsonOptionName)
            || !parseResult.Tokens.TakeWhile(static token => token.Value != "--").Any(static token => token.Value == JsonOptionName))
        {
            return false;
        }

        WriteError(
            new ToolException("invalid_arguments", string.Join(" ", parseResult.Errors.Select(static error => error.Message))),
            asJson: true);
        return true;
    }

    public static void PrintStatus(JsonObject result)
    {
        Console.WriteLine($"{(string?)result["name"]}: {Moment(result)}, seed {result["seed"]}");
        if (result["fault"] is { } fault)
        {
            Console.WriteLine($"Stopped by an error: {fault}");
        }
        if (result["replay"] is JsonObject replay)
        {
            Console.WriteLine((bool)replay["finished"]! ? $"Replay of {replay["frames"]} frames finished" : $"Replaying {replay["frames"]} frames");
        }
        PrintChoices(result);
    }

    public static void PrintChoices(JsonObject result)
    {
        foreach (JsonNode? choice in result["choices"] as JsonArray ?? [])
        {
            Console.WriteLine($"  {choice!["number"]}. {(string?)choice["text"]} ({(string?)choice["id"]})");
        }
    }

    public static string Moment(JsonObject result) => string.Create(
        CultureInfo.InvariantCulture, $"frame {result["frame"]}, {(double?)result["timeSeconds"] ?? 0:0.###} s");

    private static void WriteError(ToolException exception, bool asJson)
    {
        JsonObject error = exception.Error;
        if (asJson)
        {
            Console.WriteLine(new JsonObject { ["ok"] = false, ["error"] = error.DeepClone() }.ToJsonString());
            return;
        }

        Console.Error.WriteLine($"aibou: {exception.Message} [{exception.Code}]");
        if (error["exception"] is JsonObject thrown)
        {
            Console.Error.WriteLine($"  {(string?)thrown["type"]}: {(string?)thrown["message"]}");
            if (thrown["file"] is { } file)
            {
                Console.Error.WriteLine($"  at {(string?)file}:{thrown["line"]}");
            }
        }
        foreach (JsonNode? diagnostic in error["diagnostics"] as JsonArray ?? [])
        {
            string location = diagnostic!["line"] is { } line ? $"{(string?)diagnostic["file"]}:{line}" : (string?)diagnostic["file"] ?? "";
            Console.Error.WriteLine($"  {location}: {(string?)diagnostic["code"]}: {(string?)diagnostic["message"]}");
        }
        foreach (JsonNode? line in error["output"] as JsonArray ?? [])
        {
            Console.Error.WriteLine($"  | {(string?)line}");
        }
        if (error["hint"] is { } hint)
        {
            Console.Error.WriteLine($"  {(string?)hint}");
        }
    }
}
