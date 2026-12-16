using System.Text.Json;

namespace Aibou.Core.Diagnostics;

/// <summary>Records bounded, allocation-free frame events for Chrome Trace and Perfetto.</summary>
public sealed class PerfettoTraceRecorder
{
    private readonly TraceEvent[] _events;
    private int _next;
    private int _count;
    private double _frameStartUs;

    /// <summary>Creates a trace recorder with a preallocated event ring.</summary>
    /// <param name="capacity">Maximum number of retained events.</param>
    public PerfettoTraceRecorder(int capacity = 8192)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _events = new TraceEvent[capacity];
    }

    /// <summary>Sets the start time of the next frame in milliseconds on the trace timeline.</summary>
    /// <param name="startMs">Absolute frame start on the trace timeline.</param>
    public void BeginFrame(double startMs) => _frameStartUs = startMs * 1000.0;

    /// <summary>Records a CPU span relative to the frame start.</summary>
    public void RecordCpuSpan(string name, double startMs, double durationMs) =>
        Record(new TraceEvent(name, 'X', 1, _frameStartUs + startMs * 1000.0, durationMs * 1000.0));

    /// <summary>Records a GPU span relative to the frame start.</summary>
    public void RecordGpuSpan(string name, double startMs, double durationMs) =>
        Record(new TraceEvent(name, 'X', 2, _frameStartUs + startMs * 1000.0, durationMs * 1000.0));

    /// <summary>Records a sample of a named counter at a time relative to the frame start.</summary>
    public void RecordCounter(string name, double value, double startMs = 0) =>
        Record(new TraceEvent(name, 'C', 1, _frameStartUs + startMs * 1000.0, value));

    /// <summary>Writes the retained events in chronological order as a Chrome Trace JSON file.</summary>
    /// <param name="path">Destination path.</param>
    public void WriteJson(string path)
    {
        using FileStream stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteStartArray("traceEvents");
        int first = (_next - _count + _events.Length) % _events.Length;
        for (int i = 0; i < _count; i++)
        {
            ref readonly TraceEvent traceEvent = ref _events[(first + i) % _events.Length];
            writer.WriteStartObject();
            writer.WriteString("name", traceEvent.Name);
            writer.WriteString("ph", traceEvent.Phase == 'X' ? "X" : "C");
            writer.WriteNumber("pid", 1);
            writer.WriteNumber("tid", traceEvent.Thread);
            writer.WriteNumber("ts", traceEvent.TimestampUs);
            if (traceEvent.Phase == 'X')
            {
                writer.WriteNumber("dur", traceEvent.Value);
            }
            else
            {
                writer.WriteStartObject("args");
                writer.WriteNumber(traceEvent.Name, traceEvent.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteString("displayTimeUnit", "ms");
        writer.WriteEndObject();
    }

    private void Record(in TraceEvent traceEvent)
    {
        _events[_next] = traceEvent;
        _next = (_next + 1) % _events.Length;
        if (_count < _events.Length)
        {
            _count++;
        }
    }

    private readonly struct TraceEvent(string name, char phase, int thread, double timestampUs, double value)
    {
        public readonly string Name = name;
        public readonly char Phase = phase;
        public readonly int Thread = thread;
        public readonly double TimestampUs = timestampUs;
        public readonly double Value = value;
    }
}
