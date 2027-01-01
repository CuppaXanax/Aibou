using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aibou.Tool;

/// <summary>Sends requests to a game started by <c>aibou play</c>.</summary>
internal static class SessionClient
{
    public const int Protocol = 1;
    public const string DefaultSession = "default";
    private const int MaxSessionNameLength = 32;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Gets the pipe for a session. It includes the user, because pipe names are shared by everyone on the machine.</summary>
    public static string PipeName(string session)
    {
        if (session.Length is 0 or > MaxSessionNameLength || session.Any(static c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            throw new ToolException(
                "invalid_session_name",
                $"'{session}' is not a session name.",
                $"Use 1 to {MaxSessionNameLength} letters, digits or hyphens.");
        }

        byte[] user = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName));
        return $"aibou-{Convert.ToHexStringLower(user.AsSpan(0, 4))}-{session}";
    }

    /// <summary>Sends one request and returns the game's response, or throws the error it reported.</summary>
    public static async Task<JsonObject> SendAsync(
        string session,
        JsonObject request,
        CancellationToken cancellationToken,
        TimeSpan? connectTimeout = null)
    {
        request["protocol"] = Protocol;
        await using NamedPipeClientStream pipe = new(
            ".", PipeName(session), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(connectTimeout ?? ConnectTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new ToolException(
                "session_not_found",
                $"No game session named '{session}' is running.",
                "Start one with 'aibou play', or pass the --session name it was started with.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ToolException(
                "session_access_denied",
                $"Session '{session}' belongs to another user or privilege level.",
                "Run this command the same way 'aibou play' was run.");
        }

        string? line;
        try
        {
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(request.ToJsonString() + "\n"), cancellationToken);
            using StreamReader reader = new(pipe, Encoding.UTF8, leaveOpen: true);
            line = await reader.ReadLineAsync(cancellationToken);
        }
        catch (IOException)
        {
            line = null;
        }

        if (line is null)
        {
            throw new ToolException(
                "session_lost",
                $"The game closed session '{session}' before it answered.",
                $"It probably crashed. Its output is in {LogPath(session)}");
        }

        JsonObject response;
        try
        {
            response = JsonNode.Parse(line)!.AsObject();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new ToolException("invalid_response", $"The game sent a response that is not valid JSON: {exception.Message}");
        }

        if ((bool?)response["ok"] == true)
        {
            return response;
        }
        JsonObject error = response["error"] as JsonObject
            ?? throw new ToolException("invalid_response", "The game reported a failure without an error.");
        throw new ToolException((JsonObject)error.DeepClone());
    }

    public static string LogPath(string session) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "Aibou",
        "sessions",
        PipeName(session) + ".log");
}
