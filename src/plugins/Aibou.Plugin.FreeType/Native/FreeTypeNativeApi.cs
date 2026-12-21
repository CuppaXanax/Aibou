using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Plugin.FreeType.Native;

internal static unsafe partial class FreeTypeNativeApi
{
    static FreeTypeNativeApi()
    {
        if (OperatingSystem.IsLinux())
        {
            NativeLibrary.SetDllImportResolver(typeof(FreeTypeNativeApi).Assembly, ResolveLinuxLibrary);
        }
    }

    private static IntPtr ResolveLinuxLibrary(
        string libraryName,
        Assembly assembly,
        DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, "freetype", StringComparison.Ordinal))
        {
            return IntPtr.Zero;
        }

        string bundledLibrary = Path.Combine(AppContext.BaseDirectory, "libfreetype.so");
        if (File.Exists(bundledLibrary) && NativeLibrary.TryLoad(bundledLibrary, out IntPtr bundledHandle))
        {
            return bundledHandle;
        }

        return NativeLibrary.TryLoad("libfreetype.so.6", out IntPtr systemHandle)
            ? systemHandle
            : IntPtr.Zero;
    }

    [LibraryImport("freetype", EntryPoint = "FT_Init_FreeType")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int Init(IntPtr* library);

    [LibraryImport("freetype", EntryPoint = "FT_Done_FreeType")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int Done(IntPtr library);

    [LibraryImport("freetype", EntryPoint = "FT_New_Memory_Face")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int NewMemoryFace(IntPtr library, byte* bytes, nint length, nint faceIndex, IntPtr* face);

    [LibraryImport("freetype", EntryPoint = "FT_Done_Face")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int DoneFace(IntPtr face);

    [LibraryImport("freetype", EntryPoint = "FT_Set_Pixel_Sizes")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int SetPixelSizes(IntPtr face, uint width, uint height);

    [LibraryImport("freetype", EntryPoint = "FT_Select_Size")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int SelectSize(IntPtr face, int strikeIndex);

    [LibraryImport("freetype", EntryPoint = "FT_Get_Char_Index")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial uint GetCharIndex(IntPtr face, nuint characterCode);

    [LibraryImport("freetype", EntryPoint = "FT_Load_Glyph")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int LoadGlyph(IntPtr face, uint glyphIndex, uint loadFlags);

    [LibraryImport("freetype", EntryPoint = "FT_Render_Glyph")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int RenderGlyph(IntPtr glyphSlot, int renderMode);

    [LibraryImport("freetype", EntryPoint = "FT_Get_Kerning")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int GetKerning(IntPtr face, uint leftGlyph, uint rightGlyph, uint kerningMode, void* vector);

    [LibraryImport("freetype", EntryPoint = "FT_Get_MM_Var")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int GetMmVar(IntPtr face, IntPtr* master);

    [LibraryImport("freetype", EntryPoint = "FT_Done_MM_Var")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int DoneMmVar(IntPtr library, IntPtr master);

    [LibraryImport("freetype", EntryPoint = "FT_Set_Var_Design_Coordinates")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int SetVariationCoordinates(IntPtr face, uint count, void* coordinates);

    [LibraryImport("freetype", EntryPoint = "FT_Get_Var_Design_Coordinates")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int GetVariationCoordinates(IntPtr face, uint count, void* coordinates);
}
