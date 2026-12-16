using System.Text.Json;
using Aibou.Core.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PerfettoTraceRecorderTests
{
    [Fact]
    public void Recorder_WritesCpuGpuAndCounterChromeTraceEvents()
    {
        var recorder = new PerfettoTraceRecorder(4);
        recorder.BeginFrame(100);
        recorder.RecordCpuSpan("Geometry", 1, 2);
        recorder.RecordGpuSpan("Geometry", 1.5, 3);
        recorder.RecordCounter("UploadMB", 2.5);

        string path = Path.Combine(Environment.CurrentDirectory, $"perfetto-test-{Guid.NewGuid():N}.json");
        try
        {
            recorder.WriteJson(path);
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement events = document.RootElement.GetProperty("traceEvents");
            Assert.Equal(3, events.GetArrayLength());
            Assert.Equal("X", events[0].GetProperty("ph").GetString());
            Assert.Equal(1, events[0].GetProperty("tid").GetInt32());
            Assert.Equal(101000, events[0].GetProperty("ts").GetDouble());
            Assert.Equal(2000, events[0].GetProperty("dur").GetDouble());
            Assert.Equal(2, events[1].GetProperty("tid").GetInt32());
            Assert.Equal("C", events[2].GetProperty("ph").GetString());
            Assert.Equal(2.5, events[2].GetProperty("args").GetProperty("UploadMB").GetDouble());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void Recorder_RecordsWithoutAllocatingAfterWarmup()
    {
        var recorder = new PerfettoTraceRecorder(8);
        recorder.BeginFrame(0);
        recorder.RecordCpuSpan("Main", 0, 1);
        recorder.RecordGpuSpan("Main", 0, 1);
        recorder.RecordCounter("DrawCalls", 5);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            recorder.BeginFrame(i * 16.0);
            recorder.RecordCpuSpan("Main", 0, 1);
            recorder.RecordGpuSpan("Main", 0.5, 2);
            recorder.RecordCounter("DrawCalls", i);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Recorder_WhenFull_RetainsNewestEventsInOrder()
    {
        var recorder = new PerfettoTraceRecorder(2);
        recorder.BeginFrame(1);
        recorder.RecordCpuSpan("Old", 0, 1);
        recorder.RecordCounter("First", 1);
        recorder.RecordCounter("Newest", 2);

        string path = Path.Combine(Environment.CurrentDirectory, $"perfetto-test-{Guid.NewGuid():N}.json");
        try
        {
            recorder.WriteJson(path);
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement events = document.RootElement.GetProperty("traceEvents");
            Assert.Equal(2, events.GetArrayLength());
            Assert.Equal("First", events[0].GetProperty("name").GetString());
            Assert.Equal("Newest", events[1].GetProperty("name").GetString());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
