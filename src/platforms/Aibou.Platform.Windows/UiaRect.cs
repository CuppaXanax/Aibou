using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct UiaRect
{
    internal double Left;
    internal double Top;
    internal double Width;
    internal double Height;
}
