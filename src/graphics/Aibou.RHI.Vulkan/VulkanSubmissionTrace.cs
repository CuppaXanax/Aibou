using System.Buffers.Text;
using System.Text;

namespace Aibou.RHI.Vulkan;

/// <summary>Opt-in, write-through breadcrumbs for hangs where the process cannot flush on exit.</summary>
internal sealed class VulkanSubmissionTrace : IDisposable
{
    internal const string DirectoryVariable = "AIBOU_VULKAN_TRACE_DIRECTORY";
    internal const ulong FrameWaitNanoseconds = 5_000_000_000;
    // Software Vulkan can JIT the first draw on the queue worker after submission.
    internal const ulong SoftwareFrameWaitNanoseconds = 120_000_000_000;
    private const int VkTimeout = 2;
    private const int LineCapacity = 1024;
    private const int LabelLimit = 200;
    private readonly object _sync = new();
    private readonly FileStream _stream;
    private bool _failed;

    internal VulkanSubmissionTrace(string directory)
    {
        Directory.CreateDirectory(directory);
        string name = $"vulkan-{Environment.ProcessId}-{Guid.NewGuid():N}.log";
        _stream = new FileStream(Path.Combine(directory, name), FileMode.CreateNew,
            FileAccess.Write, FileShare.Read, bufferSize: 1, FileOptions.WriteThrough);
    }

    internal void Write(ulong frame, int slot, string operation, long queue = 0, ulong fence = 0,
        ulong wait = 0, ulong signal = 0, int result = 0, string? detail = null)
    {
        Span<byte> line = stackalloc byte[LineCapacity];
        ReadOnlySpan<char> label = detail.AsSpan();
        if (label.Length > LabelLimit)
        {
            label = label[..LabelLimit];
        }
        // The generic interpolated UTF-8 handler boxes every value before tiered optimization.
        if (!Utf8Formatter.TryFormat(DateTime.UtcNow, line, out int written, 'O') ||
            !Append(line, ref written, " frame="u8) ||
            !Utf8Formatter.TryFormat(frame, line[written..], out int count) ||
            !Append(line, ref written, " slot="u8, count) ||
            !Utf8Formatter.TryFormat(slot, line[written..], out count) ||
            !Append(line, ref written, " "u8, count) ||
            !Encoding.UTF8.TryGetBytes(operation, line[written..], out count) ||
            !Append(line, ref written, " queue="u8, count) ||
            !Utf8Formatter.TryFormat(queue, line[written..], out count, 'x') ||
            !Append(line, ref written, " fence="u8, count) ||
            !Utf8Formatter.TryFormat(fence, line[written..], out count, 'x') ||
            !Append(line, ref written, " wait="u8, count) ||
            !Utf8Formatter.TryFormat(wait, line[written..], out count, 'x') ||
            !Append(line, ref written, " signal="u8, count) ||
            !Utf8Formatter.TryFormat(signal, line[written..], out count, 'x') ||
            !Append(line, ref written, " result="u8, count) ||
            !Utf8Formatter.TryFormat(result, line[written..], out count) ||
            !Append(line, ref written, " "u8, count) ||
            !Encoding.UTF8.TryGetBytes(label, line[written..], out count) ||
            !Append(line, ref written, "\n"u8, count))
        {
            return;
        }
        lock (_sync)
        {
            if (_failed)
            {
                return;
            }
            try
            {
                _stream.Write(line[..written]);
            }
            catch (IOException)
            {
                // Logging must not turn an accepted queue submission into a failed submission.
                _failed = true;
            }
        }
    }

    private static bool Append(Span<byte> line, ref int written, ReadOnlySpan<byte> text, int preceding = 0)
    {
        written += preceding;
        if (!text.TryCopyTo(line[written..]))
        {
            return false;
        }
        written += text.Length;
        return true;
    }

    internal void WriteValidation(ulong frame, int slot, uint severity, string message)
    {
        lock (_sync)
        {
            for (int offset = 0; offset < message.Length; offset += LabelLimit)
            {
                int count = Math.Min(LabelLimit, message.Length - offset);
                Write(frame, slot, offset == 0 ? "validation" : "validation-cont",
                    result: (int)severity, detail: message.Substring(offset, count));
            }
        }
    }

    internal void FinishFrameWait(ulong frame, int slot, ulong fence, int result)
    {
        Write(frame, slot, "frame-wait-return", fence: fence, result: result);
        if (result == VkTimeout)
        {
            throw new TimeoutException($"Vulkan frame {frame} timed out waiting for slot {slot}, fence 0x{fence:x}.");
        }
    }

    public void Dispose() => _stream.Dispose();
}
