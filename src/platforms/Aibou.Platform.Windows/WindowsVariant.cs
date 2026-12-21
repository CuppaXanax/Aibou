using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

internal static unsafe class WindowsVariant
{
    private const int VariantHeaderSize = 8;
    private const int VariantSize32Bit = 16;
    private const int VariantSize64Bit = 24;

    internal static void WriteEmpty(nint destination)
    {
        new Span<byte>((void*)destination, GetVariantSize()).Clear();
    }

    internal static void WriteInt32(nint destination, int value)
    {
        Prepare(destination, 3);
        Unsafe.WriteUnaligned((byte*)destination + VariantHeaderSize, value);
    }

    internal static void WriteBoolean(nint destination, bool value)
    {
        Prepare(destination, 11);
        Unsafe.WriteUnaligned((byte*)destination + VariantHeaderSize, (short)(value ? -1 : 0));
    }

    internal static void WriteString(nint destination, string value)
    {
        Prepare(destination, 8);
        nint bstr = Marshal.StringToBSTR(value);
        Unsafe.WriteUnaligned((byte*)destination + VariantHeaderSize, bstr);
    }

    internal static int GetVariantSize() => IntPtr.Size == 8 ? VariantSize64Bit : VariantSize32Bit;

    private static void Prepare(nint destination, ushort type)
    {
        Span<byte> variant = new((void*)destination, GetVariantSize());
        variant.Clear();
        Unsafe.WriteUnaligned((void*)destination, type);
    }
}
