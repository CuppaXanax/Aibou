using System.Runtime.InteropServices;

namespace SixPence;

// The parts of the VST3 binary interface this plugin uses. On Windows it is COM-compatible: stdcall vtables and GUID layout.
static class Vst
{
    public const int Ok = 0, False = 1, NoInterface = unchecked((int)0x80004002), BadArgument = unchecked((int)0x80070057),
        NotImplemented = unchecked((int)0x80004001), Failed = unchecked((int)0x80004005);

    public static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046"),
        Factory = new("7A4D811C-5211-4A1F-AED9-D2EE0B43BF9F"),
        Factory2 = new("0007B650-F24B-4C0B-A464-EDB9F00B2ABB"),
        PluginBase = new("22888DDB-156E-45AE-8358-B34808190625"),
        Component = new("E831FF31-F2D5-4301-928E-BBEE25697802"),
        Processor = new("42043F99-B7DA-453C-A569-E79D9AAEC33D"),
        Controller = new("DCD7BBE3-7742-448D-A874-AACC979C759E"),
        MidiMapping = new("DF0FF9F7-49B7-4669-B63A-B7327ADBF5E5"),
        ContextNeeds = new("2A654303-EF76-4E3D-95B5-FE83730EF6D0"),
        SixPence = new("5C1D0B5E-6A3F-4E0B-9C47-51A95E6D1979");
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct FactoryInfo
{
    public fixed byte Vendor[64], Url[256], Email[128];
    public int Flags;
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct ClassInfo
{
    public fixed byte Id[16];
    public int Cardinality;
    public fixed byte Category[32], Name[64];
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct ClassInfo2
{
    public ClassInfo Basic;
    public uint Flags;
    public fixed byte SubCategories[128], Vendor[64], Version[64], SdkVersion[64];
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct BusInfo
{
    public int Media, Direction, Channels;
    public fixed char Name[128];
    public int Type;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct ParameterInfo
{
    public uint Id;
    public fixed char Title[128], ShortTitle[128], Units[128];
    public int Steps;
    public double Default;
    public int Unit, Flags;
}

[StructLayout(LayoutKind.Sequential)]
struct ProcessSetup
{
    public int Mode, SampleSize, MaxBlock;
    public double Rate;
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct AudioBus
{
    public int Channels;
    public ulong Silent;
    public float** Buffers;
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct ProcessData
{
    public int Mode, SampleSize, Samples, Inputs, Outputs;
    public AudioBus* In, Out;
    public nint InParameters, OutParameters, InEvents, OutEvents, Context;
}

// The native event ends in a union; only notes are read, and the padding covers its largest member.
[StructLayout(LayoutKind.Explicit, Size = 64)]
struct NoteEvent
{
    [FieldOffset(4)] public int Offset;
    [FieldOffset(18)] public ushort Type;
    [FieldOffset(26)] public short Pitch;
    [FieldOffset(32)] public float OnVelocity;
}
