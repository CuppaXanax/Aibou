using System.Runtime.InteropServices;

namespace Aibou.Audio.XAudio2;

/// <summary>
/// Provides AOT-safe native XAudio2 2.9 bindings via dynamic library lookup and raw COM vtable function pointers.
/// </summary>
internal static unsafe partial class XAudio2Native
{
    public const uint CoInitMultithreaded = 0x0;
    public const int RpcEChangedMode = unchecked((int)0x80010106);
    public const uint XAudio2DefaultProcessor = 0x00000001;
    public const uint XAudio2EndOfStream = 0x0040;
    public const uint XAudio2LoopInfinite = 255;
    public const uint XAudio2CommitNow = 0;
    public const ushort WaveFormatPcm = 1;
    public const int AudioCategoryGameEffects = 6;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct XAudio2Buffer
    {
        public uint Flags;
        public uint AudioBytes;
        public byte* AudioData;
        public uint PlayBegin;
        public uint PlayLength;
        public uint LoopBegin;
        public uint LoopLength;
        public uint LoopCount;
        public void* Context;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct XAudio2VoiceState
    {
        public void* CurrentBufferContext;
        public uint BuffersQueued;
        public ulong SamplesPlayed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XAudio2VoiceDetails
    {
        public uint CreationFlags;
        public uint ActiveFlags;
        public uint InputChannels;
        public uint InputSampleRate;
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int CoInitializeEx(nint reserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial void CoUninitialize();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "Unmanaged function pointer populates enginePtr via address-of (&).")]
    public static bool TryCreateXAudio2(out nint xaudio2, out nint libraryHandle)
    {
        xaudio2 = 0;
        libraryHandle = 0;

        if (!NativeLibrary.TryLoad("xaudio2_9.dll", out libraryHandle) &&
            !NativeLibrary.TryLoad("xaudio2_9redist.dll", out libraryHandle))
        {
            return false;
        }

        if (!NativeLibrary.TryGetExport(libraryHandle, "XAudio2Create", out nint exportPtr))
        {
            NativeLibrary.Free(libraryHandle);
            libraryHandle = 0;
            return false;
        }

        var createFn = (delegate* unmanaged[Stdcall]<void**, uint, uint, int>)exportPtr;
        void* enginePtr = null;
        int hr = createFn(&enginePtr, 0, XAudio2DefaultProcessor);
        if (hr < 0 || enginePtr == null)
        {
            NativeLibrary.Free(libraryHandle);
            libraryHandle = 0;
            return false;
        }

        xaudio2 = (nint)enginePtr;
        return true;
    }

    // IXAudio2 vtable slots (IUnknown: 0=QI, 1=AddRef, 2=Release; IXAudio2: 5=CreateSourceVoice, 7=CreateMasteringVoice, 8=StartEngine, 9=StopEngine)
    public static uint Release(nint comPtr)
    {
        void** vtbl = *(void***)comPtr;
        return ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(comPtr);
    }

    public static int CreateSourceVoice(nint xaudio2, out nint sourceVoice, in WaveFormatEx format)
    {
        void** vtbl = *(void***)xaudio2;
        void* voicePtr = null;
        fixed (WaveFormatEx* pFmt = &format)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, void**, WaveFormatEx*, uint, float, void*, void*, void*, int>)vtbl[5])(
                xaudio2, &voicePtr, pFmt, 0, 4.0f, null, null, null);
            sourceVoice = (nint)voicePtr;
            return hr;
        }
    }

    public static int CreateMasteringVoice(nint xaudio2, out nint masteringVoice)
    {
        void** vtbl = *(void***)xaudio2;
        void* voicePtr = null;
        int hr = ((delegate* unmanaged[Stdcall]<nint, void**, uint, uint, uint, char*, void*, int, int>)vtbl[7])(
            xaudio2, &voicePtr, 0, 0, 0, null, null, AudioCategoryGameEffects);
        masteringVoice = (nint)voicePtr;
        return hr;
    }

    public static int StartEngine(nint xaudio2)
    {
        void** vtbl = *(void***)xaudio2;
        return ((delegate* unmanaged[Stdcall]<nint, int>)vtbl[8])(xaudio2);
    }

    public static void StopEngine(nint xaudio2)
    {
        void** vtbl = *(void***)xaudio2;
        ((delegate* unmanaged[Stdcall]<nint, void>)vtbl[9])(xaudio2);
    }

    // IXAudio2Voice vtable slots (0=GetVoiceDetails, 12=SetVolume, 16=SetOutputMatrix, 18=DestroyVoice)
    public static void GetVoiceDetails(nint voice, out XAudio2VoiceDetails details)
    {
        void** vtbl = *(void***)voice;
        XAudio2VoiceDetails local = default;
        ((delegate* unmanaged[Stdcall]<nint, XAudio2VoiceDetails*, void>)vtbl[0])(voice, &local);
        details = local;
    }

    public static int SetVoiceVolume(nint voice, float volume)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, float, uint, int>)vtbl[12])(voice, volume, XAudio2CommitNow);
    }

    public static int SetOutputMatrix(nint voice, nint destinationVoice, uint sourceChannels, uint destinationChannels, float* levelMatrix)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, float*, uint, int>)vtbl[16])(
            voice, destinationVoice, sourceChannels, destinationChannels, levelMatrix, XAudio2CommitNow);
    }

    public static void DestroyVoice(nint voice)
    {
        void** vtbl = *(void***)voice;
        ((delegate* unmanaged[Stdcall]<nint, void>)vtbl[18])(voice);
    }

    // IXAudio2SourceVoice vtable slots (19=Start, 20=Stop, 21=SubmitSourceBuffer, 22=FlushSourceBuffers, 25=GetState, 26=SetFrequencyRatio)
    public static int StartSourceVoice(nint voice)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)vtbl[19])(voice, 0, XAudio2CommitNow);
    }

    public static int StopSourceVoice(nint voice)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)vtbl[20])(voice, 0, XAudio2CommitNow);
    }

    public static int SubmitSourceBuffer(nint voice, in XAudio2Buffer buffer)
    {
        void** vtbl = *(void***)voice;
        fixed (XAudio2Buffer* pBuf = &buffer)
        {
            return ((delegate* unmanaged[Stdcall]<nint, XAudio2Buffer*, void*, int>)vtbl[21])(voice, pBuf, null);
        }
    }

    public static int FlushSourceBuffers(nint voice)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, int>)vtbl[22])(voice);
    }

    public static void GetVoiceState(nint voice, out XAudio2VoiceState state)
    {
        void** vtbl = *(void***)voice;
        XAudio2VoiceState local = default;
        ((delegate* unmanaged[Stdcall]<nint, XAudio2VoiceState*, uint, void>)vtbl[25])(voice, &local, 0);
        state = local;
    }

    public static int SetFrequencyRatio(nint voice, float ratio)
    {
        void** vtbl = *(void***)voice;
        return ((delegate* unmanaged[Stdcall]<nint, float, uint, int>)vtbl[26])(voice, ratio, XAudio2CommitNow);
    }
}
