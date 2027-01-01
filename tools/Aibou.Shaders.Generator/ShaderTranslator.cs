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
            IMethodSymbol[] evaluators = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "SurfaceEvaluatorAttribute"))
                .ToArray();
            IMethodSymbol[] vertexModifiers = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "VertexModifierAttribute"))
                .ToArray();
            IMethodSymbol[] coverageEvaluators = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "CoverageEvaluatorAttribute"))
                .ToArray();
            IMethodSymbol[] lightEvaluators = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "LightEvaluatorAttribute"))
                .ToArray();
            IMethodSymbol[] lighting = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => TranslationContext.HasAttribute(m, "SurfaceLightingAttribute"))
                .ToArray();
            IMethodSymbol? evaluator = evaluators.FirstOrDefault();
            var surfaceFunctions = new List<IMethodSymbol>();
            float maxDisplacement = 0.0f;
            IMethodSymbol? vertexModifier = null;
            bool hasCoverage = coverageEvaluators.Length > 0;
            bool hasLightEvaluator = lightEvaluators.Length > 0;
            if (evaluators.Length > 1)
            {
                context.Report("AIBOU093", "Multiple [SurfaceEvaluator] providers are ambiguous; declare exactly one", evaluators[1].Locations.FirstOrDefault());
                canEmit = false;
                evaluator = null;
            }
            if (evaluator is not null)
            {
                INamedTypeSymbol? values = compilation.GetTypeByMetadataName("Aibou.Shaders.SurfaceValues");
                if (!IsSurfaceFunction(evaluator, "Evaluate", values, new[] { values }) ||
                    entries.Count != 0 || template || requiredFeatures != 0)
                {
                    context.Report("AIBOU092", "Declare one stage-independent [SurfaceEvaluator] static SurfaceValues Evaluate(SurfaceValues input) without shader entries, templates or feature requirements", evaluator.Locations.FirstOrDefault());
                    canEmit = false;
                    evaluator = null;
                }
                else
                {
                    surfaceFunctions.Add(evaluator);
                }
            }

            if (vertexModifiers.Length > 1)
            {
                context.Report("AIBOU093", "Multiple [VertexModifier] providers are ambiguous; declare exactly one", vertexModifiers[1].Locations.FirstOrDefault());
                canEmit = false;
            }
            else if (vertexModifiers.Length == 1)
            {
                IMethodSymbol modifier = vertexModifiers[0];
                INamedTypeSymbol? float3 = compilation.GetTypeByMetadataName("Aibou.Shaders.Float3");
                INamedTypeSymbol? float2 = compilation.GetTypeByMetadataName("Aibou.Shaders.Float2");
                INamedTypeSymbol? float4 = compilation.GetTypeByMetadataName("Aibou.Shaders.Float4");
                AttributeData? modifierAttribute = TranslationContext.GetAttribute(modifier, "VertexModifierAttribute");
                object? displacement = modifierAttribute?.ConstructorArguments.FirstOrDefault().Value;
                ITypeSymbol?[] legacyParameters =
                {
                    float3, float3, float3, float2, compilation.GetSpecialType(SpecialType.System_Single),
                };
                ITypeSymbol?[] customParameters =
                {
                    float3, float3, float3, float2, compilation.GetSpecialType(SpecialType.System_Single),
                    float4, float4, float4, float4,
                };
                if ((!IsSurfaceFunction(modifier, "Displace", float3, legacyParameters) &&
                     !IsSurfaceFunction(modifier, "Displace", float3, customParameters)) ||
                    displacement is not float maximum || float.IsNaN(maximum) || float.IsInfinity(maximum) || maximum <= 0.0f)
                {
                    context.Report("AIBOU092", "[VertexModifier] must declare [VertexModifier(maxDisplacement)] with a finite positive limit and static Float3 Displace(Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time) or the same signature followed by Float4 custom0, Float4 custom1, Float4 custom2, Float4 custom3", modifier.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    surfaceFunctions.Add(modifier);
                    vertexModifier = modifier;
                    maxDisplacement = maximum;
                }
            }

            if (coverageEvaluators.Length > 1)
            {
                context.Report("AIBOU093", "Multiple [CoverageEvaluator] providers are ambiguous; declare exactly one", coverageEvaluators[1].Locations.FirstOrDefault());
                canEmit = false;
            }
            else if (coverageEvaluators.Length == 1)
            {
                IMethodSymbol coverage = coverageEvaluators[0];
                INamedTypeSymbol? float2 = compilation.GetTypeByMetadataName("Aibou.Shaders.Float2");
                ITypeSymbol scalar = compilation.GetSpecialType(SpecialType.System_Single);
                if (!IsSurfaceFunction(coverage, "Coverage", scalar, new ITypeSymbol?[] { float2, scalar }))
                {
                    context.Report("AIBOU092", "[CoverageEvaluator] must declare static float Coverage(Float2 texCoord, float alpha) as a stage-independent surface function", coverage.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    surfaceFunctions.Add(coverage);
                }
            }

            if (lightEvaluators.Length > 1)
            {
                context.Report("AIBOU093", "Multiple [LightEvaluator] providers are ambiguous; declare exactly one", lightEvaluators[1].Locations.FirstOrDefault());
                canEmit = false;
            }
            else if (lightEvaluators.Length == 1)
            {
                IMethodSymbol lightEvaluator = lightEvaluators[0];
                INamedTypeSymbol? float3 = compilation.GetTypeByMetadataName("Aibou.Shaders.Float3");
                ITypeSymbol scalar = compilation.GetSpecialType(SpecialType.System_Single);
                if (!IsSurfaceFunction(lightEvaluator, "EvaluateLight", float3, new ITypeSymbol?[] { float3, float3, float3, float3, scalar }))
                {
                    context.Report("AIBOU092", "[LightEvaluator] must declare static Float3 EvaluateLight(Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness) as a stage-independent surface function", lightEvaluator.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    surfaceFunctions.Add(lightEvaluator);
                }
            }

            bool hasSurfaceLighting = lighting.Length != 0;
            if (lighting.Length > 1)
            {
                context.Report("AIBOU093", "Multiple [SurfaceLighting] providers are ambiguous; declare exactly one", lighting[1].Locations.FirstOrDefault());
                canEmit = false;
                hasSurfaceLighting = false;
            }
            else if (hasSurfaceLighting)
            {
                INamedTypeSymbol? color = compilation.GetTypeByMetadataName("Aibou.Shaders.Float3");
                INamedTypeSymbol? surface = compilation.GetTypeByMetadataName("Aibou.Shaders.SurfaceValues");
                INamedTypeSymbol? lights = compilation.GetTypeByMetadataName("Aibou.Shaders.LightValues");
                if (evaluator is null || hasLightEvaluator || !IsSurfaceFunction(lighting[0], "Light", color, new ITypeSymbol?[] { surface, lights }))
                {
                    context.Report("AIBOU092", "[SurfaceLighting] requires static Float3 Light(SurfaceValues surface, LightValues lights), a [SurfaceEvaluator] and no [LightEvaluator]", lighting[0].Locations.FirstOrDefault());
                    canEmit = false;
                    hasSurfaceLighting = false;
                }
                else
                {
                    surfaceFunctions.Add(lighting[0]);
                }
            }

            bool hasNewSurfaceProviders = hasSurfaceLighting || vertexModifiers.Length > 0 || coverageEvaluators.Length > 0 || lightEvaluators.Length > 0;
            bool hasSurfaceFunctions = evaluator is not null || hasNewSurfaceProviders;
            if ((evaluator is not null || hasNewSurfaceProviders) &&
                (entries.Count != 0 || template || requiredFeatures != 0 ||
                 TranslationContext.HasAttribute(type, "ShaderProgramAttribute") ||
                 TranslationContext.HasAttribute(type, "ShaderSurfacePassAttribute")))
            {
                string message = !hasNewSurfaceProviders
                    ? "Declare one stage-independent [SurfaceEvaluator] static SurfaceValues Evaluate(SurfaceValues input) without shader entries, templates or feature requirements"
                    : "Surface functions require one Standard surface without shader entries, templates, programs, pass overrides, or feature requirements";
                context.Report("AIBOU092", message, evaluator?.Locations.FirstOrDefault() ?? location);
                canEmit = false;
            }
            if (entries.Count == 0 && !template && evaluators.Length == 0 &&
                vertexModifiers.Length == 0 && coverageEvaluators.Length == 0 && lightEvaluators.Length == 0 && lighting.Length == 0)
            {
                context.Report("AIBOU001", "[AibouShader] class '" + type.Name + "' declares no [ShaderEntry] methods", location);
            }

            foreach (IMethodSymbol method in entries.Concat(vertexModifiers).Concat(coverageEvaluators).Concat(lightEvaluators).Concat(lighting))
            {
                if (SurfaceResourceUsage.UsesCustom0(method, compilation))
                {
                    context.Report(
                        "AIBOU092",
                        "SurfaceResources.SampleCustom0 can only be used by [SurfaceEvaluator] Evaluate(SurfaceValues input) and its reachable helpers",
                        method.Locations.FirstOrDefault());
                    canEmit = false;
                }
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
            var entryHlslSourceReferences = new EquatableArray<ShaderSourceReference>[entries.Count];
            var entryWgslSourceReferences = new EquatableArray<ShaderSourceReference>[entries.Count];
            EquatableArray<ShaderSourceReference> hlslSourceReferences = default;
            EquatableArray<ShaderSourceReference> wgslSourceReferences = default;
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
                hlsl = hlslEmitter.Emit(entries, evaluator, surfaceFunctions, vertexModifier);
                hlslSourceReferences = new EquatableArray<ShaderSourceReference>(hlslEmitter.SourceReferences.ToImmutableArray());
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
                entryHlslSourceReferences[i] = new EquatableArray<ShaderSourceReference>(entryEmitter.SourceReferences.ToImmutableArray());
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
                    string emittedWgsl = emitter.Emit(entries, evaluator, surfaceFunctions, vertexModifier);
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
                    wgslSourceReferences = new EquatableArray<ShaderSourceReference>(emitter.SourceReferences.ToImmutableArray());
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
                    entryWgslSourceReferences[i] = new EquatableArray<ShaderSourceReference>(entryEmitter.SourceReferences.ToImmutableArray());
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

            bool hasBindingDeclarations = type.GetMembers().OfType<IFieldSymbol>().Any(field =>
                TranslationContext.HasAttribute(field, "ShaderBindingAttribute") ||
                TranslationContext.HasAttribute(field, "ConstantBufferAttribute") ||
                TranslationContext.HasAttribute(field.Type, "ConstantBufferAttribute"));
            bool hasGeneratedBindings = bindingInfos.Count != 0 ||
                (hlslEmitter?.Bindings.Count ?? 0) != 0;
            if ((evaluator is not null || hasNewSurfaceProviders) &&
                (requiredFeatures != 0 || hasGeneratedBindings || hasBindingDeclarations))
            {
                string message = !hasNewSurfaceProviders
                    ? "Surface evaluators cannot declare or use bindings or require advanced features"
                    : "Surface functions cannot declare or use bindings or require advanced features";
                context.Report("AIBOU092", message, surfaceFunctions.FirstOrDefault()?.Locations.FirstOrDefault());
                canEmit = false;
            }

            string profile = (requiredFeatures & (Int64Feature | BindlessResourcesFeature)) != 0
                ? "6_6"
                : (requiredFeatures & (RayTracingFeature | MeshShadersFeature)) != 0 ? "6_5" : "6_0";
            ShaderContractBuild contractBuild = ShaderContractBuilder.Build(
                type,
                name,
                logicalPath,
                template || hasSurfaceFunctions,
                false,
                entries,
                entryInfos,
                sharedRequiredFeatures,
                profile,
                context,
                hasEvaluator: evaluator is not null,
                maxDisplacement: maxDisplacement,
                hasCoverage: hasCoverage,
                hasLightEvaluator: hasLightEvaluator,
                hasSurfaceLighting: hasSurfaceLighting,
                usesCustom0Texture: evaluator is not null && SurfaceResourceUsage.UsesCustom0(evaluator, compilation));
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
                        default,
                        entryHlslSourceReferences[i]));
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
                        new EquatableArray<BindingInfo>(entryBindings.ToImmutableArray()),
                        entryWgslSourceReferences[i]));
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
                HasRHIBindingReferences(compilation),
                compilation.GetTypeByMetadataName("Aibou.Rendering.RenderScene") is not null,
                compilation.GetTypeByMetadataName("Aibou.Content.Assets.AibouMaterial") is not null,
                hlslSourceReferences,
                wgslSourceReferences);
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
                HasRHIBindingReferences(compilation));
        }

        private static bool HasRHIBindingReferences(Compilation compilation) =>
            compilation.GetTypeByMetadataName("Aibou.RHI.IRHICommandList") is not null &&
            compilation.GetTypeByMetadataName("Aibou.RHI.RHIBufferHandle") is not null &&
            compilation.GetTypeByMetadataName("Aibou.RHI.RHITextureHandle") is not null &&
            compilation.GetTypeByMetadataName("Aibou.RHI.RHIBindingKind") is not null &&
            compilation.GetTypeByMetadataName("Aibou.RHI.RHIBindingSamplerType") is not null;

        private static bool IsSurfaceFunction(
            IMethodSymbol method,
            string expectedName,
            ITypeSymbol? expectedReturn,
            IReadOnlyList<ITypeSymbol?> expectedParameters)
        {
            if (expectedReturn is null || method.Name != expectedName || method.IsGenericMethod ||
                !method.IsStatic || method.RefKind != RefKind.None ||
                !SymbolEqualityComparer.Default.Equals(method.ReturnType, expectedReturn) ||
                method.Parameters.Length != expectedParameters.Count ||
                method.Parameters.Where((parameter, index) =>
                    parameter.RefKind != RefKind.None ||
                    !SymbolEqualityComparer.Default.Equals(parameter.Type, expectedParameters[index])).Any() ||
                TranslationContext.HasAttribute(method, "NumThreadsAttribute") ||
                method.GetReturnTypeAttributes().Any(IsStageOnlyAttribute))
            {
                return false;
            }

            foreach (IParameterSymbol parameter in method.Parameters)
            {
                if (parameter.GetAttributes().Any(IsStageOnlyAttribute))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsStageOnlyAttribute(AttributeData attribute) =>
            attribute.AttributeClass?.Name is "SvPositionAttribute" or "SvTargetAttribute" or
                "SvVertexIdAttribute" or "SvInstanceIdAttribute" or "SvGroupIdAttribute" or
                "SvGroupThreadIdAttribute" or "SvDispatchThreadIdAttribute" or
                "SvIsFrontFaceAttribute" or "VertexInputAttribute";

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
