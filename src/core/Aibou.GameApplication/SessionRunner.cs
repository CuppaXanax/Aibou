using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aibou.Core.Hosting;
using Aibou.Core.Time;

namespace Aibou.GameApplication;

/// <summary>Executes session requests against a paused host. Every member runs on the host thread.</summary>
internal sealed class SessionRunner
{
    private const int MaxFramesPerRequest = 1_000_000;

    // Output is read by people and tools, never embedded in HTML, so keep game text readable.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly GameApplication _application;
    private readonly IAibouHost _host;
    private readonly GameApplicationConfiguration _configuration;
    private readonly SessionRecording? _replay;
    private readonly SessionRecording? _record;
    private readonly string? _recordPath;
    private int _replayIndex;
    private SessionException? _fault;

    public SessionRunner(GameApplication application, SessionRecording? replay)
    {
        _application = application;
        _host = application.Host;
        _configuration = application.Configuration;
        _replay = replay;
        if (_host.Services.GetRequiredService<AibouRunOptions>().RecordPath is { } recordPath)
        {
            _recordPath = Path.GetFullPath(recordPath);
            _record = new SessionRecording
            {
                Version = SessionRecording.CurrentVersion,
                Name = _configuration.Name,
                FixedDeltaTimeSeconds = _configuration.FixedDeltaTimeSeconds
            };
        }
    }

    /// <summary>Gets whether the session is over because a client stopped it or the game asked to exit.</summary>
    public bool Ended { get; private set; }

    private int Frame => checked((int)_host.FrameCount);

    private bool Replaying => _replay is not null
        && (Frame < _replay.Frames || _replayIndex < _replay.Events.Count);

    /// <summary>Starts the game. A failure is kept and reported to clients instead of ending the process unheard.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "Startup failures are reported to the session client.")]
    public void Start()
    {
        try
        {
            if (_replay is not null && _replay.FixedDeltaTimeSeconds != _configuration.FixedDeltaTimeSeconds)
            {
                throw new SessionException(
                    "replay_mismatch",
                    $"The recording steps {_replay.FixedDeltaTimeSeconds} s per frame, but the game steps {_configuration.FixedDeltaTimeSeconds} s.",
                    "Restore the original FixedDeltaTimeSeconds or make a new recording.");
            }
            if (_record is not null)
            {
                _record.Seed = _host.Services.GetRequiredService<SimulationRandom>().Seed;
                Directory.CreateDirectory(Path.GetDirectoryName(_recordPath!)!);
                _record.Save(_recordPath!);
            }
            _application.Start();
        }
        catch (SessionException exception)
        {
            _fault = exception;
        }
        catch (Exception exception)
        {
            _fault = new SessionException("game_start_failed", $"The game failed to start: {exception.Message}", inner: exception);
        }
    }

    /// <summary>Runs one request and returns its single-line JSON response.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "A failing request must answer its client and leave the session usable.")]
    public byte[] Execute(string requestJson, CancellationToken cancellationToken = default)
    {
        try
        {
            return Execute(Parse(requestJson), cancellationToken);
        }
        catch (SessionException exception)
        {
            return Fail(exception);
        }
        catch (Exception exception)
        {
            return Fail(new SessionException("request_failed", exception.Message, inner: exception));
        }
    }

    private static SessionRequest Parse(string json)
    {
        SessionRequest request;
        try
        {
            request = JsonSerializer.Deserialize(json, SessionJsonContext.Default.SessionRequest)
                ?? throw new SessionException("invalid_request", "The request is null.");
        }
        catch (JsonException exception)
        {
            throw new SessionException("invalid_request", $"The request is not valid: {exception.Message}");
        }

        return request.Protocol == SessionRequest.CurrentProtocol
            ? request
            : throw new SessionException(
                "protocol_mismatch",
                $"The client speaks session protocol {request.Protocol}, but this game speaks {SessionRequest.CurrentProtocol}.",
                "Use the Aibou.Tool version that matches the game's Aibou packages.");
    }

    private byte[] Execute(SessionRequest request, CancellationToken cancellationToken)
    {
        // A faulted game can still be inspected and stopped, which is when inspection matters most.
        if (_fault is not null && request.Command is not ("inspect" or "stop"))
        {
            throw _fault;
        }

        switch (request.Command)
        {
            case "status":
                return Respond(WriteStatus);
            case "inspect":
                return Inspect(request);
            case "advance":
                return Advance(request, cancellationToken);
            case "choose":
                return Choose(request);
            case "capture":
                return Capture(request);
            case "stop":
                Ended = true;
                return Respond(static writer => writer.WriteNumber("processId", Environment.ProcessId));
            default:
                throw new SessionException("unknown_command", $"Unknown session command '{request.Command}'.");
        }
    }

    private byte[] Inspect(SessionRequest request)
    {
        var detail = new SessionInspectRequest(request.Components, request.Entity);
        var states = new List<(string Name, byte[] Json)>();
        foreach (ISessionInspector inspector in _host.Services.GetServices<ISessionInspector>())
        {
            try
            {
                states.Add((inspector.Name, Write(writer => inspector.Write(writer, detail))));
            }
            catch (Exception exception)
            {
                throw new SessionException(
                    "inspector_failed", $"Inspector '{inspector.Name}' failed: {exception.Message}", inner: exception);
            }
        }

        return Respond(writer =>
        {
            WriteStatus(writer);
            writer.WriteStartObject("state");
            foreach ((string name, byte[] json) in states)
            {
                writer.WritePropertyName(name);
                writer.WriteRawValue(json);
            }
            writer.WriteEndObject();
        });
    }

    private byte[] Advance(SessionRequest request, CancellationToken cancellationToken)
    {
        int frames = request.Frames ?? 1;
        if (frames is < 1 or > MaxFramesPerRequest)
        {
            throw new SessionException("invalid_frames", $"Advance from 1 through {MaxFramesPerRequest} frames, not {frames}.");
        }

        string[] hold = request.Hold ?? [];
        Vector2? pointer = ReadPointer(request.Pointer);
        ISessionInput? input = _host.Services.GetService<ISessionInput>();
        bool hasInput = hold.Length > 0 || pointer is not null;
        if (hasInput)
        {
            RequireLiveInput();
            ValidateInput(input, hold);
        }

        ISessionChoices? choices = _host.Services.GetService<ISessionChoices>();
        if (request.UntilChoice && choices is null)
        {
            throw NoChoiceProvider();
        }

        int start = Frame;
        string stoppedBy;
        try
        {
            while (true)
            {
                ReplayChoices(choices);
                if (request.UntilChoice && choices!.Current.Count > 0)
                {
                    stoppedBy = "choice";
                    break;
                }
                if (Frame - start == frames)
                {
                    stoppedBy = "frames";
                    break;
                }
                if (cancellationToken.IsCancellationRequested)
                {
                    stoppedBy = "cancelled";
                    break;
                }

                Tick(input, hold, pointer);
                if (_host.IsExitRequested)
                {
                    stoppedBy = "exit";
                    Ended = true;
                    break;
                }
            }
        }
        finally
        {
            // Includes a frame that threw, so replaying the recording reaches the same crash.
            RecordAdvance(start, hasInput, hold, request.Pointer);
        }

        int advanced = Frame - start;
        if (request.UntilChoice && stoppedBy == "frames")
        {
            throw new SessionException(
                "choice_not_reached",
                $"No choice appeared within {advanced} frames.",
                "The frames were still advanced. Raise --frames, or inspect the game to see what it is waiting for.");
        }

        return Respond(writer =>
        {
            WriteTime(writer);
            writer.WriteNumber("framesAdvanced", advanced);
            writer.WriteString("stoppedBy", stoppedBy);
            WriteChoices(writer);
        });
    }

    private void Tick(ISessionInput? input, string[] hold, Vector2? pointer)
    {
        if (_replay is not null && Frame < _replay.Frames)
        {
            (hold, pointer) = ReplayInput();
            if (hold.Length > 0 || pointer is not null)
            {
                ValidateInput(input, hold);
            }
        }

        input?.NextFrame(hold, pointer);
        try
        {
            _host.Tick(_configuration.FixedDeltaTimeSeconds);
        }
        catch (Exception exception)
        {
            _fault = new SessionException(
                "game_exception",
                $"The game threw during frame {Frame}: {exception.Message}",
                "The game cannot advance further. Inspect it, then stop it.",
                exception);
            throw _fault;
        }
    }

    private SessionRecordingEvent? NextReplayEvent()
    {
        while (_replay is not null && _replayIndex < _replay.Events.Count)
        {
            SessionRecordingEvent next = _replay.Events[_replayIndex];
            if (next.Choose is not null || next.Frame + next.Frames > Frame)
            {
                return next;
            }
            _replayIndex++;
        }
        return null;
    }

    private (string[] Hold, Vector2? Pointer) ReplayInput() =>
        NextReplayEvent() is { Choose: null } next && next.Frame <= Frame
            ? (next.Hold ?? [], ReadPointer(next.Pointer))
            : ([], null);

    private void ReplayChoices(ISessionChoices? choices)
    {
        while (NextReplayEvent() is { Choose: { } id } next && next.Frame <= Frame)
        {
            IReadOnlyList<SessionChoice> current = choices?.Current ?? [];
            int index = FindChoice(current, id);
            if (index < 0)
            {
                _fault = new SessionException(
                    "replay_diverged",
                    $"The recording chooses '{id}' at frame {Frame}, but the game offers {Describe(current)}.",
                    "The game changed since the recording, or it uses randomness or time the engine does not control.");
                throw _fault;
            }
            _replayIndex++;
            MakeChoice(choices!, index, id);
        }
    }

    private byte[] Choose(SessionRequest request)
    {
        RequireLiveInput();
        ISessionChoices choices = _host.Services.GetService<ISessionChoices>() ?? throw NoChoiceProvider();
        IReadOnlyList<SessionChoice> current = choices.Current;
        if (current.Count == 0)
        {
            throw new SessionException(
                "no_choices", "The game is not offering any choices.", "Run 'aibou advance --until-choice' first.");
        }

        int index = request.Id is not null ? FindChoice(current, request.Id) : (request.Number ?? 0) - 1;
        if ((uint)index >= (uint)current.Count)
        {
            string wanted = request.Id is not null ? $"'{request.Id}'" : $"number {request.Number}";
            throw new SessionException("invalid_choice", $"There is no choice {wanted}. The game offers {Describe(current)}.");
        }

        SessionChoice chosen = current[index];
        try
        {
            MakeChoice(choices, index, chosen.Id);
        }
        finally
        {
            if (_record is not null)
            {
                _record.Events.Add(new SessionRecordingEvent { Frame = Frame, Choose = chosen.Id });
                _record.Save(_recordPath!);
            }
        }

        return Respond(writer =>
        {
            WriteTime(writer);
            writer.WriteStartObject("chosen");
            writer.WriteString("id", chosen.Id);
            writer.WriteString("text", chosen.Text);
            writer.WriteEndObject();
            WriteChoices(writer);
        });
    }

    private void MakeChoice(ISessionChoices choices, int index, string id)
    {
        try
        {
            choices.Choose(index);
        }
        catch (Exception exception)
        {
            _fault = new SessionException(
                "game_exception",
                $"The game threw while choosing '{id}': {exception.Message}",
                "The game cannot advance further. Inspect it, then stop it.",
                exception);
            throw _fault;
        }
    }

    private byte[] Capture(SessionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Path))
        {
            throw new SessionException("invalid_path", "Capture needs an output path.");
        }

        ISessionFrameCapture capture = _host.Services.GetService<ISessionFrameCapture>()
            ?? throw new SessionException("capture_unsupported", "The game has no renderer to capture.");
        if (Frame == 0)
        {
            throw new SessionException(
                "no_frame", "Nothing has been rendered yet.", "Run 'aibou advance --frames 1' first.");
        }

        string path = Path.GetFullPath(request.Path);
        using var png = new MemoryStream();
        SessionFrameInfo info = capture.WritePng(png);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, png.ToArray());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new SessionException("write_failed", $"Could not write '{path}': {exception.Message}");
        }

        return Respond(writer =>
        {
            WriteTime(writer);
            writer.WriteString("path", path);
            writer.WriteNumber("width", info.Width);
            writer.WriteNumber("height", info.Height);
            writer.WriteNumber("droppedDraws", info.DroppedDraws);
        });
    }

    private void RequireLiveInput()
    {
        if (Replaying)
        {
            throw new SessionException(
                "replay_active",
                $"The replay controls input until frame {_replay!.Frames}; the game is at frame {Frame}.",
                $"Run 'aibou advance --frames {Math.Max(1, _replay.Frames - Frame)}' to finish it, then take over.");
        }
    }

    private static void ValidateInput(ISessionInput? input, string[] hold)
    {
        if (input is null)
        {
            throw new SessionException("input_unsupported", "The game's platform does not accept session input.");
        }
        foreach (string name in hold)
        {
            if (!input.IsSupported(name))
            {
                throw new SessionException(
                    "unknown_input",
                    $"Unknown input '{name}'.",
                    "Use KeyCode names such as Space, Enter, A or Left, or MouseLeft, MouseRight or MouseMiddle.");
            }
        }
    }

    private static Vector2? ReadPointer(float[]? pointer) => pointer switch
    {
        null => null,
        [var x, var y] when float.IsFinite(x) && float.IsFinite(y) => new Vector2(x, y),
        _ => throw new SessionException("invalid_pointer", "A pointer position is two finite numbers: x,y.")
    };

    private static SessionException NoChoiceProvider() => new(
        "choices_unsupported",
        "This game does not expose its choices.",
        "Register an ISessionChoices with the host builder.");

    private static int FindChoice(IReadOnlyList<SessionChoice> choices, string id)
    {
        for (int i = 0; i < choices.Count; i++)
        {
            if (string.Equals(choices[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private static string Describe(IReadOnlyList<SessionChoice> choices) => choices.Count == 0
        ? "no choices"
        : string.Join(", ", choices.Select(static (choice, index) => $"{index + 1} '{choice.Id}'"));

    private void RecordAdvance(int start, bool hasInput, string[] hold, float[]? pointer)
    {
        if (_record is null || Frame == start)
        {
            return;
        }

        _record.Frames = Frame;
        if (hasInput)
        {
            _record.Events.Add(new SessionRecordingEvent
            {
                Frame = start,
                Frames = Frame - start,
                Hold = hold.Length > 0 ? hold : null,
                Pointer = pointer
            });
        }
        _record.Save(_recordPath!);
    }

    private void WriteStatus(Utf8JsonWriter writer)
    {
        writer.WriteString("name", _configuration.Name);
        writer.WriteNumber("processId", Environment.ProcessId);
        WriteTime(writer);
        writer.WriteNumber("fixedDeltaTimeSeconds", _configuration.FixedDeltaTimeSeconds);
        writer.WriteNumber("seed", _host.Services.GetRequiredService<SimulationRandom>().Seed);
        if (_recordPath is not null)
        {
            writer.WriteString("recording", _recordPath);
        }
        if (_replay is not null)
        {
            writer.WriteStartObject("replay");
            writer.WriteNumber("frames", _replay.Frames);
            writer.WriteBoolean("finished", !Replaying);
            writer.WriteEndObject();
        }
        if (_fault is not null)
        {
            writer.WriteString("fault", _fault.Message);
        }
        WriteChoices(writer);
    }

    private void WriteTime(Utf8JsonWriter writer)
    {
        writer.WriteNumber("frame", _host.FrameCount);
        writer.WriteNumber("timeSeconds", _host.Services.GetRequiredService<SimulationClock>().TotalTime);
    }

    private void WriteChoices(Utf8JsonWriter writer)
    {
        if (_host.Services.GetService<ISessionChoices>() is not { } provider)
        {
            return;
        }

        writer.WriteStartArray("choices");
        IReadOnlyList<SessionChoice> choices = provider.Current;
        for (int i = 0; i < choices.Count; i++)
        {
            writer.WriteStartObject();
            writer.WriteNumber("number", i + 1);
            writer.WriteString("id", choices[i].Id);
            writer.WriteString("text", choices[i].Text);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private byte[] Fail(SessionException error) =>
        Write(writer => SessionErrorWriter.Write(writer, error, _host.FrameCount));

    private static byte[] Respond(Action<Utf8JsonWriter> body) => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteBoolean("ok", true);
        body(writer);
        writer.WriteEndObject();
    });

    private static byte[] Write(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            body(writer);
        }
        return buffer.WrittenSpan.ToArray();
    }
}
