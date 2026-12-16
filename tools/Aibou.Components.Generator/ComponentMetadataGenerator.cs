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
    private const string NetworkSerializerName = "Aibou.Networking.INetComponentSerializer`1";
    private static readonly DiagnosticDescriptor InvalidCodec = new(
        "AIBOUCOMP001",
        "Component codec cannot be generated",
        "Component '{0}' cannot generate a codec: {1}",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor InvalidNetworkCodec = new(
        "AIBOUCOMP002",
        "Network codec cannot be generated",
        "Component '{0}' cannot generate a network codec: {1}",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor DuplicateComponentName = new(
        "AIBOUCOMP003",
        "Duplicate generated component name",
        "Component name '{0}' is used by more than one component in this assembly",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor DuplicateFieldName = new(
        "AIBOUCOMP004",
        "Duplicate generated field name",
        "Component '{0}' has more than one field with generated name '{1}'",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<ComponentModel> components = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ComponentAttributeName,
                static (node, _) => node is TypeDeclarationSyntax,
                static (ctx, _) => Translate((INamedTypeSymbol)ctx.TargetSymbol, ctx.SemanticModel.Compilation))
            .Where(static model => model is not null)
            .Select(static (model, _) => model!);

        context.RegisterSourceOutput(components.Collect(), static (spc, models) =>
        {
            foreach (IGrouping<string, ComponentModel> duplicateName in models
                .GroupBy(static model => model.Name, StringComparer.Ordinal)
                .Where(static group => group.Count() > 1))
            {
                foreach (ComponentModel model in duplicateName)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(DuplicateComponentName, model.Location, duplicateName.Key));
                }
            }

            foreach (ComponentModel model in models)
            {
                if (model.CodecError is not null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(InvalidCodec, model.Location, model.Name, model.CodecError));
                }

                if (model.NetworkCodecError is not null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(InvalidNetworkCodec, model.Location, model.Name, model.NetworkCodecError));
                }

                foreach (IGrouping<string, ComponentFieldModel> duplicateField in model.Fields
                    .GroupBy(static field => field.Name, StringComparer.Ordinal)
                    .Where(static group => group.Count() > 1))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        DuplicateFieldName,
                        duplicateField.Skip(1).First().Location ?? model.Location,
                        model.Name,
                        duplicateField.Key));
                }
            }

            spc.AddSource(
                "Aibou.ComponentModel.Generated.GeneratedComponentMetadataRegistry.g.cs",
                EmitRegistry(models));
        });
    }

    private static ComponentModel? Translate(INamedTypeSymbol type, Compilation compilation)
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
        bool generateNetworkCodec = false;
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
                case "GenerateNetworkCodec" when argument.Value.Value is bool enabled:
                    generateNetworkCodec = enabled;
                    break;
            }
        }

        IEnumerable<ISymbol> members = type.GetMembers()
            .Where(static member => member is IFieldSymbol or IPropertySymbol)
            .Where(static member => !member.IsStatic && !member.IsImplicitlyDeclared);
        var fields = new List<ComponentFieldModel>();
        string? codecError = null;
        string? networkCodecError = null;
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

            if (generateNetworkCodec && !isTransient)
            {
                if (!writable)
                {
                    networkCodecError ??= $"member '{member.Name}' must be a public writable field or property";
                }
                else if (!TryGetNetworkKind(memberType, out _))
                {
                    networkCodecError ??= $"member '{member.Name}' has unsupported network codec type '{memberTypeName}'";
                }
            }

            TryGetCodecKind(memberType, out string memberKind);
            if (memberType.TypeKind == TypeKind.Enum &&
                ((INamedTypeSymbol)memberType).EnumUnderlyingType?.SpecialType == SpecialType.System_UInt64)
            {
                memberKind = "EnumUInt64";
            }
            TryGetNetworkKind(memberType, out string networkKind);
            string enumUnderlyingKind = memberType.TypeKind == TypeKind.Enum
                ? ((INamedTypeSymbol)memberType).EnumUnderlyingType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? string.Empty
                : string.Empty;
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
                NetworkKind = networkKind,
                EnumUnderlyingKind = enumUnderlyingKind,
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

        if ((generateCodec || generateEditorBindings || generateNetworkCodec) && HasTypeParameters(type))
        {
            string error = "generic and nested generic component types are not supported";
            codecError ??= error;
            networkCodecError ??= error;
        }

        if (generateNetworkCodec &&
            (type.TypeKind != TypeKind.Struct || !type.IsUnmanagedType))
        {
            networkCodecError ??= "network components must be unmanaged structs";
        }

        if (generateNetworkCodec && compilation.GetTypeByMetadataName(NetworkSerializerName) is null)
        {
            networkCodecError ??= "the consuming project must reference Aibou.Networking";
        }

        if ((generateCodec || generateEditorBindings || generateNetworkCodec) && !HasUsableAccessibility(type))
        {
            string error = "the component type and its containing types must be accessible to generated code";
            if (generateCodec || generateEditorBindings)
            {
                codecError ??= error;
            }

            if (generateNetworkCodec)
            {
                networkCodecError ??= error;
            }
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

        ComponentFieldModel[] networkFields = ordered.Where(static field => !field.IsTransient).ToArray();
        if (generateNetworkCodec && networkFields.Length is < 1 or > 64)
        {
            networkCodecError ??= "network codecs require between 1 and 64 serialized fields";
        }

        if ((generateCodec || generateEditorBindings) && type.TypeKind == TypeKind.Class &&
            type.GetMembers().Any(static member => member is IFieldSymbol { IsRequired: true } or IPropertySymbol { IsRequired: true }))
        {
            codecError ??= "class components with required members cannot use the generated default factory";
        }

        return new ComponentModel(
            typeName,
            type.Name,
            name,
            version,
            generateCodec,
            generateEditorBindings,
            generateNetworkCodec,
            ordered,
            codecError,
            networkCodecError,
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

    private static bool HasTypeParameters(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.TypeParameters.Length != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetNetworkKind(ITypeSymbol type, out string kind)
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
            _ => string.Empty,
        };
        if (kind.Length != 0)
        {
            return true;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            ITypeSymbol? underlying = ((INamedTypeSymbol)type).EnumUnderlyingType;
            if (underlying is not null && TryGetNetworkKind(underlying, out string underlyingKind))
            {
                kind = "Enum" + underlyingKind;
                return true;
            }
        }

        return false;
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
            (model.GenerateCodec || model.GenerateEditorBindings) && model.CodecError is null).ToArray();
        foreach (ComponentModel model in described)
        {
            int index = Array.IndexOf(ordered, model);
            EmitDescriptor(sb, model, index);
        }

        sb.AppendLine("    public static bool TryGet<T>(out global::Aibou.ComponentModel.ComponentMetadataDescriptor<T>? descriptor)");
        sb.AppendLine("    {");
        foreach (ComponentModel model in described)
        {
            sb.Append("        if (typeof(T) == typeof(").Append(model.TypeName).AppendLine("))");
            sb.AppendLine("        {");
            sb.Append("            descriptor = (global::Aibou.ComponentModel.ComponentMetadataDescriptor<T>)(object)")
                .Append(DescriptorName(Array.IndexOf(ordered, model))).AppendLine(";");
            sb.AppendLine("            return true;");
            sb.AppendLine("        }");
        }

        sb.AppendLine("        descriptor = null;");
        sb.AppendLine("        return false;");
        sb.AppendLine("    }");

        ComponentModel[] networked = ordered.Where(static model =>
            model.GenerateNetworkCodec && model.NetworkCodecError is null).ToArray();
        if (networked.Length > 0)
        {
            sb.AppendLine("    public static bool TryGetNetworkSerializer<T>(out global::Aibou.Networking.INetComponentSerializer<T>? serializer) where T : unmanaged");
            sb.AppendLine("    {");
            foreach (ComponentModel model in networked)
            {
                int index = Array.IndexOf(ordered, model);
                sb.Append("        if (typeof(T) == typeof(").Append(model.TypeName).AppendLine("))");
                sb.AppendLine("        {");
                sb.Append("            serializer = (global::Aibou.Networking.INetComponentSerializer<T>)(object)s_netCodec_")
                    .Append(index).AppendLine(";");
                sb.AppendLine("            return true;");
                sb.AppendLine("        }");
            }

            sb.AppendLine("        serializer = null;");
            sb.AppendLine("        return false;");
            sb.AppendLine("    }");
            foreach (ComponentModel model in networked)
            {
                EmitNetworkSerializer(sb, model, Array.IndexOf(ordered, model));
            }
        }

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
            .Append(model.TypeName).Append("> ").Append(DescriptorName(metadataIndex)).Append(" { get; } = new(")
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
            sb.Append("        new ").Append(CodecName(metadataIndex)).AppendLine("());");
            EmitCodec(sb, model, metadataIndex);
        }
        else
        {
            sb.AppendLine("        null);");
        }
    }

    private static void EmitCodec(StringBuilder sb, ComponentModel model, int index)
    {
        ComponentFieldModel[] serializable = model.Fields.Where(static field => !field.IsTransient).ToArray();
        sb.Append("    private sealed class ").Append(CodecName(index)).Append(" : global::Aibou.ComponentModel.IComponentCodec<")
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

    private static void EmitNetworkSerializer(StringBuilder sb, ComponentModel model, int index)
    {
        ComponentFieldModel[] fields = model.Fields.Where(static field => !field.IsTransient).ToArray();
        string mask = fields.Length == 64 ? "global::System.UInt64.MaxValue" : $"((1UL << {fields.Length}) - 1UL)";
        sb.Append("    private static readonly global::Aibou.Networking.INetComponentSerializer<")
            .Append(model.TypeName).Append("> s_netCodec_").Append(index).Append(" = new NetCodec_")
            .Append(index).AppendLine("();");
        sb.Append("    private sealed class NetCodec_").Append(index)
            .Append(" : global::Aibou.Networking.INetComponentSerializer<").Append(model.TypeName).AppendLine(">");
        sb.AppendLine("    {");
        sb.Append("        public string TypeName => ").Append(Literal(NetworkSchemaName(model, fields))).AppendLine(";");
        sb.Append("        public int FieldCount => ").Append(fields.Length).AppendLine(";");
        sb.Append("        public void Quantize(in ").Append(model.TypeName).Append(" source, out ")
            .Append(model.TypeName).AppendLine(" quantized) => quantized = source;");
        sb.Append("        public ulong ComputeChangeMask(in ").Append(model.TypeName).Append(" current, in ")
            .Append(model.TypeName).AppendLine(" baseline)");
        sb.AppendLine("        {");
        sb.AppendLine("            ulong mask = 0;");
        for (int i = 0; i < fields.Length; i++)
        {
            string member = EscapeIdentifier(fields[i].MemberName);
            sb.Append("            if (current.").Append(member).Append(" != baseline.").Append(member)
                .Append(") mask |= 1UL << ").Append(i).AppendLine(";");
        }

        sb.AppendLine("            return mask;");
        sb.AppendLine("        }");
        sb.Append("        public void WriteDelta(ref global::Aibou.Networking.NetBitWriter writer, in ")
            .Append(model.TypeName).Append(" current, in ").Append(model.TypeName).AppendLine(" baseline, ulong changeMask)");
        sb.AppendLine("        {");
        sb.Append("            ulong mask = changeMask & ").Append(mask).AppendLine(";");
        sb.AppendLine("            writer.WriteBits(mask, FieldCount);");
        for (int i = 0; i < fields.Length; i++)
        {
            sb.Append("            if ((mask & (1UL << ").Append(i).Append(")) != 0) ")
                .Append(WriteNetworkValue(fields[i], "current." + EscapeIdentifier(fields[i].MemberName))).AppendLine(";");
        }

        sb.AppendLine("        }");
        sb.Append("        public bool TryReadDelta(ref global::Aibou.Networking.NetBitReader reader, in ")
            .Append(model.TypeName).Append(" baseline, out ").Append(model.TypeName).AppendLine(" result)");
        sb.AppendLine("        {");
        sb.Append("            if (!reader.TryReadBits(FieldCount, out ulong mask) || (mask & ~").Append(mask).AppendLine(") != 0)");
        sb.AppendLine("            {");
        sb.AppendLine("                reader.SetError();");
        sb.AppendLine("                result = baseline;");
        sb.AppendLine("                return false;");
        sb.AppendLine("            }");
        sb.AppendLine("            result = baseline;");
        for (int i = 0; i < fields.Length; i++)
        {
            string member = EscapeIdentifier(fields[i].MemberName);
            sb.Append("            if ((mask & (1UL << ").Append(i).AppendLine(")) != 0)");
            sb.AppendLine("            {");
            sb.Append("                result.").Append(member).Append(" = ").Append(ReadNetworkValue(fields[i])).AppendLine(";");
            sb.AppendLine("            }");
        }

        sb.AppendLine("            if (reader.HasError) { result = baseline; return false; }");
        sb.AppendLine("            return true;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }

    private static string WriteNetworkValue(ComponentFieldModel field, string expression)
    {
        string kind = field.NetworkKind;
        if (kind == "Boolean")
        {
            return $"writer.WriteBool({expression})";
        }

        string bits = kind switch
        {
            "Byte" => expression,
            "SByte" => $"unchecked((byte){expression})",
            "Int16" => $"unchecked((ushort){expression})",
            "UInt16" => expression,
            "Int32" => $"unchecked((uint){expression})",
            "UInt32" => expression,
            "Int64" => $"unchecked((ulong){expression})",
            "UInt64" => expression,
            "Single" => $"global::System.BitConverter.SingleToUInt32Bits({expression})",
            "Double" => $"global::System.BitConverter.DoubleToUInt64Bits({expression})",
            _ when kind.StartsWith("Enum", StringComparison.Ordinal) => EnumNetworkBits(field, expression),
            _ => "0UL",
        };
        return $"writer.WriteBits({bits}, {NetworkWidth(kind)})";
    }

    private static string EnumNetworkBits(ComponentFieldModel field, string expression)
    {
        string cast = $"({field.EnumUnderlyingKind}){expression}";
        return field.NetworkKind switch
        {
            "EnumByte" => cast,
            "EnumSByte" => $"unchecked((byte){cast})",
            "EnumInt16" => $"unchecked((ushort){cast})",
            "EnumUInt16" => cast,
            "EnumInt32" => $"unchecked((uint){cast})",
            "EnumUInt32" => cast,
            "EnumInt64" => $"unchecked((ulong){cast})",
            "EnumUInt64" => cast,
            _ => "0UL",
        };
    }

    private static string ReadNetworkValue(ComponentFieldModel field)
    {
        string kind = field.NetworkKind;
        if (kind == "Boolean")
        {
            return "reader.ReadBool()";
        }

        string bits = $"reader.ReadBits({NetworkWidth(kind)})";
        string baseType = kind.StartsWith("Enum", StringComparison.Ordinal) ? field.EnumUnderlyingKind : field.TypeName;
        string decoded = baseType switch
        {
            "global::System.SByte" => $"unchecked((sbyte){bits})",
            "global::System.Int16" => $"unchecked((short){bits})",
            "global::System.Int32" => $"unchecked((int){bits})",
            "global::System.Int64" => $"unchecked((long){bits})",
            "global::System.Single" => $"global::System.BitConverter.UInt32BitsToSingle((uint){bits})",
            "global::System.Double" => $"global::System.BitConverter.UInt64BitsToDouble({bits})",
            _ => $"({baseType}){bits}",
        };
        return kind.StartsWith("Enum", StringComparison.Ordinal) ? $"({field.TypeName}){decoded}" : decoded;
    }

    private static int NetworkWidth(string kind) => kind switch
    {
        "Byte" or "SByte" or "EnumByte" or "EnumSByte" => 8,
        "Int16" or "UInt16" or "EnumInt16" or "EnumUInt16" => 16,
        "Int32" or "UInt32" or "Single" or "EnumInt32" or "EnumUInt32" => 32,
        _ => 64,
    };

    private static string NetworkSchemaName(ComponentModel model, ComponentFieldModel[] fields)
    {
        var schema = new StringBuilder(model.Name).Append('@').Append(model.Version);
        foreach (ComponentFieldModel field in fields)
        {
            schema.Append('|').Append(field.Name).Append(':').Append(field.TypeName);
        }

        return schema.ToString();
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
            "Enum" => "(" + field.TypeName + ")reader.ReadInt64()",
            "EnumUInt64" => "(" + field.TypeName + ")reader.ReadUInt64()",
            _ => "default(" + field.TypeName + ")",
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

    private static string DescriptorName(int index) => "ForComponent" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static string CodecName(int index) => "Codec_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
        bool GenerateNetworkCodec,
        ComponentFieldModel[] Fields,
        string? CodecError,
        string? NetworkCodecError,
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
        public string NetworkKind { get; init; } = string.Empty;
        public string EnumUnderlyingKind { get; init; } = string.Empty;
    }
}
