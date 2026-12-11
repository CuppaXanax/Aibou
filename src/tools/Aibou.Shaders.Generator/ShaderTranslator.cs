using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Translates one <c>[AibouShader]</c> class into a cache-friendly <see cref="ShaderResult"/>.
    /// </summary>
    internal static class ShaderTranslator
    {
        public static ShaderResult Translate(INamedTypeSymbol type, AttributeData attribute, Compilation compilation, CancellationToken cancellationToken)
        {
            var context = new TranslationContext(compilation, type);
            string name = type.Name;
            int targets = 3;
            string? hlslPath = null;
            string? wgslPath = null;
            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                switch (argument.Key)
                {
                    case "Name" when argument.Value.Value is string value && value.Length > 0:
                        name = value;
                        break;
                    case "Targets" when argument.Value.Value is int value:
                        targets = value;
                        break;
                    case "HlslPath" when argument.Value.Value is string value && value.Length > 0:
                        hlslPath = value;
                        break;
                    case "WgslPath" when argument.Value.Value is string value && value.Length > 0:
                        wgslPath = value;
                        break;
                }
            }

            string ns = type.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : string.Empty;
            string hintName = (ns.Length > 0 ? ns + "." : string.Empty) + type.Name + ".g.cs";
            Location? location = type.Locations.FirstOrDefault();
            bool canEmit = true;
            if (type.ContainingType is not null || type.IsGenericType)
            {
                context.Report("AIBOU001", "[AibouShader] classes must be non-nested, non-generic static partial classes", location);
                canEmit = false;
            }
            else if (!type.IsStatic || !IsPartial(type))
            {
                context.Report("AIBOU001", "[AibouShader] classes must be declared 'static partial'", location);
                canEmit = false;
            }

            if ((targets & 3) == 0)
            {
                context.Report("AIBOU001", "[AibouShader] must target HLSL, WGSL or both", location);
                targets = 1;
            }

            List<IMethodSymbol> entries = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "ShaderEntryAttribute"))
                .ToList();
            if (entries.Count == 0)
            {
                context.Report("AIBOU001", "[AibouShader] class '" + type.Name + "' declares no [ShaderEntry] methods", location);
            }

            var entryInfos = new List<EntryInfo>();
            foreach (IMethodSymbol entry in entries)
            {
                AttributeData? entryAttribute = TranslationContext.GetAttribute(entry, "ShaderEntryAttribute");
                int stage = entryAttribute?.ConstructorArguments.Length > 0 && entryAttribute.ConstructorArguments[0].Value is int s ? s : 0;
                AttributeData? threads = TranslationContext.GetAttribute(entry, "NumThreadsAttribute");
                int Arg(int index, int fallback) => threads is not null && threads.ConstructorArguments.Length > index && threads.ConstructorArguments[index].Value is int v ? v : fallback;
                entryInfos.Add(threads is null ? new EntryInfo(entry.Name, stage, 0, 0, 0) : new EntryInfo(entry.Name, stage, Arg(0, 1), Arg(1, 1), Arg(2, 1)));
                if (!entry.IsStatic)
                {
                    context.Report("AIBOU001", "Shader entry points must be static", entry.Locations.FirstOrDefault());
                }
            }

            string? hlsl = null;
            string? wgsl = null;
            bool usesInt64 = false;
            if ((targets & 1) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var emitter = new ShaderEmitter(context, ShaderLanguage.Hlsl, new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default));
                hlsl = emitter.Emit(entries);
                usesInt64 |= emitter.UsesInt64;
                context.AddRange(emitter.Diagnostics);
            }

            if ((targets & 2) != 0)
            {
                var atomics = new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
                ShaderEmitter emitter;
                int attempts = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    emitter = new ShaderEmitter(context, ShaderLanguage.Wgsl, atomics);
                    wgsl = emitter.Emit(entries);
                    int before = atomics.Count;
                    atomics.UnionWith(emitter.DiscoveredAtomicFields);
                    if (atomics.Count == before || ++attempts > 8)
                    {
                        break;
                    }
                }

                context.AddRange(emitter.Diagnostics);
            }

            return new ShaderResult(
                ns,
                type.Name,
                hintName,
                name,
                targets & 3,
                hlslPath,
                wgslPath,
                canEmit ? hlsl : null,
                canEmit ? wgsl : null,
                usesInt64 ? "6_6" : "6_0",
                new EquatableArray<EntryInfo>(entryInfos.ToImmutableArray()),
                new EquatableArray<DiagnosticInfo>(context.Diagnostics.ToImmutableArray()),
                canEmit);
        }

        private static bool IsPartial(INamedTypeSymbol type)
        {
            foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax declaration
                    && declaration.Modifiers.Any(m => m.Text == "partial"))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
