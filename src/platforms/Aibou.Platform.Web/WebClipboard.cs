using System.Runtime.InteropServices.JavaScript;

namespace Aibou.Platform.Web;

internal sealed class WebClipboard : IClipboard
{
    public async ValueTask<string?> ReadTextAsync()
    {
        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        try
        {
            return await WebPlatformInterop.ReadClipboardTextAsync();
        }
        catch (Exception exception) when (IsBrowserAccessFailure(exception))
        {
            return null;
        }
    }

    public async ValueTask<bool> WriteTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsBrowser())
        {
            return false;
        }

        try
        {
            await WebPlatformInterop.WriteClipboardTextAsync(text);
            return true;
        }
        catch (Exception exception) when (IsBrowserAccessFailure(exception))
        {
            return false;
        }
    }

    private static bool IsBrowserAccessFailure(Exception exception) =>
        exception is JSException or InvalidOperationException or PlatformNotSupportedException;
}
