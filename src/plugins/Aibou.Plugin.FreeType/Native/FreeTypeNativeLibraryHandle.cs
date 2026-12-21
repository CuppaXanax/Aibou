using Microsoft.Win32.SafeHandles;

namespace Aibou.Plugin.FreeType.Native;

internal sealed unsafe class FreeTypeNativeLibraryHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private FreeTypeNativeLibraryHandle(IntPtr handle)
        : base(ownsHandle: true) => SetHandle(handle);

    internal static FreeTypeNativeLibraryHandle Create()
    {
        IntPtr library = IntPtr.Zero;
        int error = FreeTypeNativeApi.Init(&library);
        if (error != 0 || library == IntPtr.Zero)
        {
            if (library != IntPtr.Zero)
            {
                _ = FreeTypeNativeApi.Done(library);
            }

            throw new FreeTypeNativeException(error, "library initialization");
        }

        return new FreeTypeNativeLibraryHandle(library);
    }

    protected override bool ReleaseHandle() => FreeTypeNativeApi.Done(handle) == 0;
}
