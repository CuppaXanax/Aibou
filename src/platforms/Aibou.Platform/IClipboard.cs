namespace Aibou.Platform;

/// <summary>Provides asynchronous text clipboard access.</summary>
public interface IClipboard
{
    /// <summary>Reads clipboard text, or returns <see langword="null"/> when it is unavailable or access is denied.</summary>
    ValueTask<string?> ReadTextAsync();

    /// <summary>Writes clipboard text and returns <see langword="false"/> when it is unavailable or access is denied.</summary>
    ValueTask<bool> WriteTextAsync(string text);
}
