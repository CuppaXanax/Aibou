using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides row-vector <see cref="Matrix4x4"/> gameplay extensions matching <see cref="System.Numerics"/>
/// and <see cref="Transform"/> right-handed Y-up (<c>-Z</c> forward, <c>+X</c> right) conventions.
/// </summary>
public static class MatrixMathExtensions
{
    /// <summary>Transforms a 3D point by <paramref name="matrix"/>, applying rotation, scale, and translation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 TransformPoint(this Matrix4x4 matrix, Vector3 point) =>
        Vector3.Transform(point, matrix);

    /// <summary>Transforms a 3D direction vector by the upper-left 3x3 of <paramref name="matrix"/>, ignoring translation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 TransformDirection(this Matrix4x4 matrix, Vector3 direction) =>
        Vector3.TransformNormal(direction, matrix);

    /// <summary>
    /// Transforms a surface normal by the inverse-transpose of the upper-left 3x3 of <paramref name="matrix"/>
    /// so that normals remain perpendicular to surfaces under non-uniform scaling, then safely normalizes the result.
    /// </summary>
    public static Vector3 TransformNormal(this Matrix4x4 matrix, Vector3 normal)
    {
        // Cofactor matrix of upper-left 3x3 equals det(M3x3) * (M3x3^-1)^T.
        float c11 = (matrix.M22 * matrix.M33) - (matrix.M23 * matrix.M32);
        float c12 = (matrix.M23 * matrix.M31) - (matrix.M21 * matrix.M33);
        float c13 = (matrix.M21 * matrix.M32) - (matrix.M22 * matrix.M31);

        float det = (matrix.M11 * c11) + (matrix.M12 * c12) + (matrix.M13 * c13);
        if (MathF.Abs(det) <= 1e-12f || !float.IsFinite(det))
        {
            return Vector3.TransformNormal(normal, matrix).NormalizeSafe();
        }

        float c21 = (matrix.M32 * matrix.M13) - (matrix.M33 * matrix.M12);
        float c22 = (matrix.M33 * matrix.M11) - (matrix.M31 * matrix.M13);
        float c23 = (matrix.M31 * matrix.M12) - (matrix.M32 * matrix.M11);

        float c31 = (matrix.M12 * matrix.M23) - (matrix.M13 * matrix.M22);
        float c32 = (matrix.M13 * matrix.M21) - (matrix.M11 * matrix.M23);
        float c33 = (matrix.M11 * matrix.M22) - (matrix.M12 * matrix.M21);

        float invDet = 1f / det;
        Vector3 transformed = new(
            ((normal.X * c11) + (normal.Y * c21) + (normal.Z * c31)) * invDet,
            ((normal.X * c12) + (normal.Y * c22) + (normal.Z * c32)) * invDet,
            ((normal.X * c13) + (normal.Y * c23) + (normal.Z * c33)) * invDet);

        return transformed.NormalizeSafe();
    }

    /// <summary>Attempts to compute the inverse of <paramref name="matrix"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryInverse(this Matrix4x4 matrix, out Matrix4x4 inverse) =>
        Matrix4x4.Invert(matrix, out inverse);

    /// <summary>
    /// Attempts to decompose an affine TRS <paramref name="matrix"/> into <paramref name="translation"/>,
    /// <paramref name="rotation"/>, and <paramref name="scale"/> components.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryDecomposeTrs(
        this Matrix4x4 matrix,
        out Vector3 translation,
        out Quaternion rotation,
        out Vector3 scale) =>
        Matrix4x4.Decompose(matrix, out scale, out rotation, out translation);
}
