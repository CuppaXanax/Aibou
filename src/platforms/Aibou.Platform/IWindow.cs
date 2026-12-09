namespace Aibou.Platform;

/// <summary>
/// Represents a native OS presentation window capable of pumping platform events and reporting resize changes.
/// </summary>
public interface IWindow : IDisposable
{
    nint NativeHandle { get; }
    uint Width { get; }
    uint Height { get; }
    float DpiScale { get; }
    bool IsClosing { get; }

    bool PumpEvents();
    bool TryConsumeResize(out uint width, out uint height);
}
