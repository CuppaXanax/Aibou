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
            string? logicalPath = null;
            bool template = false;
            if (attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string explicitName &&
                !string.IsNullOrWhiteSpace(explicitName))
            {
                name = explicitName;
            }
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
                    case "LogicalPath" when argument.Value.Value is string value && value.Length > 0:
                        logicalPath = value;
                        break;
                    case "Template" when argument.Value.Value is bool value:
                        template = value;
                        break;
                }
            }

            logicalPath ??= name;
            string? hlslPath = (targets & 1) != 0 ? TranslationContext.VirtualPath(logicalPath, ShaderLanguage.Hlsl, module: false) : null;
            string? wgslPath = (targets & 2) != 0 ? TranslationContext.VirtualPath(logicalPath, ShaderLanguage.Wgsl, module: false) : null;
            EmitMode mode = template ? EmitMode.Template : EmitMode.Flatten;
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
            bool usesRayQuery = false;
            var bindingInfos = new List<BindingInfo>();
            if ((targets & 1) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var emitter = new ShaderEmitter(context, ShaderLanguage.Hlsl, new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default), mode, hlslPath);
                hlsl = emitter.Emit(entries);
                usesInt64 |= emitter.UsesInt64;
                usesRayQuery |= emitter.UsesRayQuery;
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
                    emitter = new ShaderEmitter(context, ShaderLanguage.Wgsl, atomics, mode, wgslPath);
                    wgsl = emitter.Emit(entries);
                    int before = atomics.Count;
                    atomics.UnionWith(emitter.DiscoveredAtomicFields);
                    if (atomics.Count == before || ++attempts > 8)
                    {
                        break;
                    }
                }

                context.AddRange(emitter.Diagnostics);

                int stageMask = 0;
                foreach (EntryInfo e in entryInfos)
                {
                    stageMask |= e.Stage switch
                    {
                        0 => 1, // Vertex
                        1 => 2, // Fragment
                        2 => 4, // Compute
                        _ => 1,
                    };
                }

                if (stageMask == 0)
                {
                    stageMask = 3; // AllGraphics
                }

                foreach (BindingInfo b in emitter.Bindings)
                {
                    // WebGPU prohibits read-write storage buffers in vertex stage visibility.
                    int vis = b.Kind == 2 ? (stageMask & ~1) : stageMask;
                    if (vis == 0)
                    {
                        vis = b.Kind == 2 ? 2 : 3;
                    }

                    bindingInfos.Add(b with { Visibility = vis });
                }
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
                usesInt64 ? "6_6" : (usesRayQuery || entryInfos.Any(e => e.Stage is 3 or 4)) ? "6_5" : "6_0",
                new EquatableArray<EntryInfo>(entryInfos.ToImmutableArray()),
                new EquatableArray<BindingInfo>(bindingInfos.ToImmutableArray()),
                new EquatableArray<DiagnosticInfo>(context.Diagnostics.ToImmutableArray()),
                canEmit,
                !template);
        }

        /// <summary>
        /// Translates one <c>[ShaderModule]</c> source module, which publishes its members as include files under the logical
        /// paths derived from its backend-independent logical path.
        /// </summary>
        public static ShaderResult? TranslateModule(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
        {
            string? hlslPath = TranslationContext.SourceModulePath(type, ShaderLanguage.Hlsl);
            string? wgslPath = TranslationContext.SourceModulePath(type, ShaderLanguage.Wgsl);
            if (hlslPath is null && wgslPath is null)
            {
                return null;
            }

            var context = new TranslationContext(compilation, type);
            string ns = type.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : string.Empty;
            string hintName = (ns.Length > 0 ? ns + "." : string.Empty) + type.Name + ".g.cs";
            Location? location = type.Locations.FirstOrDefault();
            bool canEmit = true;
            if (type.ContainingType is not null || type.IsGenericType || !type.IsStatic || !IsPartial(type))
            {
                context.Report("AIBOU001", "[ShaderModule] classes that publish source paths must be non-nested, non-generic static partial classes", location);
                canEmit = false;
            }

            string? hlsl = null;
            string? wgsl = null;
            IReadOnlyList<BindingInfo> moduleBindings = System.Array.Empty<BindingInfo>();
            if (hlslPath is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var emitter = new ShaderEmitter(context, ShaderLanguage.Hlsl, new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default), EmitMode.Module, hlslPath);
                hlsl = emitter.EmitModule();
                context.AddRange(emitter.Diagnostics);
            }

            if (wgslPath is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var emitter = new ShaderEmitter(context, ShaderLanguage.Wgsl, new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default), EmitMode.Module, wgslPath);
                wgsl = emitter.EmitModule();
                moduleBindings = emitter.Bindings;
                context.AddRange(emitter.Diagnostics);
            }

            return new ShaderResult(
                ns,
                type.Name,
                hintName,
                type.Name,
                (hlslPath is null ? 0 : 1) | (wgslPath is null ? 0 : 2),
                hlslPath,
                wgslPath,
                canEmit ? hlsl : null,
                canEmit ? wgsl : null,
                "6_0",
                new EquatableArray<EntryInfo>(ImmutableArray<EntryInfo>.Empty),
                new EquatableArray<BindingInfo>(moduleBindings.ToImmutableArray()),
                new EquatableArray<DiagnosticInfo>(context.Diagnostics.ToImmutableArray()),
                canEmit,
                false);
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
