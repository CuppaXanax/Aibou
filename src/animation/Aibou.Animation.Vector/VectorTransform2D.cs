using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>2D position, rotation, scale, and opacity used by vector elements and bones.</summary>
public readonly record struct VectorTransform2D(Vector2 Position, float Rotation, Vector2 Scale, float Opacity = 1)
{
    /// <summary>The identity transform.</summary>
    public static VectorTransform2D Identity => new(Vector2.Zero, 0, Vector2.One);

    /// <summary>Creates a matrix suitable for an <see cref="IDrawingCanvas"/>.</summary>
    public Matrix3x2 ToMatrix() =>
        Matrix3x2.CreateScale(Scale) * Matrix3x2.CreateRotation(Rotation) * Matrix3x2.CreateTranslation(Position);
}

