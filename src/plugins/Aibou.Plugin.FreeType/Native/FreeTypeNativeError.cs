namespace Aibou.Plugin.FreeType.Native;

internal static class FreeTypeNativeError
{
    internal const int InvalidArgument = 6;
    internal const int UnimplementedFeature = 7;

    internal static void ThrowIfFailed(int error, string operation)
    {
        if (error != 0)
        {
            throw new FreeTypeNativeException(error, operation);
        }
    }
}
