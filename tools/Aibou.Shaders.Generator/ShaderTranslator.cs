using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Aibou.Shaders.Contracts;
using Microsoft.CodeAnalysis;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Translates shader and source-module declarations into supported target languages.
    /// </summary>
    internal static class ShaderTranslator
    {
        private const int Int64Feature = 1 << 0;
        private const int RayTracingFeature = 1 << 1;
        private const int MeshShadersFeature = 1 << 2;
        private const int BindlessResourcesFeature = 1 << 3;
        private const int WaveOperationsFeature = 1 << 4;
        private const int KnownFeatures =
            Int64Feature | RayTracingFeature | MeshShadersFeature | BindlessResourcesFeature | WaveOperationsFeature;
        private const int WgslUnsupportedFeatures = KnownFeatures;

        public static ShaderResult Translate(
            INamedTypeSymbol type,
            AttributeData attribute,
            Compilation compilation,
            CancellationToken cancellationToken)
        {
            var context = new TranslationContext(compilation, type);
            string name = type.Name;
            int requiredFeatures = GetRequiredFeatures(attribute);
            uint sharedRequiredFeatures = unchecked((uint)requiredFeatures);
            string? logicalPath = null;
            bool template = false;
            if (attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is string explicitName &&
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
                    case "LogicalPath" when argument.Value.Value is string value && value.Length > 0:
                        logicalPath = value;
                        break;
                    case "Template" when argument.Value.Value is bool value:
                        template = value;
                        break;
                }
            }

            logicalPath ??= name;
            string? hlslPath = TranslationContext.VirtualPath(logicalPath, ShaderLanguage.Hlsl, module: false);
            string? candidateWgslPath = TranslationContext.VirtualPath(logicalPath, ShaderLanguage.Wgsl, module: false);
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

            List<IMethodSymbol> entries = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "ShaderEntryAttribute"))
                .ToList();
            if (entries.Count == 0 && !template)
            {
                context.Report("AIBOU001", "[AibouShader] class '" + type.Name + "' declares no [ShaderEntry] methods", location);
            }

            var entryInfos = new List<EntryInfo>();
            foreach (IMethodSymbol entry in entries)
            {
                AttributeData? entryAttribute = TranslationContext.GetAttribute(entry, "ShaderEntryAttribute");
                int stage = entryAttribute?.ConstructorArguments.Length > 0 && entryAttribute.ConstructorArguments[0].Value is int s ? s : 0;
                AttributeData? threads = TranslationContext.GetAttribute(entry, "NumThreadsAttribute");
                int Arg(int index, int fallback) =>
                    threads is not null && threads.ConstructorArguments.Length > index && threads.ConstructorArguments[index].Value is int v
                        ? v
                        : fallback;
                int entryFeatures = requiredFeatures | (stage is 3 or 4 ? MeshShadersFeature : 0);
                entryInfos.Add(threads is null
                    ? new EntryInfo(entry.Name, stage, 0, 0, 0, entryFeatures)
                    : new EntryInfo(entry.Name, stage, Arg(0, 1), Arg(1, 1), Arg(2, 1), entryFeatures));
                if (!entry.IsStatic)
                {
                    context.Report("AIBOU001", "Shader entry points must be static", entry.Locations.FirstOrDefault());
                }
            }

            string stableContractId = ShaderStableIds.ForSymbol(type, "shader/" + name, context);
            string? hlsl = null;
            string? wgsl = null;
            var bindingInfos = new List<BindingInfo>();
            var entryHlslSources = new string?[entries.Count];
            ShaderEmitter? hlslEmitter = null;
            if (hlslPath is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hlslEmitter = new ShaderEmitter(
                    context,
                    ShaderLanguage.Hlsl,
                    new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default),
                    mode,
                    hlslPath);
                hlsl = hlslEmitter.Emit(entries);
                context.AddRange(hlslEmitter.Diagnostics);
            }

            for (int i = 0; i < entries.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryContext = new TranslationContext(compilation, type);
                string entryId = ShaderStableIds.ForSymbol(entries[i], "entry/" + stableContractId + "/" + entries[i].Name, entryContext);
                string entryPath = TranslationContext.VirtualPath(logicalPath!.TrimEnd('/') + "/entries/" + entryId, ShaderLanguage.Hlsl, module: false);
                var entryEmitter = new ShaderEmitter(
                    entryContext,
                    ShaderLanguage.Hlsl,
                    new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default),
                    mode,
                    entryPath);
                entryHlslSources[i] = entryEmitter.Emit(new[] { entries[i] });
                entryInfos[i] = entryInfos[i] with
                {
                    RequiredFeatures = entryInfos[i].RequiredFeatures | EmitterFeatures(entryEmitter),
                };
            }

            if (hlslEmitter is not null)
            {
                requiredFeatures |= EmitterFeatures(hlslEmitter);
            }

            foreach (EntryInfo entry in entryInfos)
            {
                requiredFeatures |= entry.RequiredFeatures;
            }

            bool wgslCompatible = (requiredFeatures & WgslUnsupportedFeatures) == 0 &&
                                  (requiredFeatures & ~KnownFeatures) == 0;
            var entryWgslSources = new string?[entries.Count];
            var entryWgslBindings = new List<BindingInfo>[entries.Count];
            if (candidateWgslPath is not null)
            {
                var atomics = new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
                ShaderEmitter emitter;
                int attempts = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    emitter = new ShaderEmitter(context, ShaderLanguage.Wgsl, atomics, mode, candidateWgslPath);
                    string emittedWgsl = emitter.Emit(entries);
                    int before = atomics.Count;
                    atomics.UnionWith(emitter.DiscoveredAtomicFields);
                    if (atomics.Count == before || ++attempts > 8)
                    {
                        wgsl = wgslCompatible ? emittedWgsl : null;
                        break;
                    }
                }

                if (wgslCompatible)
                {
                    context.AddRange(emitter.Diagnostics);
                }

                int stageMask = 0;
                foreach (EntryInfo entry in entryInfos)
                {
                    stageMask |= entry.Stage switch
                    {
                        0 => 1,
                        1 => 2,
                        2 => 4,
                        _ => 1,
                    };
                }

                if (stageMask == 0)
                {
                    stageMask = 3;
                }

                if (wgslCompatible)
                {
                    foreach (BindingInfo binding in emitter.Bindings)
                    {
                        int visibility = binding.Kind == 2 ? (stageMask & ~1) : stageMask;
                        if (visibility == 0)
                        {
                            visibility = binding.Kind == 2 ? 2 : 3;
                        }

                        bindingInfos.Add(binding with { Visibility = visibility });
                    }
                }

                for (int i = 0; i < entries.Count; i++)
                {
                    int entryFeatures = entryInfos[i].RequiredFeatures;
                    bool entryWgslCompatible = (entryFeatures & WgslUnsupportedFeatures) == 0 &&
                                               (entryFeatures & ~KnownFeatures) == 0;
                    if (!entryWgslCompatible)
                    {
                        continue;
                    }

                    var entryAtomics = new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
                    ShaderEmitter entryEmitter;
                    string emittedEntry;
                    int entryAttempts = 0;
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string entryId = ShaderStableIds.ForSymbol(entries[i], "entry/" + stableContractId + "/" + entries[i].Name, context);
                        string entryPath = TranslationContext.VirtualPath(logicalPath!.TrimEnd('/') + "/entries/" + entryId, ShaderLanguage.Wgsl, module: false);
                        entryEmitter = new ShaderEmitter(context, ShaderLanguage.Wgsl, entryAtomics, mode, entryPath);
                        emittedEntry = entryEmitter.Emit(new[] { entries[i] });
                        int before = entryAtomics.Count;
                        entryAtomics.UnionWith(entryEmitter.DiscoveredAtomicFields);
                        if (entryAtomics.Count == before || ++entryAttempts > 8)
                        {
                            break;
                        }
                    }

                    entryWgslSources[i] = emittedEntry;
                    context.AddRange(entryEmitter.Diagnostics);
                    int entryStageMask = entryInfos[i].Stage switch
                    {
                        0 => 1,
                        1 => 2,
                        2 => 4,
                        _ => 1,
                    };
                    entryWgslBindings[i] = entryEmitter.Bindings
                        .Select(binding =>
                        {
                            int visibility = binding.Kind == 2 ? (entryStageMask & ~1) : entryStageMask;
                            if (visibility == 0)
                            {
                                visibility = binding.Kind == 2 ? 2 : 3;
                            }

                            return binding with { Visibility = visibility };
                        })
                        .ToList();
                }
            }

            string profile = (requiredFeatures & (Int64Feature | BindlessResourcesFeature)) != 0
                ? "6_6"
                : (requiredFeatures & (RayTracingFeature | MeshShadersFeature)) != 0 ? "6_5" : "6_0";
            ShaderContractBuild contractBuild = ShaderContractBuilder.Build(
                type,
                name,
                logicalPath,
                template,
                false,
                entries,
                entryInfos,
                sharedRequiredFeatures,
                profile,
                context);
            var entryArtifacts = new List<EntryArtifactInfo>();
            for (int i = 0; i < contractBuild.Entries.Count; i++)
            {
                EntryInfo entry = contractBuild.Entries.Items[i];
                string entryBasePath = logicalPath!.TrimEnd('/') + "/entries/" + entry.AssetId;
                if (entryHlslSources[i] is { } entryHlsl)
                {
                    string artifactPath = TranslationContext.VirtualPath(entryBasePath, ShaderLanguage.Hlsl, module: false);
                    string entryProfile = ProfileForFeatures(entry.RequiredFeatures);
                    entryArtifacts.Add(new EntryArtifactInfo(
                        (int)ShaderLanguage.Hlsl,
                        entryHlsl,
                        artifactPath,
                        entryProfile,
                        ShaderArtifactFingerprint.Compute((int)ShaderLanguage.Hlsl, entryProfile, entryHlsl, new[] { entry.AssetId }),
                        entry.AssetId,
                        default));
                }

                if (entryWgslSources[i] is { } entryWgsl)
                {
                    string artifactPath = TranslationContext.VirtualPath(entryBasePath, ShaderLanguage.Wgsl, module: false);
                    IReadOnlyList<BindingInfo> entryBindings = entryWgslBindings[i] is { } bindings
                        ? bindings
                        : Array.Empty<BindingInfo>();
                    entryArtifacts.Add(new EntryArtifactInfo(
                        (int)ShaderLanguage.Wgsl,
                        entryWgsl,
                        artifactPath,
                        null,
                        ShaderArtifactFingerprint.Compute((int)ShaderLanguage.Wgsl, null, entryWgsl, new[] { entry.AssetId }),
                        entry.AssetId,
                        new EquatableArray<BindingInfo>(entryBindings.ToImmutableArray())));
                }
            }
            canEmit &= contractBuild.CanEmit && !HasInvalidContractId(context);
            string contractJson = SerializeContract(contractBuild.Contract, context, location, ref canEmit);

            return new ShaderResult(
                ns,
                type.Name,
                hintName,
                name,
                (hlsl is null ? 0 : 1) | (wgsl is null ? 0 : 2),
                requiredFeatures,
                hlslPath,
                wgsl is null ? null : candidateWgslPath,
                canEmit ? hlsl : null,
                canEmit ? wgsl : null,
                profile,
                contractBuild.Entries,
                new EquatableArray<BindingInfo>(bindingInfos.ToImmutableArray()),
                new EquatableArray<DiagnosticInfo>(context.Diagnostics.ToImmutableArray()),
                canEmit,
                !template,
                contractJson,
                contractBuild.Contract.AssetId,
                contractBuild.Programs,
                contractBuild.Surfaces,
                contractBuild.HasPass,
                contractBuild.StableIds,
                new EquatableArray<EntryArtifactInfo>(entryArtifacts.ToImmutableArray()),
                contractBuild.BindingSetters,
                HasRhiBindingReferences(compilation));
        }

        /// <summary>
        /// Translates one <c>[ShaderModule]</c> source module into supported include artifacts.
        /// </summary>
        public static ShaderResult? TranslateModule(
            INamedTypeSymbol type,
            Compilation compilation,
            CancellationToken cancellationToken)
        {
            string? hlslPath = TranslationContext.SourceModulePath(type, ShaderLanguage.Hlsl);
            string? candidateWgslPath = TranslationContext.SourceModulePath(type, ShaderLanguage.Wgsl);
            if (hlslPath is null && candidateWgslPath is null && !IsPartial(type))
            {
                return null;
            }

            var context = new TranslationContext(compilation, type);
            int requiredFeatures = GetRequiredFeatures(TranslationContext.GetAttribute(type, "ShaderModuleAttribute"));
            uint sharedRequiredFeatures = unchecked((uint)requiredFeatures);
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
                var emitter = new ShaderEmitter(
                    context,
                    ShaderLanguage.Hlsl,
                    new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default),
                    EmitMode.Module,
                    hlslPath);
                hlsl = emitter.EmitModule();
                requiredFeatures |= EmitterFeatures(emitter);
                context.AddRange(emitter.Diagnostics);
            }

            bool wgslCompatible = (requiredFeatures & WgslUnsupportedFeatures) == 0 &&
                                  (requiredFeatures & ~KnownFeatures) == 0;
            if (candidateWgslPath is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var emitter = new ShaderEmitter(
                    context,
                    ShaderLanguage.Wgsl,
                    new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default),
                    EmitMode.Module,
                    candidateWgslPath);
                string emittedWgsl = emitter.EmitModule();
                wgsl = wgslCompatible ? emittedWgsl : null;
                moduleBindings = wgslCompatible ? emitter.Bindings : System.Array.Empty<BindingInfo>();
                if (wgslCompatible)
                {
                    context.AddRange(emitter.Diagnostics);
                }
            }

            string profile = (requiredFeatures & (Int64Feature | BindlessResourcesFeature)) != 0 ? "6_6" : "6_0";
            string? logicalPath = SourceModuleLogicalPath(type);
            ShaderContractBuild contractBuild = ShaderContractBuilder.Build(
                type,
                type.Name,
                logicalPath,
                false,
                true,
                System.Array.Empty<IMethodSymbol>(),
                System.Array.Empty<EntryInfo>(),
                sharedRequiredFeatures,
                profile,
                context);
            canEmit &= contractBuild.CanEmit && !HasInvalidContractId(context);
            string contractJson = SerializeContract(contractBuild.Contract, context, location, ref canEmit);

            return new ShaderResult(
                ns,
                type.Name,
                hintName,
                type.Name,
                (hlsl is null ? 0 : 1) | (wgsl is null ? 0 : 2),
                requiredFeatures,
                hlslPath,
                wgsl is null ? null : candidateWgslPath,
                canEmit ? hlsl : null,
                canEmit ? wgsl : null,
                profile,
                contractBuild.Entries,
                new EquatableArray<BindingInfo>(moduleBindings.ToImmutableArray()),
                new EquatableArray<DiagnosticInfo>(context.Diagnostics.ToImmutableArray()),
                canEmit,
                false,
                contractJson,
                contractBuild.Contract.AssetId,
                contractBuild.Programs,
                contractBuild.Surfaces,
                contractBuild.HasPass,
                contractBuild.StableIds,
                default,
                contractBuild.BindingSetters,
                HasRhiBindingReferences(compilation));
        }

        private static bool HasRhiBindingReferences(Compilation compilation) =>
            compilation.GetTypeByMetadataName("Aibou.Rhi.IRhiCommandList") is not null &&
            compilation.GetTypeByMetadataName("Aibou.Rhi.RhiBufferHandle") is not null &&
            compilation.GetTypeByMetadataName("Aibou.Rhi.RhiTextureHandle") is not null &&
            compilation.GetTypeByMetadataName("Aibou.Rhi.RhiBindingKind") is not null &&
            compilation.GetTypeByMetadataName("Aibou.Rhi.RhiBindingSamplerType") is not null;

        private static string SerializeContract(ShaderContract contract, TranslationContext context, Location? location, ref bool canEmit)
        {
            try
            {
                return ShaderContractCodec.Serialize(contract);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                context.Report("AIBOU091", "Shader contract '" + contract.Name + "' is invalid: " + exception.Message, location);
                canEmit = false;
                return string.Empty;
            }
        }

        private static bool HasInvalidContractId(TranslationContext context) =>
            context.Diagnostics.Any(diagnostic => diagnostic.Id == "AIBOU090");

        private static string? SourceModuleLogicalPath(INamedTypeSymbol type)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(type, "ShaderModuleAttribute");
            if (attribute is null)
            {
                return null;
            }

            if (attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string constructorPath)
            {
                return constructorPath;
            }

            foreach (KeyValuePair<string, TypedConstant> named in attribute.NamedArguments)
            {
                if (named.Key == "LogicalPath" && named.Value.Value is string namedPath)
                {
                    return namedPath;
                }
            }

            return null;
        }

        private static int GetRequiredFeatures(AttributeData? attribute)
        {
            if (attribute is null)
            {
                return 0;
            }

            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                if (argument.Key == "RequiredFeatures" && TryGetEnumValue(argument.Value.Value, out int flags))
                {
                    return flags;
                }
            }

            return 0;
        }

        private static bool TryGetEnumValue(object? value, out int flags)
        {
            if (value is int intValue)
            {
                flags = intValue;
                return true;
            }

            if (value is uint uintValue)
            {
                flags = unchecked((int)uintValue);
                return true;
            }

            flags = 0;
            return false;
        }

        private static int EmitterFeatures(ShaderEmitter emitter)
        {
            int features = 0;
            if (emitter.UsesInt64)
            {
                features |= Int64Feature;
            }

            if (emitter.UsesRayTracing)
            {
                features |= RayTracingFeature;
            }

            if (emitter.UsesMeshShaders)
            {
                features |= MeshShadersFeature;
            }

            if (emitter.UsesBindlessResources)
            {
                features |= BindlessResourcesFeature;
            }

            if (emitter.UsesWaveOperations)
            {
                features |= WaveOperationsFeature;
            }

            return features;
        }

        private static string ProfileForFeatures(int features) =>
            (features & (Int64Feature | BindlessResourcesFeature)) != 0
                ? "6_6"
                : (features & (RayTracingFeature | MeshShadersFeature)) != 0 ? "6_5" : "6_0";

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
