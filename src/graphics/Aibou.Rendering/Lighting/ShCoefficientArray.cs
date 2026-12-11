using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Stores nine second-order spherical harmonics RGB coefficients in an inline fixed-size array.
/// </summary>
[InlineArray(9)]
internal struct ShCoefficientArray
{
    private Vector4 _element0;
}
