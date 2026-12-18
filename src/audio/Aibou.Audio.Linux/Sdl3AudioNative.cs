using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Audio.Linux;

internal sealed unsafe class Sdl3AudioNative : IDisposable
{
    internal const uint InitAudio = 0x00000010;
    internal const uint DefaultPlaybackDevice = 0xFFFFFFFF;
    internal const uint AudioS16LittleEndian = 0x8010;

    internal readonly delegate* unmanaged[Cdecl]<uint, byte> InitSubSystem;
    internal readonly delegate* unmanaged[Cdecl]<uint, void> QuitSubSystem;
    internal readonly delegate* unmanaged[Cdecl]<uint, AudioSpec*, delegate* unmanaged[Cdecl]<nint, nint, int, int, void>, nint, nint> OpenAudioDeviceStream;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte> ResumeAudioStreamDevice;
    internal readonly delegate* unmanaged[Cdecl]<nint, byte> PauseAudioStreamDevice;
    internal readonly delegate* unmanaged[Cdecl]<nint, void> DestroyAudioStream;
    internal readonly delegate* unmanaged[Cdecl]<nint, void*, int, byte> PutAudioStreamData;

    private nint _handle;

    private Sdl3AudioNative(nint handle)
    {
        _handle = handle;
        InitSubSystem = (delegate* unmanaged[Cdecl]<uint, byte>)NativeLibrary.GetExport(handle, "SDL_InitSubSystem");
        QuitSubSystem = (delegate* unmanaged[Cdecl]<uint, void>)NativeLibrary.GetExport(handle, "SDL_QuitSubSystem");
        OpenAudioDeviceStream = (delegate* unmanaged[Cdecl]<uint, AudioSpec*, delegate* unmanaged[Cdecl]<nint, nint, int, int, void>, nint, nint>)NativeLibrary.GetExport(handle, "SDL_OpenAudioDeviceStream");
        ResumeAudioStreamDevice = (delegate* unmanaged[Cdecl]<nint, byte>)NativeLibrary.GetExport(handle, "SDL_ResumeAudioStreamDevice");
        PauseAudioStreamDevice = (delegate* unmanaged[Cdecl]<nint, byte>)NativeLibrary.GetExport(handle, "SDL_PauseAudioStreamDevice");
        DestroyAudioStream = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(handle, "SDL_DestroyAudioStream");
        PutAudioStreamData = (delegate* unmanaged[Cdecl]<nint, void*, int, byte>)NativeLibrary.GetExport(handle, "SDL_PutAudioStreamData");
    }

    internal static Sdl3AudioNative? TryLoad()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        nint handle = nint.Zero;
        try
        {
            handle = NativeLibrary.Load("libSDL3.so.0");
            return new Sdl3AudioNative(handle);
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct AudioSpec
    {
        internal uint Format;
        internal int Channels;
        internal int Frequency;
    }
}
