using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Platform.Linux;

internal sealed unsafe class Sdl3Native : IDisposable
{
    internal const uint InitVideo = 0x00000020;
    internal const uint InitGamepad = 0x00002000;

    internal readonly delegate* unmanaged[Cdecl]<uint, byte> InitSubSystem;
    internal readonly delegate* unmanaged[Cdecl]<uint, void> QuitSubSystem;
    internal readonly delegate* unmanaged[Cdecl]<byte*> GetError;
    internal readonly delegate* unmanaged[Cdecl]<byte*, int, int, ulong, nint> CreateWindow;
    internal readonly delegate* unmanaged[Cdecl]<nint, void> DestroyWindow;
    internal readonly delegate* unmanaged[Cdecl]<nint, uint> GetWindowId;
    internal readonly delegate* unmanaged[Cdecl]<nint, ulong> GetWindowFlags;
    internal readonly delegate* unmanaged[Cdecl]<nint, int*, int*, void> GetWindowSize;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte, byte> SetWindowResizable;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte, byte> SetWindowRelativeMouseMode;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte, void> SetWindowMouseGrab;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte> StartTextInput;
    internal readonly delegate* unmanaged[Cdecl]<nint, void> StopTextInput;
    internal readonly delegate* unmanaged[Cdecl]<nint, Rect*, int, byte> SetTextInputArea;
    internal readonly delegate* unmanaged[Cdecl]<byte> HideCursor;
    internal readonly delegate* unmanaged[Cdecl]<byte> ShowCursor;
    internal readonly delegate* unmanaged[Cdecl]<Event*, byte> PollEvent;
    internal readonly delegate* unmanaged[Cdecl]<float*, float*, uint> GetMouseState;
    internal readonly delegate* unmanaged[Cdecl]<float*, float*, uint> GetRelativeMouseState;
    internal readonly delegate* unmanaged[Cdecl]<int*, int*> GetGamepads;
    internal readonly delegate* unmanaged[Cdecl]<int, nint> OpenGamepad;
    internal readonly delegate* unmanaged[Cdecl]<nint, void> CloseGamepad;
    internal readonly delegate* unmanaged[Cdecl]<nint, int, short> GetGamepadAxis;
    internal readonly delegate* unmanaged[Cdecl]<nint, int, byte> GetGamepadButton;
    internal readonly delegate* unmanaged[Cdecl]<nint, ushort, ushort, uint, byte> RumbleGamepad;
    internal readonly delegate* unmanaged[Cdecl]<void*, void> Free;
    internal readonly delegate* unmanaged[Cdecl]<byte*> GetClipboardText;
    internal readonly delegate* unmanaged[Cdecl]<byte*, byte> SetClipboardText;
    internal readonly delegate* unmanaged[Cdecl]<nint, nint, nint, nint*, byte> VulkanCreateSurface;
    internal readonly delegate* unmanaged[Cdecl]<uint*, byte**> VulkanGetInstanceExtensions;

    private nint _handle;

    private Sdl3Native(nint handle)
    {
        _handle = handle;
        InitSubSystem = (delegate* unmanaged[Cdecl]<uint, byte>)NativeLibrary.GetExport(handle, "SDL_InitSubSystem");
        QuitSubSystem = (delegate* unmanaged[Cdecl]<uint, void>)NativeLibrary.GetExport(handle, "SDL_QuitSubSystem");
        GetError = (delegate* unmanaged[Cdecl]<byte*>)NativeLibrary.GetExport(handle, "SDL_GetError");
        CreateWindow = (delegate* unmanaged[Cdecl]<byte*, int, int, ulong, nint>)NativeLibrary.GetExport(handle, "SDL_CreateWindow");
        DestroyWindow = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(handle, "SDL_DestroyWindow");
        GetWindowId = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(handle, "SDL_GetWindowID");
        GetWindowFlags = (delegate* unmanaged[Cdecl]<nint, ulong>)NativeLibrary.GetExport(handle, "SDL_GetWindowFlags");
        GetWindowSize = (delegate* unmanaged[Cdecl]<nint, int*, int*, void>)NativeLibrary.GetExport(handle, "SDL_GetWindowSize");
        SetWindowResizable = (delegate* unmanaged[Cdecl]<nint, byte, byte>)NativeLibrary.GetExport(handle, "SDL_SetWindowResizable");
        SetWindowRelativeMouseMode = (delegate* unmanaged[Cdecl]<nint, byte, byte>)NativeLibrary.GetExport(handle, "SDL_SetWindowRelativeMouseMode");
        SetWindowMouseGrab = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(handle, "SDL_SetWindowMouseGrab");
        StartTextInput = (delegate* unmanaged[Cdecl]<nint, byte>)NativeLibrary.GetExport(handle, "SDL_StartTextInput");
        StopTextInput = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(handle, "SDL_StopTextInput");
        SetTextInputArea = NativeLibrary.TryGetExport(handle, "SDL_SetTextInputArea", out nint setTextInputArea)
            ? (delegate* unmanaged[Cdecl]<nint, Rect*, int, byte>)setTextInputArea
            : null;
        HideCursor = (delegate* unmanaged[Cdecl]<byte>)NativeLibrary.GetExport(handle, "SDL_HideCursor");
        ShowCursor = (delegate* unmanaged[Cdecl]<byte>)NativeLibrary.GetExport(handle, "SDL_ShowCursor");
        PollEvent = (delegate* unmanaged[Cdecl]<Event*, byte>)NativeLibrary.GetExport(handle, "SDL_PollEvent");
        GetMouseState = (delegate* unmanaged[Cdecl]<float*, float*, uint>)NativeLibrary.GetExport(handle, "SDL_GetMouseState");
        GetRelativeMouseState = (delegate* unmanaged[Cdecl]<float*, float*, uint>)NativeLibrary.GetExport(handle, "SDL_GetRelativeMouseState");
        GetGamepads = (delegate* unmanaged[Cdecl]<int*, int*>)NativeLibrary.GetExport(handle, "SDL_GetGamepads");
        OpenGamepad = (delegate* unmanaged[Cdecl]<int, nint>)NativeLibrary.GetExport(handle, "SDL_OpenGamepad");
        CloseGamepad = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(handle, "SDL_CloseGamepad");
        GetGamepadAxis = (delegate* unmanaged[Cdecl]<nint, int, short>)NativeLibrary.GetExport(handle, "SDL_GetGamepadAxis");
        GetGamepadButton = (delegate* unmanaged[Cdecl]<nint, int, byte>)NativeLibrary.GetExport(handle, "SDL_GetGamepadButton");
        RumbleGamepad = (delegate* unmanaged[Cdecl]<nint, ushort, ushort, uint, byte>)NativeLibrary.GetExport(handle, "SDL_RumbleGamepad");
        Free = (delegate* unmanaged[Cdecl]<void*, void>)NativeLibrary.GetExport(handle, "SDL_free");
        GetClipboardText = NativeLibrary.TryGetExport(handle, "SDL_GetClipboardText", out nint getClipboardText)
            ? (delegate* unmanaged[Cdecl]<byte*>)getClipboardText
            : null;
        SetClipboardText = NativeLibrary.TryGetExport(handle, "SDL_SetClipboardText", out nint setClipboardText)
            ? (delegate* unmanaged[Cdecl]<byte*, byte>)setClipboardText
            : null;
        VulkanCreateSurface = NativeLibrary.TryGetExport(handle, "SDL_Vulkan_CreateSurface", out nint vulkanCreateSurface)
            ? (delegate* unmanaged[Cdecl]<nint, nint, nint, nint*, byte>)vulkanCreateSurface
            : null;
        VulkanGetInstanceExtensions = NativeLibrary.TryGetExport(handle, "SDL_Vulkan_GetInstanceExtensions", out nint vulkanGetInstanceExtensions)
            ? (delegate* unmanaged[Cdecl]<uint*, byte**>)vulkanGetInstanceExtensions
            : null;
    }

    internal static Sdl3Native? TryLoad()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        nint handle = nint.Zero;
        try
        {
            handle = NativeLibrary.Load("libSDL3.so.0");
            return new Sdl3Native(handle);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            if (handle != nint.Zero)
            {
                NativeLibrary.Free(handle);
            }
            return null;
        }
    }

    public void Dispose()
    {
        if (_handle != nint.Zero)
        {
            NativeLibrary.Free(_handle);
            _handle = nint.Zero;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct Event
    {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(8)] internal ulong Timestamp;
        [FieldOffset(16)] internal uint WindowId;
        [FieldOffset(16)] internal int DeviceId;
        [FieldOffset(20)] internal uint Which;
        [FieldOffset(20)] internal int Data1;
        [FieldOffset(24)] internal int Data2;
        [FieldOffset(24)] internal int Scancode;
        [FieldOffset(24)] internal byte Button;
        [FieldOffset(24)] internal float WheelX;
        [FieldOffset(28)] internal float WheelY;
        [FieldOffset(32)] internal int WheelDirection;
        [FieldOffset(28)] internal float X;
        [FieldOffset(32)] internal float Y;
        [FieldOffset(36)] internal float Xrel;
        [FieldOffset(40)] internal float Yrel;
        [FieldOffset(28)] internal int Keycode;
        [FieldOffset(32)] internal ushort Modifiers;
        [FieldOffset(34)] internal ushort Raw;
        [FieldOffset(36)] internal byte Down;
        [FieldOffset(37)] internal byte Repeat;
        [FieldOffset(24)] internal nint Text;
        [FieldOffset(32)] internal int TextStart;
        [FieldOffset(36)] internal int TextLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        internal int X;
        internal int Y;
        internal int Width;
        internal int Height;
    }
}
