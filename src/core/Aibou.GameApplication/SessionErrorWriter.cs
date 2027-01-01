using System.Diagnostics;
using System.Text.Json;

namespace Aibou.GameApplication;

internal static class SessionErrorWriter
{
    private const int MaxStackFrames = 32;

    public static void Write(Utf8JsonWriter writer, SessionException error, ulong frame)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("ok", false);
        writer.WriteStartObject("error");
        writer.WriteString("code", error.Code);
        writer.WriteString("message", error.Message);
        if (error.Hint is not null)
        {
            writer.WriteString("hint", error.Hint);
        }
        writer.WriteNumber("frame", frame);
        if (error.InnerException is { } exception)
        {
            WriteException(writer, exception);
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WriteException(Utf8JsonWriter writer, Exception exception)
    {
        // The innermost exception is where the fault happened; wrappers say what the engine was doing at the time.
        Exception root = exception.GetBaseException();
        var stack = new List<(string Method, string? File, int Line)>();
        foreach (StackFrame frame in new StackTrace(root, fNeedFileInfo: true).GetFrames().Take(MaxStackFrames))
        {
            DiagnosticMethodInfo? method = DiagnosticMethodInfo.Create(frame);
            stack.Add((
                method is null ? "(unknown)" : $"{method.DeclaringTypeName}.{method.Name}",
                frame.GetFileName(),
                frame.GetFileLineNumber()));
        }

        writer.WriteStartObject("exception");
        writer.WriteString("type", root.GetType().FullName);
        writer.WriteString("message", root.Message);
        string? asset = null;
        writer.WriteStartArray("context");
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            asset = (current as FileNotFoundException)?.FileName ?? asset;
            if (!ReferenceEquals(current, root))
            {
                writer.WriteStringValue($"{current.GetType().FullName}: {current.Message}");
            }
        }
        writer.WriteEndArray();
        if (asset is not null)
        {
            writer.WriteString("asset", asset);
        }

        int source = stack.FindIndex(static frame => frame.File is not null);
        if (source >= 0)
        {
            writer.WriteString("file", stack[source].File);
            writer.WriteNumber("line", stack[source].Line);
        }

        writer.WriteStartArray("stack");
        foreach ((string method, string? file, int line) in stack)
        {
            writer.WriteStartObject();
            writer.WriteString("method", method);
            if (file is not null)
            {
                writer.WriteString("file", file);
                writer.WriteNumber("line", line);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
