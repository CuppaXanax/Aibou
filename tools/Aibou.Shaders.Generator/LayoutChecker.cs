using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Verifies that the C# sequential layout of a constant buffer struct matches HLSL and WGSL uniform layouts.
    /// </summary>
    internal static class LayoutChecker
    {
        private readonly struct Layout
        {
            public Layout(int size, int align)
            {
                Size = size;
                Align = align;
            }

            public int Size { get; }

            public int Align { get; }
        }

        public static void Check(ShaderEmitter emitter, ITypeSymbol structType, Location? location)
        {
            TranslationContext context = emitter.Context;
            int csharpOffset = 0;
            int csharpAlign = 1;
            int hlslOffset = 0;
            int wgslOffset = 0;
            int wgslAlign = 16;
            foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(structType))
            {
                ShaderType type = context.Classify(field.Type);
                Location? fieldLocation = field.Locations.FirstOrDefault() ?? location;
                if (type.Kind == ShaderTypeKind.Bool)
                {
                    Report(context, "The constant buffer field '" + structType.Name + "." + field.Name + "' is a bool, which is 1 byte in C# but 4 bytes in HLSL and WGSL; use uint instead", fieldLocation);
                    return;
                }

                int length = 1;
                bool isArray = type.Kind == ShaderTypeKind.FixedArray;
                if (isArray)
                {
                    length = ShaderEmitter.ArrayLength(field);
                    type = type.Element!;
                    Layout? element = CSharpLayout(context, type);
                    if (length <= 0 || element is null)
                    {
                        return;
                    }

                    if (element.Value.Size % 16 != 0 || WgslLayout(context, type).Size != element.Value.Size || HlslSize(context, type) != element.Value.Size)
                    {
                        Report(context, "The constant buffer array '" + structType.Name + "." + field.Name + "' has an element size that is not a multiple of 16 bytes, so HLSL and WGSL array strides differ from C#; use Float4-sized elements", fieldLocation);
                        return;
                    }
                }

                Layout? cs = CSharpLayout(context, type);
                if (cs is null)
                {
                    return;
                }

                cs = new Layout(cs.Value.Size * length, cs.Value.Align);
                csharpOffset = RoundUp(csharpOffset, cs.Value.Align);
                csharpAlign = Math.Max(csharpAlign, cs.Value.Align);
                if (emitter.IsHlsl)
                {
                    int size = HlslSize(context, type) * length;
                    bool startsRegister = type.Kind is ShaderTypeKind.Matrix or ShaderTypeKind.Struct || isArray;
                    if (startsRegister || (hlslOffset / 16 != (hlslOffset + Math.Min(size, 16) - 1) / 16))
                    {
                        hlslOffset = RoundUp(hlslOffset, 16);
                    }

                    if (hlslOffset != csharpOffset)
                    {
                        Mismatch(context, structType, field, "HLSL constant buffer packing", csharpOffset, hlslOffset, fieldLocation);
                        return;
                    }

                    hlslOffset += size;
                    if (type.Kind == ShaderTypeKind.Struct || isArray)
                    {
                        hlslOffset = RoundUp(hlslOffset, 16);
                    }
                }
                else
                {
                    Layout wgsl = WgslLayout(context, type);
                    wgsl = new Layout(wgsl.Size * length, isArray ? 16 : wgsl.Align);
                    wgslOffset = RoundUp(wgslOffset, wgsl.Align);
                    wgslAlign = Math.Max(wgslAlign, wgsl.Align);
                    if (wgslOffset != csharpOffset || wgsl.Size != cs.Value.Size)
                    {
                        Mismatch(context, structType, field, "WGSL uniform layout", csharpOffset, wgslOffset, fieldLocation);
                        return;
                    }

                    wgslOffset += wgsl.Size;
                }

                csharpOffset += cs.Value.Size;
            }

            int csharpSize = RoundUp(csharpOffset, csharpAlign);
            if (emitter.IsWgsl)
            {
                int wgslSize = RoundUp(wgslOffset, wgslAlign);
                if (wgslSize != csharpSize)
                {
                    Report(context, "The constant buffer '" + structType.Name + "' is " + csharpSize.ToString(CultureInfo.InvariantCulture)
                        + " bytes in C# but " + wgslSize.ToString(CultureInfo.InvariantCulture)
                        + " bytes under WGSL uniform layout rules; add trailing padding fields so the size is a multiple of 16", location);
                }
            }
        }

        public static int? CSharpSize(TranslationContext context, ITypeSymbol type)
        {
            Layout? layout = CSharpLayout(context, context.Classify(type));
            return layout?.Size;
        }

        public static string? Fingerprint(TranslationContext context, ITypeSymbol structType)
        {
            var layout = new StringBuilder();
            if (!AppendFields(context, structType, string.Empty, 0, layout))
            {
                return null;
            }

            using SHA256 sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(layout.ToString()));
            var result = new StringBuilder("sha256:");
            foreach (byte value in hash)
            {
                result.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            }

            return result.ToString();
        }

        private static bool AppendFields(
            TranslationContext context,
            ITypeSymbol structType,
            string prefix,
            int baseOffset,
            StringBuilder layout)
        {
            int offset = 0;
            foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(structType))
            {
                ShaderType type = context.Classify(field.Type);
                int length = type.Kind == ShaderTypeKind.FixedArray ? ShaderEmitter.ArrayLength(field) : 1;
                if (type.Kind == ShaderTypeKind.FixedArray)
                {
                    type = type.Element!;
                }

                Layout? fieldLayout = CSharpLayout(context, type);
                if (fieldLayout is null || length < 1)
                {
                    return false;
                }

                offset = RoundUp(offset, fieldLayout.Value.Align);
                int fieldOffset = baseOffset + offset;
                string name = prefix.Length == 0 ? field.Name : prefix + "." + field.Name;
                if (type.Kind == ShaderTypeKind.Struct && length == 1)
                {
                    if (!AppendFields(context, type.Symbol, name, fieldOffset, layout))
                    {
                        return false;
                    }
                }
                else
                {
                    layout.Append(name).Append('@').Append(fieldOffset.ToString(CultureInfo.InvariantCulture))
                        .Append(':').Append((fieldLayout.Value.Size * length).ToString(CultureInfo.InvariantCulture))
                        .Append(':').Append(field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Append(';');
                }

                offset += fieldLayout.Value.Size * length;
            }

            return true;
        }

        private static void Mismatch(TranslationContext context, ITypeSymbol structType, IFieldSymbol field, string rules, int csharp, int shader, Location? location)
        {
            Report(context, "The constant buffer field '" + structType.Name + "." + field.Name + "' is at C# offset " + csharp.ToString(CultureInfo.InvariantCulture)
                + " but " + rules + " places it at offset " + shader.ToString(CultureInfo.InvariantCulture) + "; add explicit padding fields", location);
        }

        private static void Report(TranslationContext context, string message, Location? location) => context.Report("AIBOU021", message, location);

        private static int RoundUp(int value, int align) => align <= 1 ? value : (value + align - 1) / align * align;

        private static Layout? CSharpLayout(TranslationContext context, ShaderType type)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.Float:
                case ShaderTypeKind.Int:
                case ShaderTypeKind.UInt:
                    return new Layout(4, 4);
                case ShaderTypeKind.ULong:
                    return new Layout(8, 8);
                case ShaderTypeKind.Vector:
                    return new Layout(4 * type.Size, 4);
                case ShaderTypeKind.Matrix:
                    return new Layout(4 * type.Size * type.Size, 4);
                case ShaderTypeKind.Struct:
                    int offset = 0;
                    int align = 1;
                    foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(type.Symbol))
                    {
                        ShaderType innerType = context.Classify(field.Type);
                        int length = 1;
                        if (innerType.Kind == ShaderTypeKind.FixedArray)
                        {
                            length = ShaderEmitter.ArrayLength(field);
                            innerType = innerType.Element!;
                        }

                        Layout? inner = CSharpLayout(context, innerType);
                        if (inner is null)
                        {
                            return null;
                        }

                        offset = RoundUp(offset, inner.Value.Align) + (inner.Value.Size * length);
                        align = Math.Max(align, inner.Value.Align);
                    }

                    return new Layout(RoundUp(offset, align), align);
                default:
                    return null;
            }
        }

        private static int HlslSize(TranslationContext context, ShaderType type)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.ULong:
                    return 8;
                case ShaderTypeKind.Vector:
                    return 4 * type.Size;
                case ShaderTypeKind.Matrix:
                    return (16 * (type.Size - 1)) + (4 * type.Size);
                case ShaderTypeKind.Struct:
                    int offset = 0;
                    foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(type.Symbol))
                    {
                        ShaderType inner = context.Classify(field.Type);
                        int size = HlslSize(context, inner);
                        if (inner.Kind is ShaderTypeKind.Matrix or ShaderTypeKind.Struct || offset / 16 != (offset + Math.Min(size, 16) - 1) / 16)
                        {
                            offset = RoundUp(offset, 16);
                        }

                        offset += size;
                    }

                    return offset;
                default:
                    return 4;
            }
        }

        private static Layout WgslLayout(TranslationContext context, ShaderType type)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.ULong:
                    return new Layout(8, 8);
                case ShaderTypeKind.Vector:
                    return type.Size switch
                    {
                        2 => new Layout(8, 8),
                        3 => new Layout(12, 16),
                        _ => new Layout(16, 16),
                    };
                case ShaderTypeKind.Matrix:
                    return new Layout(16 * type.Size, 16);
                case ShaderTypeKind.Struct:
                    int offset = 0;
                    int align = 16;
                    foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(type.Symbol))
                    {
                        Layout inner = WgslLayout(context, context.Classify(field.Type));
                        offset = RoundUp(offset, inner.Align) + inner.Size;
                        align = Math.Max(align, inner.Align);
                    }

                    return new Layout(RoundUp(offset, align), align);
                default:
                    return new Layout(4, 4);
            }
        }
    }
}
