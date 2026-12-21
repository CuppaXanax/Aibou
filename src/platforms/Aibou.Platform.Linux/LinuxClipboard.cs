using System.Runtime.InteropServices;
using System.Text;

namespace Aibou.Platform.Linux;

internal sealed unsafe class LinuxClipboard(Sdl3Native? sdl) : IClipboard
{
    public ValueTask<string?> ReadTextAsync()
    {
        if (sdl is null || sdl.GetClipboardText == null)
        {
            return ValueTask.FromResult<string?>(null);
        }

        byte* text = sdl.GetClipboardText();
        if (text == null)
        {
            return ValueTask.FromResult<string?>(null);
        }

        try
        {
            return ValueTask.FromResult(Marshal.PtrToStringUTF8((nint)text));
        }
        finally
        {
            sdl.Free(text);
        }
    }

    public ValueTask<bool> WriteTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (sdl is null || sdl.SetClipboardText == null)
        {
            return ValueTask.FromResult(false);
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(text + '\0');
        fixed (byte* bytes = utf8)
        {
            return ValueTask.FromResult(sdl.SetClipboardText(bytes) != 0);
        }
    }
}
