using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Shaders.Generator
{
    internal sealed partial class FunctionEmitter
    {
        // ================================================================ expressions

        private string Translate(IOperation op)
        {
            if (op.ConstantValue.HasValue && !IsNamedConstant(op))
            {
                return FormatConstant(_m, op.ConstantValue.Value, TypeOf(op), op.Syntax.GetLocation());
            }

            switch (op)
            {
                case ILocalReferenceOperation local:
                    if (local.IsDeclaration)
                    {
                        return OutTarget(op);
                    }

                    if (_aliases.TryGetValue(local.Local, out string? alias))
                    {
                        return alias;
                    }

                    if (_names.TryGetValue(local.Local, out string? localName))
                    {
                        return localName;
                    }

                    Unsupported("The local '" + local.Local.Name + "' is not declared in translated shader code", op);
                    return "error";
                case IParameterReferenceOperation parameter:
                    string parameterName = _names.TryGetValue(parameter.Parameter, out string? p) ? p : ReservedNames.Mangle(parameter.Parameter.Name, _m.Language);
                    return _pointerParams.Contains(parameter.Parameter) ? "(*" + parameterName + ")" : parameterName;
                case IFieldReferenceOperation field:
                    return FieldText(field);
                case IPropertyReferenceOperation property:
                    return PropertyText(property);
                case IBinaryOperation binary:
                    return BinaryText(binary);
                case IUnaryOperation unary:
                    return UnaryText(unary);
                case IConversionOperation conversion:
                    return ConversionText(conversion);
                case IConditionalOperation conditional when conditional.WhenFalse is not null:
                    return TernaryText(conditional);
                case IInvocationOperation invocation:
                    return InvocationText(invocation);
                case IObjectCreationOperation creation:
                    return CreationText(creation);
                case IDefaultValueOperation:
                    return Zero(TypeOf(op), op);
                case IDeclarationExpressionOperation:
                    return OutTarget(op);
                case IParenthesizedOperation parenthesized:
                    return Translate(parenthesized.Operand);
                case IArrayElementReferenceOperation { ArrayReference: ILocalReferenceOperation localArray } access when access.Indices.Length == 1:
                    return Translate(localArray) + "[" + Translate(access.Indices[0]) + "]";
                case IArrayCreationOperation:
                    Unsupported("Arrays cannot be allocated in shader code (heap allocation); use stackalloc with Span<T>", op);
                    return "error";
                case ILiteralOperation:
                    Unsupported("This literal type is not supported in shader code", op);
                    return "error";
                case IInterpolatedStringOperation:
                    Unsupported("Strings are not supported in shader code (heap allocation)", op);
                    return "error";
                case IAnonymousFunctionOperation:
                case IDelegateCreationOperation:
                    Unsupported("Lambdas and delegates are not supported in shader code (heap allocation)", op);
                    return "error";
                case IInstanceReferenceOperation:
                    Unsupported("Instance members cannot be used in shader code; shader classes are static", op);
                    return "error";
                default:
                    Unsupported("The expression '" + Short(op) + "' is not supported in shader code", op);
                    return "error";
            }
        }

        private bool IsNamedConstant(IOperation op)
        {
            if (op is ILocalReferenceOperation { Local.IsConst: true } local)
            {
                return _names.ContainsKey(local.Local);
            }

            return op is IFieldReferenceOperation { Field.IsConst: true } field && Ctx.IsShaderCodeContainer(field.Field.ContainingType)
                && Ctx.Classify(field.Field.Type).IsScalar;
        }

        internal static string FormatConstant(ShaderEmitter m, object? value, ShaderType type, Location? location)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.Bool when value is bool b:
                    return b ? "true" : "false";
                case ShaderTypeKind.Float when value is not null && value is not bool:
                    float f = Convert.ToSingle(value, CultureInfo.InvariantCulture);
                    if (float.IsNaN(f) || float.IsInfinity(f))
                    {
                        m.Unsupported("NaN and infinity constants are not supported in shader code", location);
                        return "0.0";
                    }

                    string text = f.ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
                    if (text.IndexOf('.') < 0 && text.IndexOf('e') < 0)
                    {
                        text += ".0";
                    }

                    return text;
                case ShaderTypeKind.Int when value is not null && value is not bool:
                    int i = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    return i == int.MinValue ? "(-2147483647 - 1)" : i.ToString(CultureInfo.InvariantCulture);
                case ShaderTypeKind.UInt when value is not null && value is not bool:
                    uint u = unchecked((uint)Convert.ToInt64(value, CultureInfo.InvariantCulture));
                    return u > 0xFFFF ? "0x" + u.ToString("X", CultureInfo.InvariantCulture) + "u" : u.ToString(CultureInfo.InvariantCulture) + "u";
                case ShaderTypeKind.ULong when value is not null && value is not bool:
                    ulong ul = Convert.ToUInt64(value, CultureInfo.InvariantCulture);
                    m.UsesInt64 = true;
                    if (m.IsWgsl)
                    {
                        m.WgslUnsupported("64-bit integers (ulong) are not supported in WGSL", location);
                        return ((uint)ul).ToString(CultureInfo.InvariantCulture) + "u";
                    }

                    if (ul <= uint.MaxValue)
                    {
                        return "uint64_t(" + ul.ToString(CultureInfo.InvariantCulture) + "u)";
                    }

                    return "((uint64_t(" + (ul >> 32).ToString(CultureInfo.InvariantCulture) + "u) << 32) | uint64_t(" + (ul & 0xFFFFFFFFUL).ToString(CultureInfo.InvariantCulture) + "u))";
                default:
                    m.Unsupported("Constants of type '" + type.Symbol.ToDisplayString() + "' are not supported in shader code", location);
                    return "0";
            }
        }

        private string Zero(ShaderType type, IOperation op)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.Bool:
                    return "false";
                case ShaderTypeKind.Float:
                    return "0.0";
                case ShaderTypeKind.Int:
                    return "0";
                case ShaderTypeKind.UInt:
                    return "0u";
                case ShaderTypeKind.ULong:
                    return FormatConstant(_m, 0UL, type, op.Syntax.GetLocation());
                case ShaderTypeKind.Vector:
                case ShaderTypeKind.Matrix:
                case ShaderTypeKind.Struct:
                    string name = TypeName(type, op);
                    return IsHlsl ? "((" + name + ")0)" : name + "()";
                default:
                    Unsupported("A default value of type '" + type.Symbol.ToDisplayString() + "' is not supported in shader code", op);
                    return "error";
            }
        }

        /// <summary>Wraps text in parentheses unless it is already a primary expression.</summary>
        private static string Paren(string text) => IsPrimary(text) ? text : "(" + text + ")";

        private static bool IsPrimary(string text)
        {
            if (text.Length == 0 || text[0] is '-' or '!' or '~' or '&' or '*')
            {
                return false;
            }

            int depth = 0;
            foreach (char c in text)
            {
                switch (c)
                {
                    case '(':
                    case '[':
                        depth++;
                        break;
                    case ')':
                    case ']':
                        depth--;
                        break;
                    case ' ':
                        if (depth == 0)
                        {
                            return false;
                        }

                        break;
                }
            }

            return true;
        }

        private string FieldText(IFieldReferenceOperation field)
        {
            IFieldSymbol symbol = field.Field;
            if (symbol.IsStatic)
            {
                if (symbol.IsConst && symbol.HasConstantValue && !Ctx.IsShaderCodeContainer(symbol.ContainingType))
                {
                    return FormatConstant(_m, symbol.ConstantValue, TypeOf(field), field.Syntax.GetLocation());
                }

                GlobalInfo? global = _m.RequestGlobal(symbol, field.Syntax.GetLocation());
                if (global is null)
                {
                    return "error";
                }

                if (global.Kind == GlobalKind.ConstantBuffer && IsHlsl)
                {
                    Unsupported("A constant buffer cannot be used as a whole value in HLSL; access its fields individually", field);
                }

                return global.Name;
            }

            IOperation? instance = field.Instance;
            if (instance is null || instance is IInstanceReferenceOperation)
            {
                Unsupported("Instance fields must be accessed through a struct value", field);
                return "error";
            }

            if (instance is IFieldReferenceOperation { Field.IsStatic: true } owner)
            {
                GlobalInfo? global = _m.RequestGlobal(owner.Field, owner.Syntax.GetLocation());
                if (global is { Kind: GlobalKind.ConstantBuffer } && IsHlsl)
                {
                    return global.Members.TryGetValue(symbol.OriginalDefinition, out string? member) ? member : "error";
                }
            }

            ShaderType ownerType = TypeOf(instance);
            string instanceText = Paren(Translate(instance));
            if (ownerType.Kind == ShaderTypeKind.Vector)
            {
                return instanceText + "." + symbol.Name;
            }

            return instanceText + "." + _m.FieldName(symbol);
        }

        private string PropertyText(IPropertyReferenceOperation property)
        {
            IPropertySymbol symbol = property.Property;
            if (symbol.IsStatic)
            {
                ShaderType owner = Ctx.Classify(symbol.ContainingType);
                if (owner.Kind == ShaderTypeKind.Matrix && symbol.Name == "Identity")
                {
                    var values = new List<string>();
                    for (int r = 0; r < owner.Size; r++)
                    {
                        for (int c = 0; c < owner.Size; c++)
                        {
                            values.Add(r == c ? "1.0" : "0.0");
                        }
                    }

                    return TypeName(owner, property) + "(" + string.Join(", ", values) + ")";
                }

                return UnsupportedText(symbol.ToDisplayString(), property);
            }

            if (symbol.IsIndexer)
            {
                return IndexerText(property, forWrite: false);
            }

            IOperation instance = property.Instance!;
            ShaderType instanceType = TypeOf(instance);
            if (instanceType.Kind == ShaderTypeKind.Vector)
            {
                return Paren(Translate(instance)) + "." + symbol.Name;
            }

            return UnsupportedText(symbol.ToDisplayString(), property);
        }

        private string UnsupportedText(string what, IOperation op)
        {
            Unsupported("'" + what + "' cannot be used in shader code", op);
            return "error";
        }

        private string IndexerText(IPropertyReferenceOperation indexer, bool forWrite)
        {
            IOperation instance = indexer.Instance!;
            ShaderType instanceType = TypeOf(instance);
            IArgumentOperation[] args = indexer.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).ToArray();
            if (args.Length != 1)
            {
                return UnsupportedText(indexer.Property.ToDisplayString(), indexer);
            }

            string index = Translate(args[0].Value);
            string instanceText = Paren(Translate(instance));
            switch (instanceType.Kind)
            {
                case ShaderTypeKind.Matrix:
                    return IsHlsl ? instanceText + "[" + index + "]" : "transpose(" + instanceText + ")[" + index + "]";
                case ShaderTypeKind.RwStructuredBuffer:
                    if (!forWrite && IsWgsl && instance is IFieldReferenceOperation buffer && _m.AtomicFields.Contains(buffer.Field.OriginalDefinition))
                    {
                        return "atomicLoad(&" + instanceText + "[" + index + "])";
                    }

                    return instanceText + "[" + index + "]";
                case ShaderTypeKind.Vector:
                case ShaderTypeKind.StructuredBuffer:
                case ShaderTypeKind.Bindless:
                case ShaderTypeKind.Span:
                case ShaderTypeKind.FixedArray:
                    return instanceText + "[" + index + "]";
                default:
                    return UnsupportedText(indexer.Property.ToDisplayString(), indexer);
            }
        }

        private string ShiftAmount(string text, IOperation amount, ShaderType valueType)
        {
            if (IsHlsl)
            {
                return text;
            }

            string scalar = amount.ConstantValue.HasValue && amount.ConstantValue.Value is int constant
                ? constant.ToString(CultureInfo.InvariantCulture) + "u"
                : TypeOf(amount).Kind == ShaderTypeKind.UInt ? text : "u32(" + text + ")";
            return valueType.Kind == ShaderTypeKind.Vector ? "vec" + valueType.Size.ToString(CultureInfo.InvariantCulture) + "<u32>(" + scalar + ")" : scalar;
        }

        private string BinaryText(IBinaryOperation binary)
        {
            string? op = BinaryOperatorText(binary.OperatorKind);
            ShaderType left = TypeOf(binary.LeftOperand);
            ShaderType right = TypeOf(binary.RightOperand);
            if (op is null)
            {
                return UnsupportedText(Short(binary), binary);
            }

            if (op == "*" && (left.Kind == ShaderTypeKind.Matrix || right.Kind == ShaderTypeKind.Matrix) && !left.IsScalar && !right.IsScalar)
            {
                _m.Report("AIBOU030", "The * operator on matrices is component-wise in HLSL but a matrix product in WGSL; use ShaderMath.Mul(a, b) for matrix products", binary.Syntax.GetLocation());
            }

            if (op is "==" or "!=" or "<" or "<=" or ">" or ">=" && (!left.IsScalar || !right.IsScalar))
            {
                return UnsupportedText("Comparison of non-scalar values", binary);
            }

            if (op is "&&" or "||")
            {
                bool leftKnown = TryFoldCondition(binary.LeftOperand, out bool leftValue);
                bool rightKnown = TryFoldCondition(binary.RightOperand, out bool rightValue);
                if (leftKnown && rightKnown)
                {
                    return (op == "&&" ? leftValue && rightValue : leftValue || rightValue) ? "true" : "false";
                }

                if (leftKnown)
                {
                    if (op == "&&" ? !leftValue : leftValue)
                    {
                        return leftValue ? "true" : "false";
                    }

                    return Translate(binary.RightOperand);
                }

                if (rightKnown)
                {
                    if (op == "&&" ? !rightValue : rightValue)
                    {
                        return rightValue ? "true" : "false";
                    }

                    return Translate(binary.LeftOperand);
                }
            }

            string l = Translate(binary.LeftOperand);
            string r = Translate(binary.RightOperand);
            if (op is "<<" or ">>")
            {
                r = ShiftAmount(r, binary.RightOperand, left);
            }
            else if (IsWgsl && op is "&" or "|" or "^")
            {
                if (left.Kind == ShaderTypeKind.Vector && right.IsScalar)
                {
                    r = TypeName(left, binary) + "(" + r + ")";
                }
                else if (right.Kind == ShaderTypeKind.Vector && left.IsScalar)
                {
                    l = TypeName(right, binary) + "(" + l + ")";
                }
            }

            return Paren(l) + " " + op + " " + Paren(r);
        }

        private string UnaryText(IUnaryOperation unary)
        {
            string operand = Paren(Translate(unary.Operand));
            switch (unary.OperatorKind)
            {
                case UnaryOperatorKind.Minus:
                    return "-" + operand;
                case UnaryOperatorKind.Plus:
                    return operand;
                case UnaryOperatorKind.Not:
                    if (TryFoldCondition(unary.Operand, out bool value))
                    {
                        return value ? "false" : "true";
                    }

                    return "!" + operand;
                case UnaryOperatorKind.BitwiseNegation:
                    return "~" + operand;
                default:
                    return UnsupportedText(Short(unary), unary);
            }
        }

        private string ConversionText(IConversionOperation conversion)
        {
            ShaderType to = TypeOf(conversion);
            ShaderType from = TypeOf(conversion.Operand);
            string operand = Translate(conversion.Operand);
            if (SymbolEqualityComparer.Default.Equals(conversion.Type, conversion.Operand.Type))
            {
                return operand;
            }

            return ConvertText(operand, from, to, conversion);
        }

        private string ConvertText(string text, ShaderType from, ShaderType to, IOperation op)
        {
            if (to.Kind == ShaderTypeKind.Unsupported || from.Kind == ShaderTypeKind.Unsupported)
            {
                Unsupported("Conversion from '" + from.Symbol.ToDisplayString() + "' to '" + to.Symbol.ToDisplayString() + "' is not supported in shader code (only float, int, uint, ulong, bool and shader vector types are supported)", op);
                return "error";
            }

            if (to.IsScalar && from.IsScalar)
            {
                if (to.Kind == from.Kind)
                {
                    return text;
                }

                if (to.Kind == ShaderTypeKind.Bool || from.Kind == ShaderTypeKind.Bool)
                {
                    return UnsupportedText("bool conversion", op);
                }

                return TypeName(to, op) + "(" + text + ")";
            }

            if (to.Kind == ShaderTypeKind.Vector && from.IsScalar)
            {
                string scalar = from.Kind == to.Scalar ? text : ScalarConvert(text, to.Scalar, op);
                return IsHlsl ? "((" + TypeName(to, op) + ")" + Paren(scalar) + ")" : TypeName(to, op) + "(" + scalar + ")";
            }

            if (to.Kind == ShaderTypeKind.Vector && from.Kind == ShaderTypeKind.Vector && to.Size == from.Size)
            {
                return to.Scalar == from.Scalar ? text : TypeName(to, op) + "(" + text + ")";
            }

            if (to.Kind == from.Kind && SymbolEqualityComparer.Default.Equals(to.Symbol, from.Symbol))
            {
                return text;
            }

            Unsupported("Conversion from '" + from.Symbol.ToDisplayString() + "' to '" + to.Symbol.ToDisplayString() + "' is not supported in shader code", op);
            return "error";
        }

        private string ScalarConvert(string text, ShaderTypeKind to, IOperation op)
        {
            if (to == ShaderTypeKind.ULong)
            {
                _m.UsesInt64 = true;
            }

            return _m.ScalarName(to) + "(" + text + ")";
        }

        private string TernaryText(IConditionalOperation conditional)
        {
            if (TryFoldCondition(conditional.Condition, out bool value))
            {
                return Translate(value ? conditional.WhenTrue : conditional.WhenFalse!);
            }

            string condition = Translate(conditional.Condition);
            string whenTrue = Translate(conditional.WhenTrue);
            string whenFalse = Translate(conditional.WhenFalse!);
            return IsHlsl
                ? "(" + Paren(condition) + " ? " + Paren(whenTrue) + " : " + Paren(whenFalse) + ")"
                : "select(" + whenFalse + ", " + whenTrue + ", " + condition + ")";
        }

        // ================================================================ conditions

        private bool TryFoldCondition(IOperation op, out bool value)
        {
            switch (op)
            {
                case { ConstantValue: { HasValue: true, Value: bool constant } }:
                    value = constant;
                    return true;
                case IInvocationOperation invocation when IsWgsl && !_m.Preprocessed && IsType(invocation.TargetMethod.ContainingType, Ctx.ShaderDefines):
                    value = false;
                    return true;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not when TryFoldCondition(not.Operand, out bool inner):
                    value = !inner;
                    return true;
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } binary:
                    bool isAnd = binary.OperatorKind == BinaryOperatorKind.ConditionalAnd;
                    bool leftKnown = TryFoldCondition(binary.LeftOperand, out bool left);
                    bool rightKnown = TryFoldCondition(binary.RightOperand, out bool right);
                    if (leftKnown && rightKnown)
                    {
                        value = isAnd ? left && right : left || right;
                        return true;
                    }

                    if ((leftKnown && left != isAnd) || (rightKnown && right != isAnd))
                    {
                        value = !isAnd;
                        return true;
                    }

                    break;
            }

            value = false;
            return false;
        }

        private bool IsDefinedCondition(IOperation op, out string symbol, out bool negated)
        {
            negated = false;
            if (op is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not)
            {
                negated = true;
                op = not.Operand;
            }

            if (op is IInvocationOperation invocation && IsType(invocation.TargetMethod.ContainingType, Ctx.ShaderDefines)
                && invocation.TargetMethod.Name == "IsDefined" && invocation.Arguments.Length == 1
                && invocation.Arguments[0].Value.ConstantValue is { HasValue: true, Value: string name })
            {
                symbol = name;
                return true;
            }

            symbol = string.Empty;
            return false;
        }

        // ================================================================ calls

        private string InvocationText(IInvocationOperation invocation)
        {
            IMethodSymbol method = invocation.TargetMethod;
            INamedTypeSymbol containing = method.ContainingType;
            if (IsType(containing, Ctx.ShaderMath))
            {
                return IntrinsicText(invocation);
            }

            if (IsType(containing, Ctx.ShaderDefines))
            {
                Unsupported("ShaderDefines.IsDefined can only be used directly as an if condition", invocation);
                return "false";
            }

            if (IsType(containing, Ctx.GpuInterlocked))
            {
                Unsupported("GpuInterlocked operations must be used as statements", invocation);
                return "error";
            }

            ShaderType owner = Ctx.Classify(containing);
            if (owner.Kind is ShaderTypeKind.Texture2D or ShaderTypeKind.DepthTexture2D && invocation.Instance is not null)
            {
                return TextureText(invocation, owner);
            }

            if (owner.Kind == ShaderTypeKind.RwTexture2D && invocation.Instance is not null)
            {
                return RwTextureText(invocation);
            }

            IArgumentOperation[] args = SortedArguments(invocation);
            AttributeData? external = TranslationContext.GetAttribute(method, "ShaderExternAttribute");
            string name;
            if (external is not null)
            {
                int index = IsHlsl ? 0 : 1;
                name = external.ConstructorArguments.Length > index ? external.ConstructorArguments[index].Value as string ?? string.Empty : string.Empty;
                if (name.Length == 0)
                {
                    if (IsWgsl)
                    {
                        WgslUnsupported("The extern method '" + method.Name + "' has no WGSL equivalent", invocation);
                    }
                    else
                    {
                        Unsupported("The extern method '" + method.Name + "' has no HLSL equivalent", invocation);
                    }

                    return "error";
                }
            }
            else
            {
                if (invocation.Instance is not null)
                {
                    Unsupported("Instance methods cannot be called from shader code; use static methods", invocation);
                    return "error";
                }

                name = _m.RequestFunction(method, invocation.Syntax.GetLocation());
            }

            var parts = new List<string>();
            foreach (IArgumentOperation arg in args)
            {
                if (arg.Parameter?.RefKind is RefKind.Out or RefKind.Ref)
                {
                    if (IsWgsl && arg.Value is IParameterReferenceOperation pointer && _pointerParams.Contains(pointer.Parameter))
                    {
                        parts.Add(_names[pointer.Parameter]);
                        continue;
                    }

                    string target = OutTarget(arg.Value);
                    parts.Add(IsWgsl ? "&" + target : target);
                    continue;
                }

                parts.Add(Translate(arg.Value));
            }

            return name + "(" + string.Join(", ", parts) + ")";
        }

        private string TextureText(IInvocationOperation invocation, ShaderType texture)
        {
            string instance = Translate(invocation.Instance!);
            IArgumentOperation[] args = SortedArguments(invocation);
            var values = args.Select(a => Translate(a.Value)).ToList();
            string method = invocation.TargetMethod.Name;
            if (IsHlsl)
            {
                if (method == "GetDimensions")
                {
                    string helper = _m.RequestTextureDimensionsHelper(texture, invocation.Syntax.GetLocation());
                    return helper + "(" + instance + ", (uint)(" + values[0] + "))";
                }
                if (method == "GetMipLevelCount")
                {
                    string helper = _m.RequestTextureMipCountHelper(texture, invocation.Syntax.GetLocation());
                    return helper + "(" + instance + ")";
                }

                string hlslSuffix = texture.Kind == ShaderTypeKind.DepthTexture2D && method is "Load" or "Sample" or "SampleLevel" ? ".x" : string.Empty;
                return Paren(instance) + "." + method + "(" + string.Join(", ", values) + ")" + hlslSuffix;
            }

            string suffix = string.Empty;
            if (texture.Kind == ShaderTypeKind.Texture2D && texture.Element is { } element)
            {
                int size = element.Kind == ShaderTypeKind.Vector ? element.Size : 1;
                suffix = size switch { 1 => ".x", 2 => ".xy", 3 => ".xyz", _ => string.Empty };
            }

            bool depth = texture.Kind == ShaderTypeKind.DepthTexture2D;
            switch (method)
            {
                case "Sample":
                    return "textureSample(" + instance + ", " + values[0] + ", " + values[1] + ")" + suffix;
                case "SampleLevel":
                    string level = depth ? "i32(" + values[2] + ")" : values[2];
                    return "textureSampleLevel(" + instance + ", " + values[0] + ", " + values[1] + ", " + level + ")" + suffix;
                case "Load":
                    string location = Paren(values[0]);
                    return "textureLoad(" + instance + ", " + location + ".xy, " + location + ".z)" + suffix;
                case "GetDimensions":
                    return "textureDimensions(" + instance + ", " + values[0] + ")";
                case "GetMipLevelCount":
                    return "textureNumLevels(" + instance + ")";
                case "SampleCmp":
                    return "textureSampleCompare(" + instance + ", " + string.Join(", ", values) + ")";
                case "SampleCmpLevelZero":
                    return "textureSampleCompareLevel(" + instance + ", " + string.Join(", ", values) + ")";
                case "GatherRed":
                    return depth
                        ? "textureGather(" + instance + ", " + values[0] + ", " + values[1] + ")"
                        : "textureGather(0, " + instance + ", " + values[0] + ", " + values[1] + ")";
                default:
                    return UnsupportedText(invocation.TargetMethod.ToDisplayString(), invocation);
            }
        }

        private string RwTextureText(IInvocationOperation invocation)
        {
            string instance = Translate(invocation.Instance!);
            IArgumentOperation[] args = SortedArguments(invocation);
            string[] values = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                values[i] = Translate(args[i].Value);
            }

            string method = invocation.TargetMethod.Name;
            if (IsHlsl)
            {
                return method switch
                {
                    "Load" => Paren(instance) + "[" + values[0] + "]",
                    "Store" => Paren(instance) + "[" + values[0] + "] = " + values[1],
                    _ => UnsupportedText(invocation.TargetMethod.ToDisplayString(), invocation),
                };
            }

            return method switch
            {
                "Load" => "textureLoad(" + instance + ", " + values[0] + ")",
                "Store" => "textureStore(" + instance + ", " + values[0] + ", " + values[1] + ")",
                _ => UnsupportedText(invocation.TargetMethod.ToDisplayString(), invocation),
            };
        }

        private static readonly Dictionary<string, (string Hlsl, string Wgsl)> s_intrinsics = new(StringComparer.Ordinal)
        {
            ["Abs"] = ("abs", "abs"),
            ["Refract"] = ("refract", "refract"),
            ["Floor"] = ("floor", "floor"),
            ["Ceil"] = ("ceil", "ceil"),
            ["Frac"] = ("frac", "fract"),
            ["Round"] = ("round", "round"),
            ["Trunc"] = ("trunc", "trunc"),
            ["Sign"] = ("sign", "sign"),
            ["Sqrt"] = ("sqrt", "sqrt"),
            ["Rsqrt"] = ("rsqrt", "inverseSqrt"),
            ["Exp"] = ("exp", "exp"),
            ["Exp2"] = ("exp2", "exp2"),
            ["Log"] = ("log", "log"),
            ["Log2"] = ("log2", "log2"),
            ["Sin"] = ("sin", "sin"),
            ["Cos"] = ("cos", "cos"),
            ["Tan"] = ("tan", "tan"),
            ["Asin"] = ("asin", "asin"),
            ["Acos"] = ("acos", "acos"),
            ["Atan"] = ("atan", "atan"),
            ["Atan2"] = ("atan2", "atan2"),
            ["Saturate"] = ("saturate", "saturate"),
            ["Ddx"] = ("ddx", "dpdx"),
            ["Ddy"] = ("ddy", "dpdy"),
            ["Fwidth"] = ("fwidth", "fwidth"),
            ["Min"] = ("min", "min"),
            ["Max"] = ("max", "max"),
            ["Pow"] = ("pow", "pow"),
            ["Step"] = ("step", "step"),
            ["Clamp"] = ("clamp", "clamp"),
            ["Lerp"] = ("lerp", "mix"),
            ["Smoothstep"] = ("smoothstep", "smoothstep"),
            ["Mad"] = ("mad", "fma"),
            ["Dot"] = ("dot", "dot"),
            ["Length"] = ("length", "length"),
            ["Distance"] = ("distance", "distance"),
            ["Normalize"] = ("normalize", "normalize"),
            ["Reflect"] = ("reflect", "reflect"),
            ["Cross"] = ("cross", "cross"),
            ["Transpose"] = ("transpose", "transpose"),
        };

        private string IntrinsicText(IInvocationOperation invocation)
        {
            string name = invocation.TargetMethod.Name;
            IArgumentOperation[] args = SortedArguments(invocation);
            var values = args.Select(a => Translate(a.Value)).ToList();
            ShaderType result = TypeOf(invocation);
            switch (name)
            {
                case "Mul":
                    return IsHlsl ? "mul(" + values[0] + ", " + values[1] + ")" : Paren(values[0]) + " * " + Paren(values[1]);
                case "Mod":
                    return "(" + Paren(values[0]) + " - " + Paren(values[1]) + " * floor(" + Paren(values[0]) + " / " + Paren(values[1]) + "))";
                case "Select":
                    return IsHlsl
                        ? "(" + Paren(values[0]) + " ? " + Paren(values[1]) + " : " + Paren(values[2]) + ")"
                        : "select(" + values[2] + ", " + values[1] + ", " + values[0] + ")";
                case "NonUniform":
                    return IsHlsl ? "NonUniformResourceIndex(" + values[0] + ")" : values[0];
                case "AsFloat":
                case "AsUInt":
                case "AsInt":
                    if (IsHlsl)
                    {
                        return (name == "AsFloat" ? "asfloat" : name == "AsUInt" ? "asuint" : "asint") + "(" + values[0] + ")";
                    }

                    return "bitcast<" + TypeName(result, invocation) + ">(" + values[0] + ")";
                case "Discard":
                    Unsupported("ShaderMath.Discard() must be used as a statement", invocation);
                    return "error";
                case "DispatchMesh":
                case "SetMeshOutputCounts":
                    _m.UsesMeshShaders = true;
                    if (IsWgsl)
                    {
                        _m.WgslUnsupported("Mesh shader intrinsics are not supported in WGSL", invocation.Syntax.GetLocation());
                        return "error";
                    }

                    return name + "(" + string.Join(", ", values) + ")";
                case "WaveActiveCountBits":
                case "WavePrefixCountBits":
                case "WaveIsFirstLane":
                case "WaveReadLaneFirst":
                    _m.UsesWaveOperations = true;
                    if (IsWgsl)
                    {
                        _m.WgslUnsupported("Wave intrinsics are not supported in WGSL", invocation.Syntax.GetLocation());
                        return "error";
                    }

                    return name + "(" + string.Join(", ", values) + ")";
                case "TraceShadowRay":
                    return _m.RequestTraceShadowRayHelper() + "(" + string.Join(", ", values) + ")";
                case "TraceClosestHitRay":
                    return _m.RequestTraceClosestHitRayHelper(invocation.TargetMethod.ReturnType, invocation.Syntax.GetLocation()) + "(" + string.Join(", ", values) + ")";
            }

            if (!s_intrinsics.TryGetValue(name, out (string Hlsl, string Wgsl) mapping))
            {
                return UnsupportedText("ShaderMath." + name, invocation);
            }

            if (IsWgsl && result.Kind == ShaderTypeKind.Vector)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (i == 2 && name is "Lerp" or "Refract")
                    {
                        continue;
                    }

                    ShaderType argType = TypeOf(args[i].Value);
                    if (argType.IsScalar)
                    {
                        values[i] = "vec" + result.Size.ToString(CultureInfo.InvariantCulture) + "<" + _m.ScalarName(argType.Kind) + ">(" + values[i] + ")";
                    }
                }
            }

            return (IsHlsl ? mapping.Hlsl : mapping.Wgsl) + "(" + string.Join(", ", values) + ")";
        }

        private string CreationText(IObjectCreationOperation creation)
        {
            ShaderType type = TypeOf(creation);
            if (creation.Type is { IsReferenceType: true })
            {
                Unsupported("Class instances cannot be allocated in shader code (heap allocation)", creation);
                return "error";
            }

            IArgumentOperation[] args = creation.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).ToArray();
            switch (type.Kind)
            {
                case ShaderTypeKind.Vector:
                    return VectorConstruct(type, args, creation);
                case ShaderTypeKind.Matrix:
                    return MatrixConstruct(type, args, creation);
                case ShaderTypeKind.Struct:
                    if (args.Length > 0)
                    {
                        Unsupported("Struct constructors with arguments are not supported in shader code; use an object initializer", creation);
                        return "error";
                    }

                    if (creation.Initializer is null)
                    {
                        return Zero(type, creation);
                    }

                    string temp = Temp();
                    string typeName = TypeName(type, creation);
                    _pre.Add(IsHlsl ? typeName + " " + temp + " = " + Zero(type, creation) + ";" : "var " + temp + " : " + typeName + " = " + Zero(type, creation) + ";");
                    foreach (IOperation member in creation.Initializer.Initializers)
                    {
                        if (member is ISimpleAssignmentOperation { Target: IFieldReferenceOperation field } assignment)
                        {
                            _pre.Add(temp + "." + _m.FieldName(field.Field) + " = " + Translate(assignment.Value) + ";");
                        }
                        else
                        {
                            Unsupported("Only field assignments are supported in shader object initializers", member);
                        }
                    }

                    return temp;
                default:
                    Unsupported("The type '" + (creation.Type?.ToDisplayString() ?? "?") + "' cannot be constructed in shader code", creation);
                    return "error";
            }
        }

        private string VectorConstruct(ShaderType type, IArgumentOperation[] args, IOperation op)
        {
            string name = TypeName(type, op);
            if (args.Length == 0)
            {
                return Zero(type, op);
            }

            var values = args.Select(a => Translate(a.Value)).ToList();
            if (args.Length == 1 && TypeOf(args[0].Value).IsScalar)
            {
                return IsHlsl ? "((" + name + ")" + Paren(values[0]) + ")" : name + "(" + values[0] + ")";
            }

            return name + "(" + string.Join(", ", values) + ")";
        }

        private string MatrixConstruct(ShaderType type, IArgumentOperation[] args, IOperation op)
        {
            string name = TypeName(type, op);
            int n = type.Size;
            if (args.Length == 0)
            {
                return Zero(type, op);
            }

            var values = args.Select(a => Translate(a.Value)).ToList();
            if (args.Length == 1)
            {
                if (IsHlsl)
                {
                    return "((" + name + ")" + Paren(values[0]) + ")";
                }

                return name + "(" + string.Join(", ", Enumerable.Repeat(values[0], n * n)) + ")";
            }

            if (args.Length == n)
            {
                return IsHlsl ? name + "(" + string.Join(", ", values) + ")" : "transpose(" + name + "(" + string.Join(", ", values) + "))";
            }

            if (args.Length == n * n)
            {
                if (IsHlsl)
                {
                    return name + "(" + string.Join(", ", values) + ")";
                }

                var columnMajor = new List<string>();
                for (int c = 0; c < n; c++)
                {
                    for (int r = 0; r < n; r++)
                    {
                        columnMajor.Add(values[(r * n) + c]);
                    }
                }

                return name + "(" + string.Join(", ", columnMajor) + ")";
            }

            return UnsupportedText("This matrix constructor", op);
        }
    }
}
