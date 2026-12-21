using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

internal sealed unsafe class WindowsClipboard : IClipboard
{
    private const uint ClipboardUnicodeText = 13;
    private const uint GlobalMoveable = 0x0002;
    private const uint GlobalZeroInit = 0x0040;
    private readonly nint _ownerWindow;

    internal WindowsClipboard(nint ownerWindow) => _ownerWindow = ownerWindow;

    public ValueTask<string?> ReadTextAsync()
    {
        if (!OpenClipboard(_ownerWindow))
        {
            return ValueTask.FromResult<string?>(null);
        }

        try
        {
            nint data = GetClipboardData(ClipboardUnicodeText);
            if (data == nint.Zero)
            {
                return ValueTask.FromResult<string?>(null);
            }

            nint text = GlobalLock(data);
            if (text == nint.Zero)
            {
                return ValueTask.FromResult<string?>(null);
            }

            try
            {
                return ValueTask.FromResult(Marshal.PtrToStringUni(text));
            }
            finally
            {
                GlobalUnlock(data);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public ValueTask<bool> WriteTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_ownerWindow == nint.Zero)
        {
            return ValueTask.FromResult(false);
        }

        nuint allocationSize = checked((nuint)(text.Length + 1) * sizeof(char));
        nint data = GlobalAlloc(GlobalMoveable | GlobalZeroInit, allocationSize);
        if (data == nint.Zero)
        {
            return ValueTask.FromResult(false);
        }

        try
        {
            nint destination = GlobalLock(data);
            if (destination == nint.Zero)
            {
                return ValueTask.FromResult(false);
            }

            try
            {
                fixed (char* source = text)
                {
                    Buffer.MemoryCopy(source, (void*)destination, (long)allocationSize, (long)text.Length * sizeof(char));
                }
            }
            finally
            {
                GlobalUnlock(data);
            }

            if (!OpenClipboard(_ownerWindow))
            {
                return ValueTask.FromResult(false);
            }

            try
            {
                if (!EmptyClipboard() || SetClipboardData(ClipboardUnicodeText, data) == nint.Zero)
                {
                    return ValueTask.FromResult(false);
                }

                data = nint.Zero;
                return ValueTask.FromResult(true);
            }
            finally
            {
                CloseClipboard();
            }
        }
        finally
        {
            if (data != nint.Zero)
            {
                GlobalFree(data);
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint owner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetClipboardData(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetClipboardData(uint format, nint memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalFree(nint memory);
}
