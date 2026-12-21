using Microsoft.Win32.SafeHandles;

namespace Aibou.Plugin.FreeType.Native;

internal sealed class FreeTypeNativeVariationHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private bool _faceReference;
    private FreeTypeNativeFaceHandle? _face;

    private FreeTypeNativeVariationHandle(
        IntPtr handle,
        FreeTypeNativeFaceHandle face,
        bool faceReference)
        : base(ownsHandle: true)
    {
        SetHandle(handle);
        Library = face.Library;
        _face = face;
        _faceReference = faceReference;
    }

    internal FreeTypeNativeLibraryHandle Library { get; }

    internal static FreeTypeNativeVariationHandle Create(
        IntPtr master,
        FreeTypeNativeFaceHandle face)
    {
        bool faceReference = false;
        try
        {
            face.DangerousAddRef(ref faceReference);
            FreeTypeNativeVariationHandle result = new(master, face, faceReference);
            faceReference = false;
            return result;
        }
        finally
        {
            if (faceReference)
            {
                face.DangerousRelease();
            }
        }
    }

    protected override bool ReleaseHandle()
    {
        bool released = FreeTypeNativeApi.DoneMmVar(Library.DangerousGetHandle(), handle) == 0;
        if (_faceReference)
        {
            _faceReference = false;
            _face!.DangerousRelease();
            _face = null;
        }

        return released;
    }
}
