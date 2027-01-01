using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Aibou.Shaders.Generator;

[Generator]
public sealed class CharacterModelGenerator : IIncrementalGenerator
{
    private const string Prefix = "Aibou.Model.";
    private static readonly DiagnosticDescriptor Invalid = new("AIBOUM001", "Invalid character model",
        "Model '{0}' needs a simple identifier and a public static parameterless AnimeCharacter builder on a non-generic top-level public type; VRM requires Author and an absolute License URL",
        "Aibou.Models", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Duplicate = new("AIBOUM002", "Duplicate character model",
        "Character identifier '{0}' is already declared (case insensitive)", "Aibou.Models", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var declarations = context.SyntaxProvider.ForAttributeWithMetadataName(
            "Aibou.Rendering.Anime.CharacterModelAttribute", static (node, _) => node is MethodDeclarationSyntax,
            static (entry, _) => ((IMethodSymbol)entry.TargetSymbol, entry.Attributes[0]));
        var imported = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var names = ImmutableArray.CreateBuilder<string>();
            foreach (var reference in compilation.References.Where(r => r.Properties.Aliases.Contains("AibouModels")))
            {
                if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
                {
                    continue;
                }

                foreach (var attribute in assembly.GetAttributes())
                {
                    if (attribute.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute" &&
                        attribute.ConstructorArguments[0].Value is string key && key.StartsWith(Prefix, StringComparison.Ordinal))
                    {
                        names.Add(key.Substring(Prefix.Length));
                    }
                }
            }
            return names.ToImmutable();
        });
        context.RegisterSourceOutput(declarations.Collect().Combine(imported), static (output, inputs) =>
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var code = new StringBuilder();
            foreach (string name in inputs.Right)
            {
                if (!names.Add(name))
                {
                    output.ReportDiagnostic(Diagnostic.Create(Duplicate, Location.None, name));
                }
            }

            foreach (var (method, attribute) in inputs.Left)
            {
                string name = attribute.ConstructorArguments.FirstOrDefault().Value as string ?? "";
                object? Option(string key) => attribute.NamedArguments.FirstOrDefault(pair => pair.Key == key).Value.Value;
                var type = method.ContainingType;
                if (!SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
                    name.Any(c => !char.IsLetterOrDigit(c) && c != '_') ||
                    name == "Characters" || type.ContainingType != null || type.IsGenericType ||
                    type.DeclaredAccessibility != Accessibility.Public || method.DeclaredAccessibility != Accessibility.Public ||
                    !method.IsStatic || method.IsGenericMethod || method.Parameters.Length != 0 || method.IsAbstract ||
                    method.ReturnsByRef || method.ReturnsByRefReadonly ||
                    method.ReturnType.ToDisplayString() != "Aibou.Rendering.Anime.AnimeCharacter" ||
                    (Option("Vrm") is true && (string.IsNullOrWhiteSpace(Option("Author") as string) ||
                        !Uri.TryCreate(Option("License") as string, UriKind.Absolute, out _))))
                {
                    output.ReportDiagnostic(Diagnostic.Create(Invalid, method.Locations[0], name));
                    continue;
                }
                if (!names.Add(name))
                {
                    output.ReportDiagnostic(Diagnostic.Create(Duplicate, method.Locations[0], name));
                    continue;
                }
                string typeName = type.ToDisplayString().Replace("@", "");
                code.AppendLine($"[assembly: global::System.Reflection.AssemblyMetadata(\"{Prefix}{name}\", \"{typeName}:{method.Name}\")]");
            }
            if (names.Count == 0)
            {
                return;
            }

            code.AppendLine("namespace Aibou.Generated { internal static class Characters {");
            foreach (string name in names)
            {
                code.AppendLine($"internal static global::Aibou.Rendering.Anime.CharacterAsset {name} => new(\"Models/{name}.aibouchar\");");
            }

            code.AppendLine("} }");
            output.AddSource("Characters.g.cs", SourceText.From(code.ToString(), Encoding.UTF8));
        });
    }
}
