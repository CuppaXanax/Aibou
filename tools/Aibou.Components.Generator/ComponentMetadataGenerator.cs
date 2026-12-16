using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aibou.Components.Generator;

/// <summary>Generates reflection-free metadata for components explicitly marked with <c>[Component]</c>.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentMetadataGenerator : IIncrementalGenerator
{
    private const string ComponentAttributeName = "Aibou.ComponentModel.ComponentAttribute";
    private const string FieldAttributeName = "Aibou.ComponentModel.ComponentFieldAttribute";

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
        if (attribute.ConstructorArguments.Length > 0 &&
            attribute.ConstructorArguments[0].Value is string constructorName &&
            !string.IsNullOrWhiteSpace(constructorName))
        {
            name = constructorName;
        }

        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
        {
            if (argument.Key == "Name" && argument.Value.Value is string value && !string.IsNullOrWhiteSpace(value))
            {
                name = value;
            }
            else if (argument.Key == "Version" && argument.Value.Value is int versionValue)
            {
                version = versionValue;
            }
        }

        IEnumerable<ISymbol> members = type.GetMembers()
            .Where(static member => member is IFieldSymbol or IPropertySymbol)
            .Where(static member => !member.IsStatic && !member.IsImplicitlyDeclared);
        var fields = new List<ComponentFieldModel>();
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

            string fieldType = member switch
            {
                IFieldSymbol field => field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                IPropertySymbol property => property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                _ => "global::System.Object",
            };
            fields.Add(new ComponentFieldModel(fieldName, fieldType, order, isTransient));
        }

        ComponentFieldModel[] ordered = fields
            .OrderBy(static field => field.Order < 0 ? int.MaxValue : field.Order)
            .ThenBy(static field => field.Name, StringComparer.Ordinal)
            .ToArray();
        return new ComponentModel(typeName, name, version, ordered);
    }

    private static string EmitRegistry(ImmutableArray<ComponentModel> models)
    {
        ComponentModel[] ordered = models
            .OrderBy(static model => model.TypeName, StringComparer.Ordinal)
            .ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//     Generated by Aibou.Components.Generator. Do not edit.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace Aibou.ComponentModel.Generated;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Compile-time component metadata for this assembly.</summary>");
        sb.AppendLine("internal static class GeneratedComponentMetadataRegistry");
        sb.AppendLine("{");
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.ComponentMetadata> Components { get; } = new global::Aibou.ComponentModel.ComponentMetadata[]");
        sb.AppendLine("    {");
        foreach (ComponentModel model in ordered)
        {
            sb.Append("        new global::Aibou.ComponentModel.ComponentMetadata(")
                .Append(Literal(model.TypeName)).Append(", ")
                .Append(Literal(model.Name)).Append(", ")
                .Append(model.Version).Append(", new global::Aibou.ComponentModel.ComponentFieldMetadata[]");
            sb.AppendLine();
            sb.AppendLine("        {");
            foreach (ComponentFieldModel field in model.Fields)
            {
                sb.Append("            new global::Aibou.ComponentModel.ComponentFieldMetadata(")
                    .Append(Literal(field.Name)).Append(", ")
                    .Append(Literal(field.TypeName)).Append(", ")
                    .Append(field.Order).Append(", ")
                    .Append(field.IsTransient ? "true" : "false").AppendLine("),");
            }
            sb.AppendLine("        }),");
        }
        sb.AppendLine("    };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string Literal(string value) =>
        Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private sealed record ComponentModel(string TypeName, string Name, int Version, ComponentFieldModel[] Fields);
    private sealed record ComponentFieldModel(string Name, string TypeName, int Order, bool IsTransient);
}
