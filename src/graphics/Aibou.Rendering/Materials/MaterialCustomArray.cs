using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Fixed inline array of four <see cref="Vector4"/> custom material parameter slots (64 bytes) embedded in <c>FrameConstants</c>.
/// </summary>
[InlineArray(4)]
public struct MaterialCustomArray
{
    private Vector4 _element0;
}
