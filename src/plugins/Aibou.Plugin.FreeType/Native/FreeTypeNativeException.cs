using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Design", "CA1032", Justification = "This exception is internal and only constructed with a native error code.")]

namespace Aibou.Plugin.FreeType.Native;

internal sealed class FreeTypeNativeException(int errorCode, string operation)
    : InvalidOperationException($"FreeType {operation} failed with error 0x{errorCode:X2}.")
{
    internal int ErrorCode { get; } = errorCode;
}
