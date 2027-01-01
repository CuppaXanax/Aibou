using System.Text.Json;

namespace Aibou.GameApplication;

/// <summary>Everything outside the game that influenced a session: its seed, step, held inputs and choices.</summary>
internal sealed class SessionRecording
{
    public const int CurrentVersion = 1;

    public int Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Seed { get; set; }
    public double FixedDeltaTimeSeconds { get; set; }
    public int Frames { get; set; }
    public List<SessionRecordingEvent> Events { get; set; } = [];

    public static SessionRecording Load(string path)
    {
        SessionRecording recording;
        try
        {
            recording = JsonSerializer.Deserialize(File.ReadAllText(path), SessionJsonContext.Default.SessionRecording)
                ?? throw new InvalidDataException($"'{path}' contains null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"'{path}' is not a session recording: line {exception.LineNumber + 1}, {exception.Path}: {exception.Message}",
                exception);
        }

        if (recording.Version != CurrentVersion)
        {
            throw new InvalidDataException(
                $"'{path}' uses recording version {recording.Version}; this engine reads version {CurrentVersion}.");
        }

        long previous = 0;
        foreach (SessionRecordingEvent item in recording.Events)
        {
            bool choice = item.Choose is not null;
            long end = (long)item.Frame + (choice ? 0 : item.Frames ?? 0);
            if (item.Frame < previous || end > recording.Frames || (!choice && item.Frames is not > 0)
                || item.Pointer is { Length: not 2 })
            {
                throw new InvalidDataException($"'{path}' has an invalid or out-of-order event at frame {item.Frame}.");
            }
            previous = end;
        }

        return recording;
    }

    public void Save(string path)
    {
        // Replace rather than truncate, so a crash while saving cannot destroy the recording.
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, SessionJsonContext.Default.SessionRecording));
        File.Move(temporary, path, overwrite: true);
    }
}
