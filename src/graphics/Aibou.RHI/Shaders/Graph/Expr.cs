using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Represents a statically typed value in a shader graph under construction by a <see cref="ShaderGraphBuilder"/>.
/// </summary>
/// <typeparam name="T">
/// The value type: <see cref="float"/>, <see cref="Vector2"/>, <see cref="Vector3"/>, <see cref="Vector4"/> or <see cref="ShaderTexture2D"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// An expression is either a reference to a graph node or a literal created by the implicit conversion from <typeparamref name="T"/>.
/// Literals become <see cref="ShaderNodeKind.Constant"/> nodes when they are combined with a node expression; arithmetic on two
/// literals is folded on the CPU.
/// </para>
/// <para>
/// The arithmetic operators on two operands of the same type are declared here. Operators that broadcast a scalar
/// <see cref="Expr{T}"/> of <see cref="float"/> against a vector expression, and the swizzle properties, are provided by
/// <see cref="ExprExtensions"/>.
/// </para>
/// </remarks>
public readonly struct Expr<T> : IEquatable<Expr<T>>
    where T : unmanaged
{
    private const byte StateNode = 1;
    private const byte StateLiteral = 2;

    private readonly ShaderGraphBuilder? _builder;
    private readonly ShaderPort _port;
    private readonly Vector4 _literal;
    private readonly byte _state;

    internal Expr(ShaderGraphBuilder builder, ShaderPort port)
    {
        _builder = builder;
        _port = port;
        _literal = default;
        _state = StateNode;
    }

    internal Expr(Vector4 literal)
    {
        _builder = null;
        _port = ShaderPort.None;
        _literal = literal;
        _state = StateLiteral;
    }

    /// <summary>
    /// Gets the shader type of <typeparamref name="T"/>.
    /// </summary>
    public static ShaderValueType ValueType => ShaderNodeTypeRules.TypeOf<T>();

    /// <summary>
    /// Gets a value indicating whether the expression is the default (unset) value. Unset expressions leave optional builder inputs unconnected.
    /// </summary>
    public bool IsUnset => _state == 0;

    /// <summary>
    /// Gets a value indicating whether the expression is a literal that has not been added to a graph.
    /// </summary>
    public bool IsLiteral => _state == StateLiteral;

    /// <summary>
    /// Gets the graph port referenced by a node expression, or <see cref="ShaderPort.None"/> for literals and unset expressions.
    /// </summary>
    public ShaderPort Port => _state == StateNode ? _port : ShaderPort.None;

    internal ShaderGraphBuilder? Builder => _builder;

    internal Vector4 Literal => _literal;

    /// <summary>
    /// Creates a literal expression.
    /// </summary>
    /// <param name="value">The literal value.</param>
    public static implicit operator Expr<T>(T value) => new(ToVector4(value));

    /// <summary>
    /// Adds two expressions component-wise.
    /// </summary>
    public static Expr<T> operator +(Expr<T> a, Expr<T> b) => ShaderGraphBuilder.Binary<T, T, T>(ShaderNodeKind.Add, a, b);

    /// <summary>
    /// Subtracts two expressions component-wise.
    /// </summary>
    public static Expr<T> operator -(Expr<T> a, Expr<T> b) => ShaderGraphBuilder.Binary<T, T, T>(ShaderNodeKind.Sub, a, b);

    /// <summary>
    /// Multiplies two expressions component-wise.
    /// </summary>
    public static Expr<T> operator *(Expr<T> a, Expr<T> b) => ShaderGraphBuilder.Binary<T, T, T>(ShaderNodeKind.Mul, a, b);

    /// <summary>
    /// Divides two expressions component-wise.
    /// </summary>
    public static Expr<T> operator /(Expr<T> a, Expr<T> b) => ShaderGraphBuilder.Binary<T, T, T>(ShaderNodeKind.Div, a, b);

    /// <summary>
    /// Negates an expression.
    /// </summary>
    public static Expr<T> operator -(Expr<T> a) => ShaderGraphBuilder.Unary<T>(ShaderNodeKind.Negate, a);

    /// <summary>
    /// Determines whether two expressions reference the same node or literal.
    /// </summary>
    public static bool operator ==(Expr<T> left, Expr<T> right) => left.Equals(right);

    /// <summary>
    /// Determines whether two expressions differ.
    /// </summary>
    public static bool operator !=(Expr<T> left, Expr<T> right) => !left.Equals(right);

    /// <inheritdoc />
    public bool Equals(Expr<T> other) =>
        _state == other._state && ReferenceEquals(_builder, other._builder) && _port == other._port && _literal == other._literal;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Expr<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_state, _port, _literal);

    /// <inheritdoc />
    public override string ToString() => _state switch
    {
        StateNode => $"Expr<{typeof(T).Name}>({_port})",
        StateLiteral => $"Expr<{typeof(T).Name}>({_literal})",
        _ => $"Expr<{typeof(T).Name}>(unset)"
    };

    internal static Vector4 ToVector4(T value)
    {
        if (typeof(T) == typeof(float))
        {
            return new Vector4(Unsafe.As<T, float>(ref value), 0f, 0f, 0f);
        }

        if (typeof(T) == typeof(Vector2))
        {
            Vector2 v = Unsafe.As<T, Vector2>(ref value);
            return new Vector4(v.X, v.Y, 0f, 0f);
        }
        if (typeof(T) == typeof(Vector3))
        {
            return new Vector4(Unsafe.As<T, Vector3>(ref value), 0f);
        }

        if (typeof(T) == typeof(Vector4))
        {
            return Unsafe.As<T, Vector4>(ref value);
        }

        throw new NotSupportedException($"Literals of type '{typeof(T).Name}' are not supported in shader graphs.");
    }
}
