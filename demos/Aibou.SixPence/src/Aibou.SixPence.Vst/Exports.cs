using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace SixPence;

static unsafe partial class Exports
{
    // Each interface a host can hold is one of these. A plugin is five in a row sharing a handle.
    [StructLayout(LayoutKind.Sequential)]
    struct Face { public nint* Table; public nint Handle; }

    sealed class Instance
    {
        public readonly Plugin Plugin = new();
        public Face* Faces;
        public int References = 1, Rate = 48000;
    }

    static readonly nint factory = MakeFactory();
    static readonly nint*[] tables =
    [
        // IComponent
        Object((nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&Done,
            (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, int>)&ControllerId,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&IoMode,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int, int>)&BusCount,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int, int, BusInfo*, int>)&GetBusInfo,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&Routing,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int, int, byte, int>)&ActivateBus,
            (nint)(delegate* unmanaged[Stdcall]<nint, byte, int>)&SetActive,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&SetState,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&GetState),
        // IAudioProcessor
        Object((nint)(delegate* unmanaged[Stdcall]<nint, ulong*, int, ulong*, int, int>)&SetArrangements,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int, ulong*, int>)&GetArrangement,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&CanProcess,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Zero,
            (nint)(delegate* unmanaged[Stdcall]<nint, ProcessSetup*, int>)&Setup,
            (nint)(delegate* unmanaged[Stdcall]<nint, byte, int>)&SetProcessing,
            (nint)(delegate* unmanaged[Stdcall]<nint, ProcessData*, int>)&Process,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Tail),
        // IEditController; its three state calls do nothing because the component half shares the same values.
        Object((nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&Done,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&ParameterCount,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, ParameterInfo*, int>)&GetParameterInfo,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, double, char*, int>)&ValueText,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, char*, double*, int>)&ParseValue,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, double, double>)&ToPlain,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, double, double>)&ToNormal,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, double>)&GetParameter,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint, double, int>)&SetParameter,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&Accept,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint>)&NoView),
        // IMidiMapping, IProcessContextRequirements
        Object((nint)(delegate* unmanaged[Stdcall]<nint, int, short, short, uint*, int>)&MidiMap),
        Object((nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Zero)
    ];

    static nint* Table(params ReadOnlySpan<nint> methods)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)methods.Length, (nuint)sizeof(nint));
        methods.CopyTo(new(table, methods.Length));
        return table;
    }

    static nint* Object(params ReadOnlySpan<nint> methods) => Table(
    [
        (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&Query,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release,
        .. methods
    ]);

    static nint MakeFactory()
    {
        var face = (Face*)NativeMemory.AllocZeroed((nuint)sizeof(Face));
        face->Table = Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&FactoryQuery,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&One,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&One,
            (nint)(delegate* unmanaged[Stdcall]<nint, FactoryInfo*, int>)&GetFactoryInfo,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&ClassCount,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, ClassInfo*, int>)&GetClassInfo,
            (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)&Create,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, ClassInfo2*, int>)&GetClassInfo2);
        return (nint)face;
    }

    internal static nint Factory => factory;

    static Instance Of(nint self) => Unsafe.As<Instance>(GCHandle.FromIntPtr(((Face*)self)->Handle).Target!);

    static void Put(byte* to, int size, string text)
    {
        var span = new Span<byte>(to, size);
        span.Clear();
        Encoding.ASCII.GetBytes(text, span[..^1]);
    }

    static void Put(char* to, string text)
    {
        var span = new Span<char>(to, 128);
        span.Clear();
        text.AsSpan(0, Math.Min(text.Length, 127)).CopyTo(span);
    }

    [LibraryImport("kernel32")]
    private static partial int GetModuleHandleExW(uint flags, nint address, out nint module);

    // Native AOT libraries cannot be unloaded, so keep the module even if the host frees it.
    static void Pin() => GetModuleHandleExW(5, (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&One, out _);

    [UnmanagedCallersOnly(EntryPoint = "InitDll")]
    static byte InitDll()
    {
        Pin();
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "ExitDll")]
    static byte ExitDll() => 1;

    [UnmanagedCallersOnly(EntryPoint = "GetPluginFactory", CallConvs = [typeof(CallConvStdcall)])]
    static nint GetPluginFactory()
    {
        Pin();
        return factory;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint One(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Zero(nint self) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Done(nint self) => Vst.Ok;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Accept(nint self, nint value) => Vst.Ok;

    // Factory

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int FactoryQuery(nint self, Guid* iid, nint* result)
    {
        if (result == null || iid == null)
        {
            return Vst.BadArgument;
        }

        bool known = *iid == Vst.Unknown || *iid == Vst.Factory || *iid == Vst.Factory2;
        *result = known ? self : 0;
        return known ? Vst.Ok : Vst.NoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ClassCount(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetFactoryInfo(nint self, FactoryInfo* info)
    {
        if (info == null)
        {
            return Vst.BadArgument;
        }

        Put(info->Vendor, 64, "Aibou");
        Put(info->Url, 256, "https://github.com/CuppaXanax/Aibou");
        Put(info->Email, 128, "");
        info->Flags = 16; // Unicode
        return Vst.Ok;
    }

    static void Describe(ClassInfo* info)
    {
        *(Guid*)info->Id = Vst.SixPence;
        info->Cardinality = int.MaxValue;
        Put(info->Category, 32, "Audio Module Class");
        Put(info->Name, 64, "SixPence");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetClassInfo(nint self, int index, ClassInfo* info)
    {
        if (index != 0 || info == null)
        {
            return Vst.BadArgument;
        }

        Describe(info);
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetClassInfo2(nint self, int index, ClassInfo2* info)
    {
        if (index != 0 || info == null)
        {
            return Vst.BadArgument;
        }

        Describe(&info->Basic);
        info->Flags = 0;
        Put(info->SubCategories, 128, "Instrument|Synth");
        Put(info->Vendor, 64, "Aibou");
        Put(info->Version, 64, "0.1.0");
        Put(info->SdkVersion, 64, "VST 3.7.9");
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Create(nint self, Guid* cls, Guid* iid, nint* result)
    {
        if (result == null || cls == null || iid == null)
        {
            return Vst.BadArgument;
        }

        *result = 0;
        if (*cls != Vst.SixPence)
        {
            return Vst.NoInterface;
        }

        try
        {
            var made = new Instance();
            made.Faces = (Face*)NativeMemory.Alloc((nuint)tables.Length, (nuint)sizeof(Face));
            nint handle = GCHandle.ToIntPtr(GCHandle.Alloc(made));
            for (int i = 0; i < tables.Length; i++)
            {
                made.Faces[i] = new() { Table = tables[i], Handle = handle };
            }

            int status = Find(made, iid, result);
            Drop(made);
            return status;
        }
        catch { return Vst.Failed; }
    }

    static int Find(Instance it, Guid* iid, nint* result)
    {
        int face = *iid == Vst.Unknown || *iid == Vst.PluginBase || *iid == Vst.Component ? 0 : *iid == Vst.Processor ? 1
            : *iid == Vst.Controller ? 2 : *iid == Vst.MidiMapping ? 3 : *iid == Vst.ContextNeeds ? 4 : -1;
        *result = face < 0 ? 0 : (nint)(it.Faces + face);
        if (face < 0)
        {
            return Vst.NoInterface;
        }

        Interlocked.Increment(ref it.References);
        return Vst.Ok;
    }

    static uint Drop(Instance it)
    {
        int left = Interlocked.Decrement(ref it.References);
        if (left > 0)
        {
            return (uint)left;
        }

        GCHandle.FromIntPtr(it.Faces->Handle).Free();
        NativeMemory.Free(it.Faces);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Query(nint self, Guid* iid, nint* result) =>
        iid == null || result == null ? Vst.BadArgument : Find(Of(self), iid, result);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint AddRef(nint self) => (uint)Interlocked.Increment(ref Of(self).References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Release(nint self) => Drop(Of(self));

    // Component

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ControllerId(nint self, Guid* id) => Vst.NotImplemented;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int IoMode(nint self, int mode) => Vst.NotImplemented;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Routing(nint self, nint input, nint output) => Vst.NotImplemented;

    // One stereo output (media 0, direction 1) and one note input (media 1, direction 0).
    static bool HasBus(int media, int direction) => media is 0 or 1 && direction == 1 - media;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int BusCount(nint self, int media, int direction) => HasBus(media, direction) ? 1 : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetBusInfo(nint self, int media, int direction, int index, BusInfo* info)
    {
        if (!HasBus(media, direction) || index != 0 || info == null)
        {
            return Vst.BadArgument;
        }

        info->Media = media;
        info->Direction = direction;
        info->Channels = media == 0 ? 2 : 16;
        info->Type = 0;
        info->Flags = 1;
        Put(info->Name, media == 0 ? "Amp" : "Notes");
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ActivateBus(nint self, int media, int direction, int index, byte on) =>
        HasBus(media, direction) && index == 0 ? Vst.Ok : Vst.BadArgument;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int SetActive(nint self, byte on)
    {
        try
        {
            var it = Of(self);
            if (on != 0)
            {
                it.Plugin.Reset(it.Rate);
            }

            return Vst.Ok;
        }
        catch { return Vst.Failed; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int SetState(nint self, nint stream)
    {
        if (stream == 0)
        {
            return Vst.BadArgument;
        }

        try
        {
            const int most = 1024;
            byte* data = stackalloc byte[most];
            int total = 0;
            while (total < most)
            {
                int got = 0;
                int status = ((delegate* unmanaged[Stdcall]<nint, byte*, int, int*, int>)(*(nint**)stream)[3])(stream, data + total, most - total, &got);
                if (got <= 0 || status != Vst.Ok)
                {
                    break;
                }

                total += got;
            }
            return Of(self).Plugin.Load(new(data, total)) ? Vst.Ok : Vst.False;
        }
        catch { return Vst.Failed; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetState(nint self, nint stream)
    {
        if (stream == 0)
        {
            return Vst.BadArgument;
        }

        try
        {
            byte[] state = Of(self).Plugin.Save();
            int wrote = 0;
            fixed (byte* p = state)
            {
                return ((delegate* unmanaged[Stdcall]<nint, byte*, int, int*, int>)(*(nint**)stream)[4])(stream, p, state.Length, &wrote);
            }
        }
        catch { return Vst.Failed; }
    }

    // Audio processor

    const ulong Stereo = 3;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int SetArrangements(nint self, ulong* inputs, int ins, ulong* outputs, int outs) =>
        ins == 0 && outs == 1 && outputs != null && *outputs == Stereo ? Vst.Ok : Vst.False;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetArrangement(nint self, int direction, int index, ulong* arrangement)
    {
        if (direction != 1 || index != 0 || arrangement == null)
        {
            return Vst.BadArgument;
        }

        *arrangement = Stereo;
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int CanProcess(nint self, int size) => size == 0 ? Vst.Ok : Vst.False;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Setup(nint self, ProcessSetup* setup)
    {
        if (setup == null || setup->SampleSize != 0 || setup->Rate is not (>= 32000 and <= 384000))
        {
            return Vst.False;
        }

        try
        {
            var it = Of(self);
            it.Rate = (int)Math.Round(setup->Rate);
            it.Plugin.Reset(it.Rate);
            return Vst.Ok;
        }
        catch { return Vst.Failed; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int SetProcessing(nint self, byte on) => Vst.Ok;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Tail(nint self) => (uint)(6 * Of(self).Rate);

    [LibraryImport("ucrtbase")]
    [SuppressGCTransition]
    private static partial int _controlfp_s(uint* current, uint value, uint mask);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Process(nint self, ProcessData* data)
    {
        if (data == null || data->SampleSize != 0)
        {
            return Vst.BadArgument;
        }
        // Decaying strings reach denormal values, which are very slow on x64, so flush them while we hold the thread.
        const uint denormals = 0x03000000, flush = 0x01000000;
        uint before, ignored;
        _ = _controlfp_s(&before, 0, 0);
        _ = _controlfp_s(&ignored, flush, denormals);
        Of(self).Plugin.Process(data);
        _ = _controlfp_s(&ignored, before, denormals);
        return Vst.Ok;
    }

    // Controller

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint NoView(nint self, nint name) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ParameterCount(nint self) => Knob.All.Length;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetParameterInfo(nint self, int index, ParameterInfo* info)
    {
        if ((uint)index >= Knob.All.Length || info == null)
        {
            return Vst.BadArgument;
        }

        var knob = Knob.All[index];
        info->Id = (uint)index;
        Put(info->Title, knob.Name);
        Put(info->ShortTitle, knob.Name);
        Put(info->Units, knob.Unit);
        info->Steps = knob.Steps;
        info->Default = knob.Default;
        info->Unit = 0;
        info->Flags = 1 | (knob.Names != null ? 8 : 0) | (knob.Hidden ? 16 : 0);
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ValueText(nint self, uint id, double value, char* text)
    {
        if (id >= Knob.All.Length || text == null)
        {
            return Vst.BadArgument;
        }

        Put(text, Knob.All[id].Text(Math.Clamp(value, 0, 1)));
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int ParseValue(nint self, uint id, char* text, double* value)
    {
        if (id >= Knob.All.Length || text == null || value == null)
        {
            return Vst.BadArgument;
        }

        return Knob.All[id].TryParse(new string(text), out *value) ? Vst.Ok : Vst.False;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static double ToPlain(nint self, uint id, double value) => id < Knob.All.Length ? Knob.All[id].Plain(value) : value;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static double ToNormal(nint self, uint id, double value) => id < Knob.All.Length ? Knob.All[id].Normal(value) : value;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static double GetParameter(nint self, uint id) => id < Knob.All.Length ? Of(self).Plugin[(int)id] : 0;

    // The host also queues the change for Process, which is what moves the sound.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int SetParameter(nint self, uint id, double value)
    {
        if (id >= Knob.All.Length || !double.IsFinite(value))
        {
            return Vst.BadArgument;
        }

        Of(self).Plugin[(int)id] = value;
        return Vst.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int MidiMap(nint self, int bus, short channel, short controller, uint* id)
    {
        if (bus != 0 || id == null)
        {
            return Vst.False;
        }

        Param? target = controller switch { 1 => Param.Vibrato, 129 => Param.Bend, 120 or 123 => Param.Panic, _ => null };
        if (target == null)
        {
            return Vst.False;
        }

        *id = (uint)target;
        return Vst.Ok;
    }
}
