using System.Numerics;

namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Provides scalar-broadcast operators and component swizzles for <see cref="Expr{T}"/>.
/// </summary>
public static class ExprExtensions
{
    /// <summary>
    /// Provides operators that combine a vector expression with a scalar expression.
    /// </summary>
    /// <typeparam name="T">The vector type.</typeparam>
    extension<T>(Expr<T>)
        where T : unmanaged
    {
        /// <summary>Adds a scalar to every component.</summary>
        public static Expr<T> operator +(Expr<T> a, Expr<float> b) => ShaderGraphBuilder.Binary<T, float, T>(ShaderNodeKind.Add, a, b);

        /// <summary>Adds a scalar to every component.</summary>
        public static Expr<T> operator +(Expr<float> a, Expr<T> b) => ShaderGraphBuilder.Binary<float, T, T>(ShaderNodeKind.Add, a, b);

        /// <summary>Subtracts a scalar from every component.</summary>
        public static Expr<T> operator -(Expr<T> a, Expr<float> b) => ShaderGraphBuilder.Binary<T, float, T>(ShaderNodeKind.Sub, a, b);

        /// <summary>Subtracts every component from a scalar.</summary>
        public static Expr<T> operator -(Expr<float> a, Expr<T> b) => ShaderGraphBuilder.Binary<float, T, T>(ShaderNodeKind.Sub, a, b);

        /// <summary>Multiplies every component by a scalar.</summary>
        public static Expr<T> operator *(Expr<T> a, Expr<float> b) => ShaderGraphBuilder.Binary<T, float, T>(ShaderNodeKind.Mul, a, b);

        /// <summary>Multiplies every component by a scalar.</summary>
        public static Expr<T> operator *(Expr<float> a, Expr<T> b) => ShaderGraphBuilder.Binary<float, T, T>(ShaderNodeKind.Mul, a, b);

        /// <summary>Divides every component by a scalar.</summary>
        public static Expr<T> operator /(Expr<T> a, Expr<float> b) => ShaderGraphBuilder.Binary<T, float, T>(ShaderNodeKind.Div, a, b);

        /// <summary>Divides a scalar by every component.</summary>
        public static Expr<T> operator /(Expr<float> a, Expr<T> b) => ShaderGraphBuilder.Binary<float, T, T>(ShaderNodeKind.Div, a, b);
    }

    /// <summary>
    /// Provides component accessors for two-component expressions.
    /// </summary>
    /// <param name="e">The source expression.</param>
    extension(Expr<Vector2> e)
    {
        /// <summary>Gets the first component.</summary>
        public Expr<float> X => ShaderGraphBuilder.SwizzleCore<Vector2, float>(e, [0]);

        /// <summary>Gets the second component.</summary>
        public Expr<float> Y => ShaderGraphBuilder.SwizzleCore<Vector2, float>(e, [1]);

        /// <summary>Gets the components in reverse order.</summary>
        public Expr<Vector2> Yx => ShaderGraphBuilder.SwizzleCore<Vector2, Vector2>(e, [1, 0]);
    }

    /// <summary>
    /// Provides component accessors for three-component expressions.
    /// </summary>
    /// <param name="e">The source expression.</param>
    extension(Expr<Vector3> e)
    {
        /// <summary>Gets the first component.</summary>
        public Expr<float> X => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [0]);

        /// <summary>Gets the second component.</summary>
        public Expr<float> Y => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [1]);

        /// <summary>Gets the third component.</summary>
        public Expr<float> Z => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [2]);

        /// <summary>Gets the first two components.</summary>
        public Expr<Vector2> Xy => ShaderGraphBuilder.SwizzleCore<Vector3, Vector2>(e, [0, 1]);

        /// <summary>Gets the first and third components.</summary>
        public Expr<Vector2> Xz => ShaderGraphBuilder.SwizzleCore<Vector3, Vector2>(e, [0, 2]);

        /// <summary>Gets the first component (red).</summary>
        public Expr<float> R => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [0]);

        /// <summary>Gets the second component (green).</summary>
        public Expr<float> G => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [1]);

        /// <summary>Gets the third component (blue).</summary>
        public Expr<float> B => ShaderGraphBuilder.SwizzleCore<Vector3, float>(e, [2]);
    }

    /// <summary>
    /// Provides component accessors for four-component expressions.
    /// </summary>
    /// <param name="e">The source expression.</param>
    extension(Expr<Vector4> e)
    {
        /// <summary>Gets the first component.</summary>
        public Expr<float> X => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [0]);

        /// <summary>Gets the second component.</summary>
        public Expr<float> Y => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [1]);

        /// <summary>Gets the third component.</summary>
        public Expr<float> Z => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [2]);

        /// <summary>Gets the fourth component.</summary>
        public Expr<float> W => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [3]);

        /// <summary>Gets the first two components.</summary>
        public Expr<Vector2> Xy => ShaderGraphBuilder.SwizzleCore<Vector4, Vector2>(e, [0, 1]);

        /// <summary>Gets the first three components.</summary>
        public Expr<Vector3> Xyz => ShaderGraphBuilder.SwizzleCore<Vector4, Vector3>(e, [0, 1, 2]);

        /// <summary>Gets the first component (red).</summary>
        public Expr<float> R => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [0]);

        /// <summary>Gets the second component (green).</summary>
        public Expr<float> G => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [1]);

        /// <summary>Gets the third component (blue).</summary>
        public Expr<float> B => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [2]);

        /// <summary>Gets the fourth component (alpha).</summary>
        public Expr<float> A => ShaderGraphBuilder.SwizzleCore<Vector4, float>(e, [3]);

        /// <summary>Gets the color components.</summary>
        public Expr<Vector3> Rgb => ShaderGraphBuilder.SwizzleCore<Vector4, Vector3>(e, [0, 1, 2]);
    }
}
