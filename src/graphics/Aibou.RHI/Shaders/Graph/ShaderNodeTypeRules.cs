using System.Numerics;

namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Provides the typing rules shared by <see cref="ShaderGraphBuilder"/> and <see cref="ShaderGraphCompiler"/>.
/// </summary>
internal static class ShaderNodeTypeRules
{
    /// <summary>
    /// Gets the <see cref="ShaderValueType"/> represented by a managed expression type argument.
    /// </summary>
    public static ShaderValueType TypeOf<T>()
        where T : unmanaged
    {
        if (typeof(T) == typeof(float))
        {
            return ShaderValueType.Float;
        }

        if (typeof(T) == typeof(Vector2))
        {
            return ShaderValueType.Float2;
        }

        if (typeof(T) == typeof(Vector3))
        {
            return ShaderValueType.Float3;
        }

        if (typeof(T) == typeof(Vector4))
        {
            return ShaderValueType.Float4;
        }

        if (typeof(T) == typeof(ShaderTexture2D))
        {
            return ShaderValueType.Texture2D;
        }

        throw new NotSupportedException($"Type '{typeof(T).Name}' is not a shader graph value type. Use float, Vector2, Vector3, Vector4 or ShaderTexture2D.");
    }

    /// <summary>
    /// Gets the component count of a numeric type, or 0 for non-numeric types.
    /// </summary>
    public static int Width(ShaderValueType type) => type is >= ShaderValueType.Float and <= ShaderValueType.Float4 ? (int)type : 0;

    /// <summary>
    /// Gets the numeric type with the specified component count.
    /// </summary>
    public static ShaderValueType FromWidth(int width) => width is >= 1 and <= 4 ? (ShaderValueType)width : ShaderValueType.Void;

    /// <summary>
    /// Gets the type of a built-in material input.
    /// </summary>
    public static ShaderValueType MaterialInputType(ShaderMaterialInput input) => input switch
    {
        ShaderMaterialInput.BaseColor => ShaderValueType.Float4,
        ShaderMaterialInput.Emissive or ShaderMaterialInput.ShadeColor or ShaderMaterialInput.RimColor => ShaderValueType.Float3,
        <= ShaderMaterialInput.OutlineWidth => ShaderValueType.Float,
        _ => ShaderValueType.Void
    };

    /// <summary>
    /// Gets the type expected by an <see cref="ShaderNodeKind.OutputSurface"/> input.
    /// </summary>
    public static ShaderValueType SurfaceFieldType(ShaderSurfaceField field) => field switch
    {
        ShaderSurfaceField.BaseColor or ShaderSurfaceField.Normal or ShaderSurfaceField.Emissive or
        ShaderSurfaceField.ShadeColor or ShaderSurfaceField.RimColor => ShaderValueType.Float3,
        _ => ShaderValueType.Float
    };

    /// <summary>
    /// Infers the result type of a node from the types of its inputs.
    /// </summary>
    /// <param name="node">The node to check.</param>
    /// <param name="inputTypes">The types of the connected inputs, in input order (<see cref="ShaderValueType.Void"/> for unconnected inputs).</param>
    /// <param name="error">Receives a description of the type error, if any.</param>
    /// <returns>The inferred type, or <see cref="ShaderValueType.Void"/> when <paramref name="error"/> is set (OutputSurface also yields Void).</returns>
    public static ShaderValueType Infer(in ShaderNode node, ReadOnlySpan<ShaderValueType> inputTypes, out string? error)
    {
        error = null;
        switch (node.Kind)
        {
            case ShaderNodeKind.Constant:
                return Arity(inputTypes, 0, ref error) && Width(node.ValueType) > 0 ? node.ValueType : Fail("constants must be numeric", ref error);
            case ShaderNodeKind.Parameter:
                return Arity(inputTypes, 0, ref error) && (Width(node.ValueType) > 0 || node.ValueType == ShaderValueType.Texture2D)
                    ? node.ValueType
                    : Fail("parameters must be numeric or Texture2D", ref error);
            case ShaderNodeKind.MaterialInput:
                {
                    if (!Arity(inputTypes, 0, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    ShaderValueType t = node.Payload <= (uint)ShaderMaterialInput.OutlineWidth
                    ? MaterialInputType((ShaderMaterialInput)node.Payload)
                    : ShaderValueType.Void;
                    return t != ShaderValueType.Void ? t : Fail($"unknown material input {node.Payload}", ref error);
                }
            case ShaderNodeKind.Time:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float : ShaderValueType.Void;
            case ShaderNodeKind.WorldPos:
            case ShaderNodeKind.WorldNormal:
            case ShaderNodeKind.ViewDir:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float3 : ShaderValueType.Void;
            case ShaderNodeKind.Uv0:
            case ShaderNodeKind.AffineUv0:
            case ShaderNodeKind.Uv1:
            case ShaderNodeKind.ScreenUv:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float2 : ShaderValueType.Void;
            case ShaderNodeKind.FragmentDepth:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float : ShaderValueType.Void;
            case ShaderNodeKind.SampleSceneDepth:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float2 ? ShaderValueType.Float
                    : Fail("SampleSceneDepth expects Float2 screen coordinates", ref error);
            case ShaderNodeKind.SceneColor:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float3 : ShaderValueType.Void;
            case ShaderNodeKind.SceneDepth:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float : ShaderValueType.Void;
            case ShaderNodeKind.ScreenResolution:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float2 : ShaderValueType.Void;
            case ShaderNodeKind.LocalLightsPbr:
            case ShaderNodeKind.LocalLightsToon:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float3 : ShaderValueType.Void;
            case ShaderNodeKind.VertexColor:
                return Arity(inputTypes, 0, ref error) ? ShaderValueType.Float4 : ShaderValueType.Void;
            case ShaderNodeKind.LightingInput:
                if (!Arity(inputTypes, 0, ref error))
                {
                    return ShaderValueType.Void;
                }

                return node.Payload switch
                {
                    (uint)ShaderLightingInput.ShadowFactor or
                    (uint)ShaderLightingInput.SurfaceRoughness or
                    (uint)ShaderLightingInput.SurfaceMetallic or
                    (uint)ShaderLightingInput.SurfaceOcclusion => ShaderValueType.Float,
                    <= (uint)ShaderLightingInput.SurfaceEmissive => ShaderValueType.Float3,
                    _ => Fail($"unknown lighting input {node.Payload}", ref error)
                };

            case ShaderNodeKind.SampleTexture:
            case ShaderNodeKind.SampleThreePoint:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Texture2D && inputTypes[1] == ShaderValueType.Float2
                    ? ShaderValueType.Float4
                    : Fail($"SampleTexture expects (Texture2D, Float2) but received ({inputTypes[0]}, {inputTypes[1]})", ref error);

            case ShaderNodeKind.Add:
            case ShaderNodeKind.Sub:
            case ShaderNodeKind.Mul:
            case ShaderNodeKind.Div:
            case ShaderNodeKind.Min:
            case ShaderNodeKind.Max:
            case ShaderNodeKind.Step:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return Broadcast(node.Kind, inputTypes[0], inputTypes[1], ref error);

            case ShaderNodeKind.Lerp:
                {
                    if (!Arity(inputTypes, 3, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    ShaderValueType t = Broadcast(node.Kind, inputTypes[0], inputTypes[1], ref error);
                    return t == ShaderValueType.Void ? t : ScalarOrSame(node.Kind, t, inputTypes[2], ref error);
                }
            case ShaderNodeKind.Clamp:
                {
                    if (!Arity(inputTypes, 3, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    ShaderValueType t = Numeric(node.Kind, inputTypes[0], ref error);
                    if (t == ShaderValueType.Void)
                    {
                        return t;
                    }

                    t = ScalarOrSame(node.Kind, t, inputTypes[1], ref error);
                    return t == ShaderValueType.Void ? t : ScalarOrSame(node.Kind, t, inputTypes[2], ref error);
                }
            case ShaderNodeKind.Smoothstep:
                {
                    if (!Arity(inputTypes, 3, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    ShaderValueType t = Numeric(node.Kind, inputTypes[2], ref error);
                    if (t == ShaderValueType.Void)
                    {
                        return t;
                    }

                    t = ScalarOrSame(node.Kind, t, inputTypes[0], ref error);
                    return t == ShaderValueType.Void ? t : ScalarOrSame(node.Kind, t, inputTypes[1], ref error);
                }
            case ShaderNodeKind.Pow:
                {
                    if (!Arity(inputTypes, 2, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    ShaderValueType t = Numeric(node.Kind, inputTypes[0], ref error);
                    return t == ShaderValueType.Void ? t : ScalarOrSame(node.Kind, t, inputTypes[1], ref error);
                }

            case ShaderNodeKind.Saturate:
            case ShaderNodeKind.Sin:
            case ShaderNodeKind.Cos:
            case ShaderNodeKind.Abs:
            case ShaderNodeKind.Floor:
            case ShaderNodeKind.Frac:
            case ShaderNodeKind.Negate:
            case ShaderNodeKind.OneMinus:
            case ShaderNodeKind.Sqrt:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return Numeric(node.Kind, inputTypes[0], ref error);
            case ShaderNodeKind.Saturation:
            case ShaderNodeKind.Contrast:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 && inputTypes[1] == ShaderValueType.Float
                    ? ShaderValueType.Float3
                    : Fail($"{node.Kind} expects (Float3, Float)", ref error);

            case ShaderNodeKind.Normalize:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return Width(inputTypes[0]) >= 2 ? inputTypes[0] : Fail($"Normalize expects a vector but received {inputTypes[0]}", ref error);
            case ShaderNodeKind.Length:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return Width(inputTypes[0]) > 0 ? ShaderValueType.Float : Fail($"Length expects a numeric value but received {inputTypes[0]}", ref error);
            case ShaderNodeKind.Dot:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return Width(inputTypes[0]) >= 2 && inputTypes[0] == inputTypes[1]
                    ? ShaderValueType.Float
                    : Fail($"Dot expects two vectors of the same type but received ({inputTypes[0]}, {inputTypes[1]})", ref error);
            case ShaderNodeKind.Cross:
            case ShaderNodeKind.Reflect:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 && inputTypes[1] == ShaderValueType.Float3
                    ? ShaderValueType.Float3
                    : Fail($"{node.Kind} expects (Float3, Float3) but received ({inputTypes[0]}, {inputTypes[1]})", ref error);
            case ShaderNodeKind.Refract:
                if (!Arity(inputTypes, 3, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 && inputTypes[1] == ShaderValueType.Float3 && inputTypes[2] == ShaderValueType.Float
                    ? ShaderValueType.Float3
                    : Fail("Refract expects (Float3, Float3, Float)", ref error);

            case ShaderNodeKind.Fresnel:
                if (!Arity(inputTypes, 3, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 && inputTypes[1] == ShaderValueType.Float3 && inputTypes[2] == ShaderValueType.Float
                    ? ShaderValueType.Float
                    : Fail("Fresnel expects (Float3, Float3, Float)", ref error);
            case ShaderNodeKind.ThinFilm:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float && inputTypes[1] == ShaderValueType.Float
                    ? ShaderValueType.Float3
                    : Fail("ThinFilm expects (Float, Float)", ref error);
            case ShaderNodeKind.Noise3D:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 ? ShaderValueType.Float : Fail("Noise3D expects a Float3 position", ref error);
            case ShaderNodeKind.Fbm3D:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                if (node.Payload is < 1 or > 8)
                {
                    return Fail("Fbm3D octave count must be between 1 and 8", ref error);
                }

                return inputTypes[0] == ShaderValueType.Float3 ? ShaderValueType.Float : Fail("Fbm3D expects a Float3 position", ref error);
            case ShaderNodeKind.NormalMap:
                if (!Arity(inputTypes, 3, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Texture2D && inputTypes[1] == ShaderValueType.Float2 && inputTypes[2] == ShaderValueType.Float
                    ? ShaderValueType.Float3
                    : Fail("NormalMap expects (Texture2D, Float2, Float)", ref error);

            case ShaderNodeKind.Swizzle:
                {
                    if (!Arity(inputTypes, 1, ref error))
                    {
                        return ShaderValueType.Void;
                    }

                    int sourceWidth = Width(inputTypes[0]);
                    int count = ShaderNode.GetSwizzleLength(node.Payload);
                    if (sourceWidth == 0 || count is < 1 or > 4)
                    {
                        return Fail("Swizzle requires a numeric input and one to four components", ref error);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        if (ShaderNode.GetSwizzleComponent(node.Payload, i) >= sourceWidth)
                        {
                            return Fail($"Swizzle selects component {ShaderNode.GetSwizzleComponent(node.Payload, i)} of a {inputTypes[0]} value", ref error);
                        }
                    }
                    return FromWidth(count);
                }
            case ShaderNodeKind.Construct:
                {
                    if (inputTypes.Length is < 1 or > 4)
                    {
                        return Fail("Construct requires one to four inputs", ref error);
                    }
                    int total = 0;
                    foreach (ShaderValueType t in inputTypes)
                    {
                        int w = Width(t);
                        if (w == 0)
                        {
                            return Fail($"Construct inputs must be numeric but received {t}", ref error);
                        }

                        total += w;
                    }
                    return total <= 4 ? FromWidth(total) : Fail($"Construct produces {total} components; at most 4 are allowed", ref error);
                }

            case ShaderNodeKind.OutputSurface:
                if (!Arity(inputTypes, ShaderGraph.SurfaceFieldCount, ref error))
                {
                    return ShaderValueType.Void;
                }

                for (int f = 0; f < inputTypes.Length; f++)
                {
                    ShaderValueType actual = inputTypes[f];
                    if (actual == ShaderValueType.Void)
                    {
                        continue;
                    }

                    ShaderValueType expected = SurfaceFieldType((ShaderSurfaceField)f);
                    if (actual != expected && actual != ShaderValueType.Float)
                    {
                        return Fail($"surface field {(ShaderSurfaceField)f} expects {expected} but received {actual}", ref error);
                    }
                }
                return ShaderValueType.Void;
            case ShaderNodeKind.OutputColor:
                if (!Arity(inputTypes, 1, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3
                    ? ShaderValueType.Void
                    : Fail("OutputColor expects a Float3 color", ref error);

            case ShaderNodeKind.OutputLighting:
                if (!Arity(inputTypes, 2, ref error))
                {
                    return ShaderValueType.Void;
                }

                return inputTypes[0] == ShaderValueType.Float3 && inputTypes[1] == ShaderValueType.Float3
                    ? ShaderValueType.Void : Fail("OutputLighting expects two Float3 radiance expressions", ref error);

            default:
                return Fail($"unsupported node kind {node.Kind}", ref error);
        }
    }

    private static bool Arity(ReadOnlySpan<ShaderValueType> inputs, int expected, ref string? error)
    {
        if (inputs.Length == expected)
        {
            return true;
        }

        error = $"expected {expected} inputs but found {inputs.Length}";
        return false;
    }

    private static ShaderValueType Fail(string message, ref string? error)
    {
        error = message;
        return ShaderValueType.Void;
    }

    private static ShaderValueType Numeric(ShaderNodeKind kind, ShaderValueType t, ref string? error) =>
        Width(t) > 0 ? t : Fail($"{kind} expects a numeric value but received {t}", ref error);

    private static ShaderValueType Broadcast(ShaderNodeKind kind, ShaderValueType a, ShaderValueType b, ref string? error)
    {
        if (Width(a) == 0 || Width(b) == 0)
        {
            return Fail($"{kind} expects numeric operands but received ({a}, {b})", ref error);
        }

        if (a == b)
        {
            return a;
        }

        if (a == ShaderValueType.Float)
        {
            return b;
        }

        if (b == ShaderValueType.Float)
        {
            return a;
        }

        return Fail($"{kind} cannot combine {a} with {b}", ref error);
    }

    private static ShaderValueType ScalarOrSame(ShaderNodeKind kind, ShaderValueType result, ShaderValueType operand, ref string? error) =>
        operand == result || operand == ShaderValueType.Float
            ? result
            : Fail($"{kind} operand of type {operand} must be Float or {result}", ref error);
}
