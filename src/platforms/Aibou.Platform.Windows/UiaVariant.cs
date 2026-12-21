using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct UiaVariant
{
    [FieldOffset(0)] internal ushort Type;
    [FieldOffset(2)] private ushort _reserved1;
    [FieldOffset(4)] private ushort _reserved2;
    [FieldOffset(6)] private ushort _reserved3;
    [FieldOffset(8)] internal long Data;

    internal static UiaVariant FromInt(int value) => new() { Type = 3, Data = value };
    internal static UiaVariant FromBool(bool value) => new() { Type = 11, Data = value ? -1 : 0 };
    internal static UiaVariant FromString(string value)
        => new() { Type = 8, Data = Marshal.StringToBSTR(value) };
}
