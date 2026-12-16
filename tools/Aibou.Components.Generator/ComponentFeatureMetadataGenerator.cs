using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Aibou.Components.Generator;

/// <summary>Emits build-time dependency, binding, command, and asset-reference registries.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentFeatureMetadataGenerator : IIncrementalGenerator
{
    private const string SystemDependencyAttribute = "Aibou.ComponentModel.SystemDependencyAttribute";
    private const string MaterialBindingAttribute = "Aibou.ComponentModel.MaterialBindingAttribute";
    private const string ConfigurationBindingAttribute = "Aibou.ComponentModel.ConfigurationBindingAttribute";
    private const string ConsoleCommandAttribute = "Aibou.ComponentModel.ConsoleCommandAttribute";
    private const string AssetReferenceAttribute = "Aibou.ComponentModel.AssetReferenceAttribute";

    private static readonly DiagnosticDescriptor InvalidFeature = new(
        "AIBOUCOMP005",
        "Generated feature metadata cannot be created",
        "Member '{0}' cannot generate {1}: {2}",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor DuplicateFeatureName = new(
        "AIBOUCOMP006",
        "Duplicate generated feature name",
        "Generated {0} name '{1}' is duplicated",
        "Aibou.ComponentModel",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) =>
        {
            var dependencies = new List<Dependency>();
            var materials = new List<MemberBinding>();
            var configurations = new List<MemberBinding>();
            var commands = new List<Command>();
            var assets = new List<AssetReference>();
            CollectNamespace(compilation.Assembly.GlobalNamespace, dependencies, materials, configurations, commands, assets, spc);

            ReportDuplicates(spc, commands.Select(static command => (command.Name, command.Location)), "console command");
            ReportDuplicates(spc, materials.Select(static binding =>
                (binding.TypeName + "|" + binding.ExternalName, binding.Location)), "material binding");
            ReportDuplicates(spc, configurations.Select(static binding =>
                (binding.TypeName + "|" + binding.ExternalName, binding.Location)), "configuration key");

            spc.AddSource("Aibou.ComponentModel.Generated.GeneratedComponentFeatureRegistry.g.cs",
                EmitRegistry(dependencies, materials, configurations, commands, assets));
        });
    }

    private static void CollectNamespace(
        INamespaceSymbol @namespace,
        List<Dependency> dependencies,
        List<MemberBinding> materials,
        List<MemberBinding> configurations,
        List<Command> commands,
        List<AssetReference> assets,
        SourceProductionContext context)
    {
        foreach (INamespaceSymbol child in @namespace.GetNamespaceMembers())
        {
            CollectNamespace(child, dependencies, materials, configurations, commands, assets, context);
        }

        foreach (INamedTypeSymbol type in @namespace.GetTypeMembers())
        {
            CollectType(type, dependencies, materials, configurations, commands, assets, context);
        }
    }

    private static void CollectType(
        INamedTypeSymbol type,
        List<Dependency> dependencies,
        List<MemberBinding> materials,
        List<MemberBinding> configurations,
        List<Command> commands,
        List<AssetReference> assets,
        SourceProductionContext context)
    {
        foreach (AttributeData attribute in type.GetAttributes().Where(static a =>
            a.AttributeClass?.ToDisplayString() == SystemDependencyAttribute))
        {
            INamedTypeSymbol? dependency = attribute.ConstructorArguments.Length > 0
                ? attribute.ConstructorArguments[0].Value as INamedTypeSymbol
                : null;
            bool before = attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is true;
            if (dependency is null || HasTypeParameters(type) || HasTypeParameters(dependency))
            {
                Report(context, attribute, type.Name, "system dependency", "system types must be closed, named types");
                continue;
            }

            dependencies.Add(new Dependency(
                type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                dependency.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                before,
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()));
        }

        foreach (ISymbol member in type.GetMembers())
        {
            foreach (AttributeData attribute in member.GetAttributes())
            {
                string? attributeName = attribute.AttributeClass?.ToDisplayString();
                if (attributeName == MaterialBindingAttribute)
                {
                    if (TryTranslateMemberBinding(type, member, attribute, "material binding", out MemberBinding material, context))
                    {
                        materials.Add(material);
                    }
                }
                else if (attributeName == ConfigurationBindingAttribute)
                {
                    if (TryTranslateMemberBinding(type, member, attribute, "configuration binding", out MemberBinding configuration, context))
                    {
                        if (!TryGetConfigurationParser(configuration.MemberTypeName, out string parser))
                        {
                            Report(context, attribute, member.Name, "configuration binding", $"type '{configuration.MemberTypeName}' has no generated parser");
                        }
                        else
                        {
                            configurations.Add(configuration with { Parser = parser });
                        }
                    }
                }
                else if (attributeName == AssetReferenceAttribute)
                {
                    string? path = attribute.ConstructorArguments.FirstOrDefault().Value as string;
                    if (path is null || string.IsNullOrWhiteSpace(path) || IsRootedPath(path) || PathLooksUnsafe(path))
                    {
                        Report(context, attribute, member.Name, "asset reference", "path must be a non-empty source-root-relative path without parent traversal");
                        continue;
                    }

                    assets.Add(new AssetReference(
                        path.Replace('\\', '/'),
                        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        member.Name,
                        attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()));
                }
                else if (attributeName == ConsoleCommandAttribute)
                {
                    if (member is not IMethodSymbol method)
                    {
                        Report(context, attribute, member.Name, "console command", "only methods can be commands");
                        continue;
                    }

                    if (TryTranslateCommand(type, method, attribute, out Command command, context))
                    {
                        commands.Add(command);
                    }
                }
            }
        }

        foreach (INamedTypeSymbol nested in type.GetTypeMembers())
        {
            CollectType(nested, dependencies, materials, configurations, commands, assets, context);
        }
    }

    private static bool TryTranslateMemberBinding(
        INamedTypeSymbol type,
        ISymbol member,
        AttributeData attribute,
        string feature,
        out MemberBinding binding,
        SourceProductionContext context)
    {
        binding = default!;
        string? externalName = attribute.ConstructorArguments.FirstOrDefault().Value as string;
        if (externalName is null || string.IsNullOrWhiteSpace(externalName))
        {
            Report(context, attribute, member.Name, feature, "name/key must be non-empty");
            return false;
        }

        if (type.TypeKind != TypeKind.Class || type.IsGenericType || !HasUsableAccessibility(type))
        {
            Report(context, attribute, member.Name, feature, "target must be an accessible, non-generic class");
            return false;
        }

        ITypeSymbol memberType;
        bool writable;
        if (member is IFieldSymbol field)
        {
            memberType = field.Type;
            writable = !field.IsStatic && !field.IsReadOnly && field.DeclaredAccessibility == Accessibility.Public;
        }
        else if (member is IPropertySymbol property)
        {
            memberType = property.Type;
            writable = !property.IsStatic && !property.IsIndexer &&
                property.GetMethod is { DeclaredAccessibility: Accessibility.Public } &&
                property.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false };
        }
        else
        {
            Report(context, attribute, member.Name, feature, "only fields and settable properties are supported");
            return false;
        }

        if (!writable)
        {
            Report(context, attribute, member.Name, feature, "member must be public and writable (init-only setters are not supported)");
            return false;
        }

        string memberTypeName = memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        binding = new MemberBinding(
            externalName,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            member.Name,
            memberTypeName,
            member is IFieldSymbol,
            string.Empty,
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
        return true;
    }

    private static bool TryTranslateCommand(
        INamedTypeSymbol type,
        IMethodSymbol method,
        AttributeData attribute,
        out Command command,
        SourceProductionContext context)
    {
        command = default!;
        string? name = attribute.ConstructorArguments.FirstOrDefault().Value as string;
        if (name is null || string.IsNullOrWhiteSpace(name))
        {
            Report(context, attribute, method.Name, "console command", "command name must be non-empty");
            return false;
        }

        if (!method.IsStatic || method.DeclaredAccessibility != Accessibility.Public ||
            !method.ReturnsVoid || method.IsGenericMethod || HasTypeParameters(type) || !HasUsableAccessibility(type))
        {
            Report(context, attribute, method.Name, "console command", "method must be public static void on an accessible non-generic type");
            return false;
        }

        var parsers = new string[method.Parameters.Length];
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            IParameterSymbol parameter = method.Parameters[i];
            if (parameter.RefKind != RefKind.None || parameter.IsOptional || parameter.IsParams ||
                !TryGetCommandParser(parameter.Type, out parsers[i]))
            {
                Report(context, attribute, method.Name, "console command", $"parameter '{parameter.Name}' has no supported generated parser");
                return false;
            }
        }

        command = new Command(
            name,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            method.Name,
            parsers,
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
        return true;
    }

    private static bool TryGetCommandParser(ITypeSymbol type, out string parser)
    {
        parser = type.SpecialType switch
        {
            SpecialType.System_String => "arguments[{0}]",
            SpecialType.System_Boolean => "global::System.Boolean.Parse(arguments[{0}])",
            SpecialType.System_Byte => "global::System.Byte.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int16 => "global::System.Int16.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt16 => "global::System.UInt16.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int32 => "global::System.Int32.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt32 => "global::System.UInt32.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Int64 => "global::System.Int64.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_UInt64 => "global::System.UInt64.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Single => "global::System.Single.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            SpecialType.System_Double => "global::System.Double.Parse(arguments[{0}], global::System.Globalization.CultureInfo.InvariantCulture)",
            _ => string.Empty,
        };
        return parser.Length != 0;
    }

    private static bool TryGetConfigurationParser(string typeName, out string parser)
    {
        parser = typeName switch
        {
            "string" or "string?" => "value",
            "bool" => "global::System.Boolean.Parse(value)",
            "byte" => "global::System.Byte.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "short" => "global::System.Int16.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "ushort" => "global::System.UInt16.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "int" => "global::System.Int32.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "uint" => "global::System.UInt32.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "long" => "global::System.Int64.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "ulong" => "global::System.UInt64.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "float" => "global::System.Single.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            "double" => "global::System.Double.Parse(value, global::System.Globalization.CultureInfo.InvariantCulture)",
            _ => string.Empty,
        };
        return parser.Length != 0;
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

    private static bool PathLooksUnsafe(string path) =>
        path.IndexOf('\0') >= 0 || path.StartsWith("/", StringComparison.Ordinal) ||
        path.StartsWith("\\", StringComparison.Ordinal) ||
        path.Split('/', '\\').Any(static part => part == "..");

    private static bool IsRootedPath(string path) =>
        Path.IsPathRooted(path) ||
        (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':');

    private static void ReportDuplicates(SourceProductionContext context, IEnumerable<(string Name, Location? Location)> values, string feature)
    {
        foreach (IGrouping<string, (string Name, Location? Location)> group in values
            .GroupBy(static value => value.Name, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1))
        {
            foreach ((string _, Location? location) in group.Skip(1))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateFeatureName, location, feature, group.Key));
            }
        }
    }

    private static void Report(SourceProductionContext context, AttributeData attribute, string member, string feature, string message) =>
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidFeature,
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
            member,
            feature,
            message));

    private static string EmitRegistry(
        List<Dependency> dependencies,
        List<MemberBinding> materials,
        List<MemberBinding> configurations,
        List<Command> commands,
        List<AssetReference> assets)
    {
        dependencies.Sort(static (a, b) => string.Compare(a.SystemTypeName + a.DependencyTypeName, b.SystemTypeName + b.DependencyTypeName, StringComparison.Ordinal));
        materials.Sort(static (a, b) => string.Compare(a.TypeName + a.ExternalName, b.TypeName + b.ExternalName, StringComparison.Ordinal));
        configurations.Sort(static (a, b) => string.Compare(a.TypeName + a.ExternalName, b.TypeName + b.ExternalName, StringComparison.Ordinal));
        commands.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
        assets.Sort(static (a, b) => string.Compare(a.Path + a.TypeName + a.MemberName, b.Path + b.TypeName + b.MemberName, StringComparison.Ordinal));

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//     Generated by Aibou.Components.Generator. Do not edit.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("namespace Aibou.ComponentModel.Generated;");
        sb.AppendLine("public static class GeneratedComponentFeatureRegistry");
        sb.AppendLine("{");
        EmitDependencies(sb, dependencies);
        EmitMaterialBindings(sb, materials);
        EmitConfigurationBindings(sb, configurations);
        EmitCommands(sb, commands);
        EmitAssets(sb, assets);
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitDependencies(StringBuilder sb, List<Dependency> entries)
    {
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.SystemDependencyMetadata> SystemDependencies { get; } = new global::Aibou.ComponentModel.SystemDependencyMetadata[]");
        sb.AppendLine("    {");
        foreach (Dependency entry in entries)
        {
            sb.Append("        new(").Append(Literal(entry.SystemTypeName)).Append(", ").Append(Literal(entry.DependencyTypeName)).Append(", ").Append(entry.Before ? "true" : "false").AppendLine("),");
        }

        sb.AppendLine("    };");
    }

    private static void EmitMaterialBindings(StringBuilder sb, List<MemberBinding> entries)
    {
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.GeneratedMaterialBinding> MaterialBindings { get; } = new global::Aibou.ComponentModel.GeneratedMaterialBinding[]");
        sb.AppendLine("    {");
        foreach (MemberBinding entry in entries)
        {
            string member = EscapeIdentifier(entry.MemberName);
            sb.Append("        new(").Append(Literal(entry.ExternalName)).Append(", ").Append(Literal(entry.TypeName)).Append(", ").Append(Literal(entry.MemberName))
                .Append(", static target => ((").Append(entry.TypeName).Append(")target).").Append(member)
                .Append(", static (target, value) => ((").Append(entry.TypeName).Append(")target).").Append(member).Append(" = (")
                .Append(entry.MemberTypeName).AppendLine(")value!),");
        }

        sb.AppendLine("    };");
    }

    private static void EmitConfigurationBindings(StringBuilder sb, List<MemberBinding> entries)
    {
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.GeneratedConfigurationBinding> ConfigurationBindings { get; } = new global::Aibou.ComponentModel.GeneratedConfigurationBinding[]");
        sb.AppendLine("    {");
        foreach (MemberBinding entry in entries)
        {
            sb.Append("        new(").Append(Literal(entry.ExternalName)).Append(", ").Append(Literal(entry.TypeName)).Append(", ").Append(Literal(entry.MemberName))
                .Append(", static (target, value) => ((").Append(entry.TypeName).Append(")target).").Append(EscapeIdentifier(entry.MemberName))
                .Append(" = ").Append(entry.Parser).AppendLine("),");
        }

        sb.AppendLine("    };");
    }

    private static void EmitCommands(StringBuilder sb, List<Command> entries)
    {
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.GeneratedConsoleCommand> ConsoleCommands { get; } = new global::Aibou.ComponentModel.GeneratedConsoleCommand[]");
        sb.AppendLine("    {");
        foreach (Command entry in entries)
        {
            sb.Append("        new(").Append(Literal(entry.Name)).Append(", ").Append(Literal(entry.TypeName)).Append(", ")
                .Append(Literal(entry.MethodName)).Append(", ").Append(entry.ParameterParsers.Length)
                .Append(", static arguments => ").Append(entry.TypeName).Append('.').Append(EscapeIdentifier(entry.MethodName)).Append('(');
            for (int i = 0; i < entry.ParameterParsers.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(string.Format(CultureInfo.InvariantCulture, entry.ParameterParsers[i], i));
            }

            sb.AppendLine(")),");
        }

        sb.AppendLine("    };");
        sb.AppendLine("    public static bool TryGetConsoleCommand(string name, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out global::Aibou.ComponentModel.GeneratedConsoleCommand? command)");
        sb.AppendLine("    {");
        sb.AppendLine("        foreach (global::Aibou.ComponentModel.GeneratedConsoleCommand candidate in ConsoleCommands.Span)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (global::System.String.Equals(candidate.Name, name, global::System.StringComparison.Ordinal)) { command = candidate; return true; }");
        sb.AppendLine("        }");
        sb.AppendLine("        command = null;");
        sb.AppendLine("        return false;");
        sb.AppendLine("    }");
    }

    private static void EmitAssets(StringBuilder sb, List<AssetReference> entries)
    {
        sb.AppendLine("    public static global::System.ReadOnlyMemory<global::Aibou.ComponentModel.GeneratedAssetReference> AssetReferences { get; } = new global::Aibou.ComponentModel.GeneratedAssetReference[]");
        sb.AppendLine("    {");
        foreach (AssetReference entry in entries)
        {
            sb.Append("        new(").Append(Literal(entry.Path)).Append(", ").Append(Literal(entry.TypeName)).Append(", ").Append(Literal(entry.MemberName)).AppendLine("),");
        }

        sb.AppendLine("    };");
    }

    private static string EscapeIdentifier(string value) =>
        SyntaxFacts.GetKeywordKind(value) == SyntaxKind.None ? value : "@" + value;

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private sealed record Dependency(string SystemTypeName, string DependencyTypeName, bool Before, Location? Location);
    private sealed record MemberBinding(
        string ExternalName,
        string TypeName,
        string MemberName,
        string MemberTypeName,
        bool IsField,
        string Parser,
        Location? Location);
    private sealed record Command(string Name, string TypeName, string MethodName, string[] ParameterParsers, Location? Location);
    private sealed record AssetReference(string Path, string TypeName, string MemberName, Location? Location);
}
