using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aibou.Components.Generator;

/// <summary>Generates reflection-free metadata, bindings, and opt-in codecs for components explicitly marked with <c>[Component]</c>.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentMetadataGenerator : IIncrementalGenerator
{
    private const string ComponentAttributeName = "Aibou.ComponentModel.ComponentAttribute";
    private const string FieldAttributeName = "Aibou.ComponentModel.ComponentFieldAttribute";
    private static readonly DiagnosticDescriptor InvalidCodec = new(
        "AIBOUCOMP001",
        "Component metadata cannot be generated",
        "Component '{0}' cannot generate its requested metadata: {1}",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<ComponentModel> components = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ComponentAttributeName,
                static (node, _) => node is TypeDeclarationSyntax,
                static (ctx, _) => Translate((INamedTypeSymbol)ctx.TargetSymbol))
            .Where(static model => model is not null)
            .Select(static (model, _) => model!);

        context.RegisterSourceOutput(components.Collect(), static (spc, models) =>
        {
            foreach (ComponentModel model in models)
            {
                if (model.CodecError is not null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(InvalidCodec, model.Location, model.Name, model.CodecError));
                }
            }

            spc.AddSource(
                "Aibou.ComponentModel.Generated.GeneratedComponentMetadataRegistry.g.cs",
                EmitRegistry(models));
        });
    }

    private static ComponentModel? Translate(INamedTypeSymbol type)
    {
        AttributeData? attribute = type.GetAttributes().FirstOrDefault(
            a => a.AttributeClass?.ToDisplayString() == ComponentAttributeName);
        if (attribute is null)
        {
            return null;
        }

        string typeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        string name = type.Name;
        int version = 1;
        bool generateCodec = false;
        bool generateEditorBindings = false;
        if (attribute.ConstructorArguments.Length > 0 &&
            attribute.ConstructorArguments[0].Value is string constructorName &&
            !string.IsNullOrWhiteSpace(constructorName))
        {
            name = constructorName;
        }

        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
        {
            switch (argument.Key)
            {
                case "Name" when argument.Value.Value is string value && !string.IsNullOrWhiteSpace(value):
                    name = value;
                    break;
                case "Version" when argument.Value.Value is int versionValue:
                    version = versionValue;
                    break;
                case "GenerateCodec" when argument.Value.Value is bool enabled:
                    generateCodec = enabled;
                    break;
                case "GenerateEditorBindings" when argument.Value.Value is bool enabled:
                    generateEditorBindings = enabled;
                    break;
            }
        }

        IEnumerable<ISymbol> members = type.GetMembers()
            .Where(static member => member is IFieldSymbol or IPropertySymbol)
            .Where(static member => !member.IsStatic && !member.IsImplicitlyDeclared);
        var fields = new List<ComponentFieldModel>();
        string? codecError = null;
        foreach (ISymbol member in members)
        {
            AttributeData? fieldAttribute = member.GetAttributes().FirstOrDefault(
                a => a.AttributeClass?.ToDisplayString() == FieldAttributeName);
            string fieldName = member.Name;
            int order = -1;
            bool isTransient = false;
            if (fieldAttribute is not null)
            {
                foreach (KeyValuePair<string, TypedConstant> argument in fieldAttribute.NamedArguments)
                {
                    if (argument.Key == "Name" && argument.Value.Value is string value && !string.IsNullOrWhiteSpace(value))
                    {
                        fieldName = value;
                    }
                    else if (argument.Key == "Order" && argument.Value.Value is int orderValue)
                    {
                        order = orderValue;
                    }
                    else if (argument.Key == "Transient" && argument.Value.Value is bool transient)
                    {
                        isTransient = transient;
                    }
                }
            }

            ITypeSymbol memberType = member is IFieldSymbol fieldMember ? fieldMember.Type : ((IPropertySymbol)member).Type;
            bool writable = member switch
            {
                IFieldSymbol field => !field.IsReadOnly && field.DeclaredAccessibility == Accessibility.Public,
                IPropertySymbol property => property.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } &&
                    property.GetMethod is { DeclaredAccessibility: Accessibility.Public },
                _ => false,
            };
            string memberTypeName = memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (generateCodec && !isTransient)
            {
                if (!writable)
                {
                    codecError ??= $"member '{member.Name}' must be a public writable field or property";
                }
                else if (!TryGetCodecKind(memberType, out _))
                {
                    codecError ??= $"member '{member.Name}' has unsupported codec type '{memberTypeName}'";
                }
            }

            TryGetCodecKind(memberType, out string memberKind);
            if (memberType.TypeKind == TypeKind.Enum &&
                ((INamedTypeSymbol)memberType).EnumUnderlyingType?.SpecialType == SpecialType.System_UInt64)
            {
                memberKind = "EnumUInt64";
            }
            fields.Add(new ComponentFieldModel(
                member.Name,
                fieldName,
                memberTypeName,
                order,
                isTransient,
                writable,
                member.Locations.FirstOrDefault())
            {
                Kind = memberKind,
            });
        }

        ComponentFieldModel[] ordered = fields
            .OrderBy(static field => field.Order < 0 ? int.MaxValue : field.Order)
            .ThenBy(static field => field.Name, StringComparer.Ordinal)
            .ToArray();

        if ((generateCodec || generateEditorBindings) &&
            (type.TypeKind != TypeKind.Struct && type.TypeKind != TypeKind.Class))
        {
            codecError ??= "only class and struct components are supported";
        }

        if ((generateCodec || generateEditorBindings) && !HasUsableAccessibility(type))
        {
            codecError ??= "the component type and its containing types must be accessible to generated code";
        }

        if ((generateCodec || generateEditorBindings) && type.TypeKind == TypeKind.Class &&
            !type.InstanceConstructors.Any(static ctor => ctor.Parameters.Length == 0 &&
                ctor.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal))
        {
            codecError ??= "class components must have a public or internal parameterless constructor";
        }

        if (generateCodec && version <= 0)
        {
            codecError ??= "codec schema versions must be positive";
        }

        return new ComponentModel(
            typeName,
            type.Name,
            name,
            version,
            generateCodec,
            generateEditorBindings,
            ordered,
            codecError,
            type.Locations.FirstOrDefault())
        {
            IsClass = type.TypeKind == TypeKind.Class,
            IsPubliclyAccessible = HasPublicAccessibility(type),
        };
    }

    private static bool HasUsableAccessibility(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasPublicAccessibility(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetCodecKind(ITypeSymbol type, out string kind)
    {
        kind = type.SpecialType switch
        {
            SpecialType.System_Boolean => "Boolean",
            SpecialType.System_Byte => "Byte",
            SpecialType.System_SByte => "SByte",
            SpecialType.System_Int16 => "Int16",
            SpecialType.System_UInt16 => "UInt16",
            SpecialType.System_Int32 => "Int32",
            SpecialType.System_UInt32 => "UInt32",
            SpecialType.System_Int64 => "Int64",
            SpecialType.System_UInt64 => "UInt64",
            SpecialType.System_Single => "Single",
            SpecialType.System_Double => "Double",
            SpecialType.System_Char => "Char",
            SpecialType.System_String => "String",
            _ => string.Empty,
        };
        if (kind.Length != 0)
        {
            return true;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            kind = "Enum";
            return true;
        }

        return false;
    }

    private static string EmitRegistry(ImmutableArray<ComponentModel> models)
    {
        ComponentModel[] ordered = models.OrderBy(static model => model.TypeName, StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//     Generated by Aibou.Components.Generator. Do not edit.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace Aibou.ComponentModel.Generated;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Compile-time component metadata and generated runtime descriptors for this assembly.</summary>");
        sb.AppendLine("public static class GeneratedComponentMetadataRegistry");
        sb.AppendLine("{");
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.ComponentMetadata> Components { get; } = new global::Aibou.ComponentModel.ComponentMetadata[]");
        sb.AppendLine("    {");
        foreach (ComponentModel model in ordered)
        {
            EmitMetadata(sb, model);
        }

        sb.AppendLine("    };");

        ComponentModel[] described = ordered.Where(static model =>
            model.GenerateCodec || model.GenerateEditorBindings).ToArray();
        foreach (ComponentModel model in described)
        {
            EmitDescriptor(sb, model, Array.IndexOf(ordered, model));
        }

        sb.AppendLine("    public static bool TryGet<T>(out global::Aibou.ComponentModel.ComponentMetadataDescriptor<T>? descriptor)");
        sb.AppendLine("    {");
        foreach (ComponentModel model in described)
        {
            sb.Append("        if (typeof(T) == typeof(").Append(model.TypeName).AppendLine("))");
            sb.AppendLine("        {");
            sb.Append("            descriptor = (global::Aibou.ComponentModel.ComponentMetadataDescriptor<T>)(object)")
                .Append(DescriptorName(model)).AppendLine(";");
            sb.AppendLine("            return true;");
            sb.AppendLine("        }");
        }

        sb.AppendLine("        descriptor = null;");
        sb.AppendLine("        return false;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitMetadata(StringBuilder sb, ComponentModel model)
    {
        sb.Append("        new global::Aibou.ComponentModel.ComponentMetadata(")
            .Append(Literal(model.TypeName)).Append(", ")
            .Append(Literal(model.Name)).Append(", ")
            .Append(model.Version).Append(", new global::Aibou.ComponentModel.ComponentFieldMetadata[]");
        sb.AppendLine();
        sb.AppendLine("        {");
        foreach (ComponentFieldModel field in model.Fields)
        {
            EmitFieldMetadata(sb, field);
        }

        sb.AppendLine("        }),");
    }

    private static void EmitDescriptor(StringBuilder sb, ComponentModel model, int metadataIndex)
    {
        sb.Append("    ").Append(model.IsPubliclyAccessible ? "public" : "internal")
            .Append(" static global::Aibou.ComponentModel.ComponentMetadataDescriptor<")
            .Append(model.TypeName).Append("> ").Append(DescriptorName(model)).Append(" { get; } = new(")
            .Append("Components.Span[").Append(metadataIndex).Append("], static () => ");
        sb.Append(model.IsClass ? "new " + model.TypeName + "()" : "default(" + model.TypeName + ")");
        sb.AppendLine(",");
        sb.AppendLine("        new global::Aibou.ComponentModel.ComponentFieldBinding<" + model.TypeName + ">[]");
        sb.AppendLine("        {");
        if (model.GenerateEditorBindings)
        {
            foreach (ComponentFieldModel field in model.Fields.Where(static f => f.IsWritable && !f.IsTransient))
            {
                sb.Append("            new global::Aibou.ComponentModel.ComponentFieldBinding<")
                    .Append(model.TypeName).Append(">(");
                EmitFieldMetadataInline(sb, field);
                sb.Append(", static (in ").Append(model.TypeName).Append(" component) => component.")
                    .Append(EscapeIdentifier(field.MemberName));
                sb.Append(", static (ref ").Append(model.TypeName).Append(" component, object? value) => component.")
                    .Append(EscapeIdentifier(field.MemberName)).Append(" = (")
                    .Append(field.TypeName).AppendLine(")value!),");
            }
        }

        sb.AppendLine("        },");
        if (model.GenerateCodec && model.CodecError is null)
        {
            sb.Append("        new ").Append(CodecName(model)).AppendLine("());");
            EmitCodec(sb, model);
        }
        else
        {
            sb.AppendLine("        null);");
        }
    }

    private static void EmitCodec(StringBuilder sb, ComponentModel model)
    {
        ComponentFieldModel[] serializable = model.Fields.Where(static f => !f.IsTransient).ToArray();
        sb.Append("    private sealed class ").Append(CodecName(model)).Append(" : global::Aibou.ComponentModel.IComponentCodec<")
            .Append(model.TypeName).AppendLine(">");
        sb.AppendLine("    {");
        sb.Append("        public string TypeName => ").Append(Literal(model.Name)).AppendLine(";");
        sb.Append("        public int Version => ").Append(model.Version).AppendLine(";");
        sb.Append("        public void Write(global::System.IO.BinaryWriter writer, in ").Append(model.TypeName).AppendLine(" value)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::System.ArgumentNullException.ThrowIfNull(writer);");
        sb.AppendLine("            writer.Write(Version);");
        sb.Append("            writer.Write(").Append(serializable.Length).AppendLine(");");
        foreach (ComponentFieldModel field in serializable)
        {
            EmitWriteField(sb, field);
        }

        sb.AppendLine("        }");
        sb.Append("        public ").Append(model.TypeName).AppendLine(" Read(global::System.IO.BinaryReader reader)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::System.ArgumentNullException.ThrowIfNull(reader);");
        sb.AppendLine("            int version = reader.ReadInt32();");
        sb.AppendLine("            if (version != Version) throw new global::System.IO.InvalidDataException($\"Unsupported {TypeName} schema version {version}.\");");
        sb.Append("            int fieldCount = reader.ReadInt32();");
        sb.AppendLine();
        sb.Append("            if (fieldCount != ").Append(serializable.Length).AppendLine(") throw new global::System.IO.InvalidDataException(\"Invalid component field count.\");");
        sb.Append("            var value = ").Append(model.IsClass ? "new " + model.TypeName + "()" : "default(" + model.TypeName + ")").AppendLine(";");
        foreach (ComponentFieldModel field in serializable)
        {
            EmitReadField(sb, field);
        }

        sb.AppendLine("            return value;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }

    private static void EmitWriteField(StringBuilder sb, ComponentFieldModel field)
    {
        string member = "value." + EscapeIdentifier(field.MemberName);
        if (TryGetWriterMethod(field.TypeName, out string writer))
        {
            sb.Append("            writer.Write(").Append(member).AppendLine(");");
        }
        else if (field.Kind == "EnumUInt64")
        {
            sb.Append("            writer.Write(global::System.Convert.ToUInt64(").Append(member)
                .AppendLine(", global::System.Globalization.CultureInfo.InvariantCulture));");
        }
        else if (field.Kind == "Enum")
        {
            sb.Append("            writer.Write(global::System.Convert.ToInt64(").Append(member)
                .AppendLine(", global::System.Globalization.CultureInfo.InvariantCulture));");
        }
        else if (field.Kind == "String")
        {
            sb.Append("            writer.Write(").Append(member).AppendLine(" is not null);");
            sb.Append("            if (").Append(member).Append(" is not null) writer.Write(").Append(member).AppendLine(");");
        }
        else
        {
            sb.Append("            writer.Write(").Append(member).AppendLine(");");
        }
    }

    private static void EmitReadField(StringBuilder sb, ComponentFieldModel field)
    {
        string value = field.Kind switch
        {
            "Boolean" => "reader.ReadBoolean()",
            "Byte" => "reader.ReadByte()",
            "SByte" => "reader.ReadSByte()",
            "Int16" => "reader.ReadInt16()",
            "UInt16" => "reader.ReadUInt16()",
            "Int32" => "reader.ReadInt32()",
            "UInt32" => "reader.ReadUInt32()",
            "Int64" => "reader.ReadInt64()",
            "UInt64" => "reader.ReadUInt64()",
            "Single" => "reader.ReadSingle()",
            "Double" => "reader.ReadDouble()",
            "Char" => "reader.ReadChar()",
            "String" => "reader.ReadBoolean() ? reader.ReadString() : null!",
            "Enum" => "("+field.TypeName+")reader.ReadInt64()",
            "EnumUInt64" => "("+field.TypeName+")reader.ReadUInt64()",
            _ => "default("+field.TypeName+")",
        };
        sb.Append("            value.").Append(EscapeIdentifier(field.MemberName)).Append(" = ").Append(value).AppendLine(";");
    }

    private static bool TryGetWriterMethod(string typeName, out string method)
    {
        method = typeName switch
        {
            "global::System.Boolean" => "Boolean",
            "global::System.Byte" => "Byte",
            "global::System.SByte" => "SByte",
            "global::System.Int16" => "Int16",
            "global::System.UInt16" => "UInt16",
            "global::System.Int32" => "Int32",
            "global::System.UInt32" => "UInt32",
            "global::System.Int64" => "Int64",
            "global::System.UInt64" => "UInt64",
            "global::System.Single" => "Single",
            "global::System.Double" => "Double",
            "global::System.Char" => "Char",
            "global::System.String" => "String",
            _ => string.Empty,
        };
        return method.Length != 0;
    }

    private static void EmitFieldMetadata(StringBuilder sb, ComponentFieldModel field)
    {
        sb.Append("            new global::Aibou.ComponentModel.ComponentFieldMetadata(");
        EmitFieldArguments(sb, field);
        sb.AppendLine("),");
    }

    private static void EmitFieldMetadataInline(StringBuilder sb, ComponentFieldModel field)
    {
        sb.Append("new global::Aibou.ComponentModel.ComponentFieldMetadata(");
        EmitFieldArguments(sb, field);
        sb.Append(")");
    }

    private static void EmitFieldArguments(StringBuilder sb, ComponentFieldModel field) =>
        sb.Append(Literal(field.Name)).Append(", ")
            .Append(Literal(field.TypeName)).Append(", ")
            .Append(field.Order).Append(", ")
            .Append(field.IsTransient ? "true" : "false");

    private static string DescriptorName(ComponentModel model) => "For" + Sanitize(model.TypeSimpleName) + "_" + StableSuffix(model.TypeName);
    private static string CodecName(ComponentModel model) => "Codec_" + Sanitize(model.TypeSimpleName) + "_" + StableSuffix(model.TypeName);
    private static string StableSuffix(string value)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char character in value)
            {
                hash ^= character;
                hash *= 16777619;
            }

            return hash.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static string Sanitize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char character in value)
        {
            sb.Append(char.IsLetterOrDigit(character) ? character : '_');
        }

        return sb.ToString();
    }

    private static string EscapeIdentifier(string value) =>
        SyntaxFacts.GetKeywordKind(value) == SyntaxKind.None ? value : "@" + value;

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private sealed record ComponentModel(
        string TypeName,
        string TypeSimpleName,
        string Name,
        int Version,
        bool GenerateCodec,
        bool GenerateEditorBindings,
        ComponentFieldModel[] Fields,
        string? CodecError,
        Location? Location)
    {
        public bool IsClass { get; init; }
        public bool IsPubliclyAccessible { get; init; }
    }

    private sealed record ComponentFieldModel(
        string MemberName,
        string Name,
        string TypeName,
        int Order,
        bool IsTransient,
        bool IsWritable,
        Location? Location)
    {
        public string Kind { get; init; } = string.Empty;
    }
}
