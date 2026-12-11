using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Stores four light-space view-projection matrices for cascaded shadow maps in an inline fixed-size array.
/// </summary>
[InlineArray(4)]
internal struct CascadeMatrixArray
{
    private Matrix4x4 _element0;
}
