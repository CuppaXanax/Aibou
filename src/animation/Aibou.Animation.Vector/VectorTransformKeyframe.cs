using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>A linear animation key for an element's local transform.</summary>
public readonly record struct VectorTransformKeyframe(float Time, VectorTransform2D Value);

