using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Aibou.Shaders.Contracts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aibou.Shaders.Generator
{
    internal sealed record ShaderContractBuild(
        ShaderContract Contract,
        EquatableArray<EntryInfo> Entries,
        EquatableArray<ProgramInfo> Programs,
        EquatableArray<SurfaceInfo> Surfaces,
        EquatableArray<BindingSetterInfo> BindingSetters,
        EquatableArray<string> StableIds,
        bool HasPass,
        bool CanEmit);

    internal static class ShaderContractBuilder
    {
        public static ShaderContractBuild Build(
            INamedTypeSymbol type,
            string name,
            string? logicalPath,
            bool template,
            bool sourceModule,
            IReadOnlyList<IMethodSymbol> methods,
            IReadOnlyList<EntryInfo> entries,
            uint requiredFeatures,
            string minimumProfile,
            TranslationContext context,
            bool hasEvaluator = false,
            float maxDisplacement = 0.0f,
            bool hasCoverage = false,
            bool hasLightEvaluator = false,
            bool hasSurfaceLighting = false,
            bool usesCustom0Texture = false)
        {
            string contractLogicalName = sourceModule
                ? "module/" + SourceModuleName(type)
                : "shader/" + name;
            string contractId = ShaderStableIds.ForSymbol(type, contractLogicalName, context);
            bool canEmit = true;
            ValidateBindings(type, context, ref canEmit);
            var resourcesById = new SortedDictionary<string, ShaderResourceDescriptor>(StringComparer.Ordinal);
            var dependencyMap = new SortedDictionary<string, ShaderDependency>(StringComparer.Ordinal);
            var entriesWithIds = new List<EntryInfo>(entries.Count);
            var entryDescriptors = new List<ShaderContractEntry>(entries.Count);
            var resourceStages = new Dictionary<string, ShaderContractStageMask>(StringComparer.Ordinal);
            var variantNames = new SortedSet<string>(StringComparer.Ordinal);
            var entryNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (IMethodSymbol method in methods)
            {
                if (!entryNames.Add(method.Name))
                {
                    context.Report("AIBOU091", "Shader entry name '" + method.Name + "' is declared more than once", method.Locations.FirstOrDefault());
                    canEmit = false;
                }
            }
            var entryIdsByName = methods
                .GroupBy(method => method.Name, StringComparer.Ordinal)
                .Where(group => group.Count() == 1)
                .ToDictionary(
                    group => group.Key,
                    group => ShaderStableIds.ForSymbol(group.Single(), "entry/" + contractId + "/" + group.Key, context),
                    StringComparer.Ordinal);

            if (sourceModule)
            {
                foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>())
                {
                    if (TryCreateResource(field, type, context, contractId, out ShaderResourceDescriptor? descriptor))
                    {
                        ShaderResourceDescriptor sourceResource = descriptor!;
                        resourcesById[sourceResource.AssetId] = sourceResource;
                        resourceStages[sourceResource.AssetId] = ShaderContractStageMask.All;
                    }
                }

                var moduleDependencies = new SortedDictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
                foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>()
                    .Where(method => method.MethodKind == MethodKind.Ordinary && method.IsStatic))
                {
                    CollectReferences(method, type, context, new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default),
                        moduleDependencies, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), variantNames);
                }

                foreach (INamedTypeSymbol module in moduleDependencies.Values)
                {
                    string moduleName = SourceModuleName(module);
                    string moduleId = ShaderStableIds.ForSymbol(module, "module/" + moduleName, context);
                    string? modulePath = TranslationContext.SourceModulePath(module, ShaderLanguage.Hlsl) is { } hlslModulePath
                        ? hlslModulePath.Substring("Hlsl/".Length).Replace(".hlsli", string.Empty)
                        : null;
                    var dependency = new ShaderDependency(moduleName, ShaderDependencyKind.Module, moduleId, modulePath);
                    dependencyMap[DependencyKey(dependency)] = dependency;
                }
            }

            for (int i = 0; i < entries.Count; i++)
            {
                IMethodSymbol method = methods[i];
                EntryInfo entry = entries[i];
                string entryId = ShaderStableIds.ForSymbol(method, "entry/" + contractId + "/" + method.Name, context);
                AttributeData? entryAttribute = TranslationContext.GetAttribute(method, "ShaderEntryAttribute");
                string? fallbackName = entryAttribute?.NamedArguments
                    .FirstOrDefault(argument => argument.Key == "FallbackEntry").Value.Value as string;
                string? fallbackEntryId = null;
                if (fallbackName is { Length: > 0 })
                {
                    if (!entryIdsByName.TryGetValue(fallbackName, out fallbackEntryId) ||
                        !methods.Any(candidate => string.Equals(candidate.Name, fallbackName, StringComparison.Ordinal) &&
                                                  CandidateStage(candidate) == entry.Stage))
                    {
                        context.Report("AIBOU095", "Fallback entry '" + fallbackName + "' must name one existing entry of the same stage", method.Locations.FirstOrDefault());
                        canEmit = false;
                    }
                }

                entry = entry with { AssetId = entryId, FallbackEntryId = fallbackEntryId };
                entriesWithIds.Add(entry);

                HashSet<IFieldSymbol> referencedResources = new(SymbolEqualityComparer.Default);
                var modules = new SortedDictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
                CollectReferences(method, type, context, referencedResources, modules,
                    new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), variantNames);

                var entryResourceIds = new SortedSet<string>(StringComparer.Ordinal);
                foreach (IFieldSymbol field in referencedResources.OrderBy(value => value.ToDisplayString(), StringComparer.Ordinal))
                {
                    if (!TryCreateResource(field, type, context, contractId, out ShaderResourceDescriptor? descriptor))
                    {
                        continue;
                    }

                    ShaderResourceDescriptor resource = descriptor!;
                    if (resourcesById.TryGetValue(resource.AssetId, out ShaderResourceDescriptor? existing) &&
                        !string.Equals(existing.Name, resource.Name, StringComparison.Ordinal))
                    {
                        context.Report("AIBOU091", "Resource ID '" + resource.AssetId + "' is shared by '" + existing.Name + "' and '" + resource.Name + "'", field.Locations.FirstOrDefault());
                        canEmit = false;
                    }
                    else
                    {
                        resourcesById[resource.AssetId] = resource;
                    }

                    entryResourceIds.Add(resource.AssetId);
                    resourceStages.TryGetValue(resource.AssetId, out ShaderContractStageMask currentVisibility);
                    resourceStages[resource.AssetId] = currentVisibility | StageMask(entry.Stage);
                }

                var entryDependencyIds = new SortedSet<string>(StringComparer.Ordinal);
                foreach (INamedTypeSymbol module in modules.Values)
                {
                    string moduleName = SourceModuleName(module);
                    string moduleId = ShaderStableIds.ForSymbol(module, "module/" + moduleName, context);
                    string? modulePath = TranslationContext.SourceModulePath(module, ShaderLanguage.Hlsl) is { } hlslModulePath
                        ? hlslModulePath.Substring("Hlsl/".Length).Replace(".hlsli", string.Empty)
                        : null;
                    var dependency = new ShaderDependency(moduleName, ShaderDependencyKind.Module, moduleId, modulePath);
                    dependencyMap[DependencyKey(dependency)] = dependency;
                    entryDependencyIds.Add(moduleId);
                }

                ShaderStageSignature signature = BuildSignature(method, context);
                entryDescriptors.Add(new ShaderContractEntry(
                    entryId,
                    method.Name,
                    (ShaderContractStage)entry.Stage,
                    signature,
                    unchecked((uint)entry.RequiredFeatures),
                    entry.X,
                    entry.Y,
                    entry.Z,
                    entryResourceIds.ToArray(),
                    entryDependencyIds.ToArray(),
                    entry.FallbackEntryId));
            }

            ValidateFallbacks(entryDescriptors, context, ref canEmit);

            foreach (ShaderResourceDescriptor resource in resourcesById.Values.ToArray())
            {
                if (resourceStages.TryGetValue(resource.AssetId, out ShaderContractStageMask visibility))
                {
                    resourcesById[resource.AssetId] = new ShaderResourceDescriptor(
                        resource.AssetId,
                        resource.Name,
                        resource.Kind,
                        resource.Access,
                        resource.Type,
                        resource.Group,
                        resource.Binding,
                        resource.ArrayLength,
                        visibility,
                        resource.Format,
                        resource.HasDynamicOffset,
                        resource.Register,
                        resource.Space,
                        resource.ByteSize,
                        resource.SampleType,
                        resource.SamplerType,
                        resource.LayoutFingerprint);
                }
            }

            var programs = BuildPrograms(type, name, contractId, entriesWithIds, entryDescriptors, context, ref canEmit);
            ValidateProgramBindingSlots(programs, entryDescriptors, resourcesById.Values, type, context, ref canEmit);
            var programDescriptors = programs.Select(program => new ShaderProgramDescriptor(
                program.AssetId,
                program.Name,
                (ShaderProgramKind)program.Kind,
                program.EntryNames.Select(entryName => entriesWithIds.First(entry => entry.Name == entryName).AssetId).ToArray(),
                program.EntryNames.Aggregate(0u, (features, entryName) =>
                    features | unchecked((uint)entriesWithIds.First(entry => entry.Name == entryName).RequiredFeatures)))).ToArray();

            var surfaces = BuildSurfaces(
                type,
                contractId,
                programs,
                entryDescriptors,
                context,
                ref canEmit);
            if ((hasEvaluator || maxDisplacement > 0.0f || hasCoverage || hasLightEvaluator || hasSurfaceLighting) &&
                (surfaces.Count != 1 || surfaces[0].Family != (int)ShaderSurfaceFamily.Standard ||
                surfaces[0].Passes.Count != 0 || programs.Count != 0))
            {
                string message = maxDisplacement == 0.0f && !hasCoverage && !hasLightEvaluator
                    ? "A surface evaluator requires exactly one Standard surface without programs or pass overrides"
                    : "Surface functions require exactly one Standard surface without programs or pass overrides";
                context.Report("AIBOU092", message, type.Locations.FirstOrDefault());
                canEmit = false;
                hasEvaluator = false;
                maxDisplacement = 0.0f;
                hasCoverage = false;
                hasLightEvaluator = false;
                hasSurfaceLighting = false;
            }

            var surfaceDescriptors = surfaces.Select(surface => new ShaderSurfaceDescriptor(
                surface.AssetId,
                surface.Name,
                surface.ProgramNames.Select(programName => programs.First(program => program.Name == programName).AssetId).ToArray(),
                (ShaderSurfaceFamily)surface.Family,
                surface.Passes.Select(pass => new ShaderSurfacePassDescriptor(
                    (ShaderSurfacePass)pass.Pass,
                    programs.First(program => program.Name == pass.ProgramName).AssetId,
                    logicalPath)).ToArray(), hasEvaluator, maxDisplacement, hasCoverage, hasLightEvaluator,
                surface.LayoutVersion,
                surface.Parameters.Items.Select(parameter => new ShaderSurfaceParameterDescriptor(
                    parameter.Name, parameter.Row, parameter.IsVector,
                    parameter.X, parameter.Y, parameter.Z, parameter.W)).ToArray(),
                usesCustom0Texture, hasSurfaceLighting)).ToArray();

            foreach (AttributeData attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ShaderIncludeAttribute" } includeAttribute ||
                    !TranslationContext.IsInShadersNamespace(includeAttribute) ||
                    attribute.ConstructorArguments.Length == 0 ||
                    attribute.ConstructorArguments[0].Value is not string includePath)
                {
                    continue;
                }

                bool isSystem = attribute.NamedArguments.Any(pair => pair.Key == "IsSystem" && pair.Value.Value is true);
                ShaderDependencyKind kind = isSystem ? ShaderDependencyKind.SystemInclude : ShaderDependencyKind.Include;
                var dependency = new ShaderDependency(includePath, kind, logicalPath: isSystem ? null : includePath, isSystem: isSystem);
                dependencyMap[DependencyKey(dependency)] = dependency;
            }

            ShaderVariantDomain[] variantDomains = variantNames.Select(variantName => new ShaderVariantDomain(
                ShaderStableIds.Derive("shader/" + contractId + "/variant/" + variantName),
                variantName,
                ShaderVariantDomainKind.User,
                new[] { "false", "true" })).ToArray();
            ShaderContractKind contractKind = sourceModule
                ? (logicalPath is null ? ShaderContractKind.Library : ShaderContractKind.Include)
                : (template ? ShaderContractKind.Template : ShaderContractKind.Program);
            var contract = new ShaderContract(
                contractId,
                name,
                contractKind,
                entryDescriptors,
                resourcesById.Values.ToArray(),
                dependencyMap.Values.ToArray(),
                variantDomains,
                programs: programDescriptors,
                surfaces: surfaceDescriptors,
                logicalPath: logicalPath,
                compatibility: new ShaderCompatibility(
                    minimumReaderVersion: ShaderContract.CurrentSchemaVersion,
                    maximumReaderVersion: ShaderContract.CurrentSchemaVersion,
                    minimumHlslProfile: minimumProfile),
                requiredFeatures: requiredFeatures);

            var bindingSetters = new List<BindingSetterInfo>();
            foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>())
            {
                ShaderResourceDescriptor? resource = resourcesById.Values.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, field.Name, StringComparison.Ordinal) &&
                    string.Equals(candidate.Type, field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), StringComparison.Ordinal));
                if (resource is not null && TryCreateBindingSetter(resource, field, context, out BindingSetterInfo setter))
                {
                    bindingSetters.Add(setter);
                }
            }

            bool hasPass = programs.Count == 1;
            string[] stableIds = new[] { contract.AssetId }
                .Concat(contract.Entries.Select(entry => entry.AssetId))
                .Concat(contract.Resources.Select(resource => resource.AssetId))
                .Concat(contract.VariantDomains.Select(domain => domain.AssetId))
                .Concat(contract.Programs.Select(program => program.AssetId))
                .Concat(contract.Surfaces.Select(surface => surface.AssetId))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            return new ShaderContractBuild(
                contract,
                new EquatableArray<EntryInfo>(entriesWithIds.ToImmutableArray()),
                new EquatableArray<ProgramInfo>(programs.ToImmutableArray()),
                new EquatableArray<SurfaceInfo>(surfaces.ToImmutableArray()),
                new EquatableArray<BindingSetterInfo>(bindingSetters.ToImmutableArray()),
                new EquatableArray<string>(stableIds.ToImmutableArray()),
                hasPass,
                canEmit);
        }

        private static bool TryCreateBindingSetter(
            ShaderResourceDescriptor resource,
            IFieldSymbol field,
            TranslationContext context,
            out BindingSetterInfo setter)
        {
            int setterKind;
            int commandKind;
            switch (resource.Kind)
            {
                case ShaderResourceKind.ConstantBuffer:
                    if (ContainsShaderArray(context, field.Type))
                    {
                        if (context.Compilation.GetTypeByMetadataName("Aibou.RHI.IRHICommandList") is not null)
                        {
                            context.Report("AIBOU097",
                                "No Bindings.Set" + resource.Name + " setter is emitted because constant buffer '" + resource.Name +
                                "' contains [ArrayLength] shader-only storage; provide a blittable CPU mirror and upload it through an explicit path",
                                field.Locations.FirstOrDefault());
                        }

                        setter = default!;
                        return false;
                    }

                    setterKind = 0;
                    commandKind = 0;
                    break;
                case ShaderResourceKind.StorageBuffer:
                    setterKind = 1;
                    commandKind = resource.Access == ShaderResourceAccess.ReadOnly ? 1 : 2;
                    break;
                case ShaderResourceKind.Texture:
                    setterKind = 2;
                    commandKind = resource.SampleType == ShaderResourceSampleType.Depth ? 4 : 3;
                    break;
                case ShaderResourceKind.StorageTexture:
                    setterKind = 2;
                    commandKind = 7;
                    break;
                case ShaderResourceKind.Sampler:
                    setterKind = 3;
                    commandKind = resource.SamplerType == ShaderResourceSamplerType.Comparison ? 6 : 5;
                    break;
                default:
                    setter = default!;
                    return false;
            }

            setter = new BindingSetterInfo(
                resource.Name,
                resource.Type,
                resource.Group,
                resource.Binding,
                setterKind,
                commandKind,
                (int)resource.SamplerType,
                resource.ByteSize,
                setterKind == 0 && field.Type.DeclaredAccessibility == Accessibility.Private);
            return true;
        }

        private static bool ContainsShaderArray(TranslationContext context, ITypeSymbol type)
        {
            ShaderType shaderType = context.Classify(type);
            if (shaderType.Kind == ShaderTypeKind.FixedArray)
            {
                return true;
            }

            return shaderType.Kind == ShaderTypeKind.Struct &&
                   ShaderEmitter.InstanceFields(type).Any(field => ContainsShaderArray(context, field.Type));
        }

        private static void ValidateProgramBindingSlots(
            IReadOnlyList<ProgramInfo> programs,
            IReadOnlyList<ShaderContractEntry> entries,
            IEnumerable<ShaderResourceDescriptor> resources,
            INamedTypeSymbol type,
            TranslationContext context,
            ref bool canEmit)
        {
            if (programs.Count == 0)
            {
                return;
            }

            var entriesByName = entries.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
            var resourcesById = resources.ToDictionary(resource => resource.AssetId, StringComparer.Ordinal);
            foreach (ProgramInfo program in programs)
            {
                var programResources = program.EntryNames.Items
                    .Where(entriesByName.ContainsKey)
                    .SelectMany(entryName => entriesByName[entryName].ResourceIds)
                    .Distinct(StringComparer.Ordinal)
                    .Where(resourcesById.ContainsKey)
                    .Select(resourceId => resourcesById[resourceId]);
                foreach (IGrouping<(uint Group, uint Binding), ShaderResourceDescriptor> overlapping in programResources
                    .GroupBy(resource => (resource.Group, resource.Binding))
                    .Where(group => group.Count() > 1))
                {
                    string names = string.Join(", ", overlapping.Select(resource => "'" + resource.Name + "'"));
                    context.Report("AIBOU096", "Shader resources " + names + " overlap logical binding (" +
                        overlapping.Key.Group.ToString(CultureInfo.InvariantCulture) + ", " +
                        overlapping.Key.Binding.ToString(CultureInfo.InvariantCulture) + ") in program '" + program.Name + "'",
                        type.Locations.FirstOrDefault());
                    canEmit = false;
                }
            }
        }

        private static int CandidateStage(IMethodSymbol method)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(method, "ShaderEntryAttribute");
            return attribute?.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is int stage
                ? stage
                : 0;
        }

        private static void ValidateFallbacks(
            IReadOnlyList<ShaderContractEntry> entries,
            TranslationContext context,
            ref bool canEmit)
        {
            var byId = entries.ToDictionary(entry => entry.AssetId, StringComparer.Ordinal);
            foreach (ShaderContractEntry entry in entries.Where(entry => entry.FallbackEntryId is not null))
            {
                if (!byId.TryGetValue(entry.FallbackEntryId!, out ShaderContractEntry? fallback) ||
                    fallback.Stage != entry.Stage ||
                    !CompatibleSignature(entry.Signature, fallback.Signature) ||
                    (fallback.RequiredFeatures & entry.RequiredFeatures) != fallback.RequiredFeatures)
                {
                    context.Report("AIBOU095",
                        "Fallback for entry '" + entry.Name + "' must have a compatible interface and no additional feature requirements",
                        Location.None);
                    canEmit = false;
                }

                var visited = new HashSet<string>(StringComparer.Ordinal) { entry.AssetId };
                ShaderContractEntry? current = entry;
                while (current?.FallbackEntryId is { } nextId && byId.TryGetValue(nextId, out current))
                {
                    if (!visited.Add(current.AssetId))
                    {
                        context.Report("AIBOU095", "Fallback chain for entry '" + entry.Name + "' contains a cycle", Location.None);
                        canEmit = false;
                        break;
                    }
                }
            }
        }

        private static bool CompatibleSignature(ShaderStageSignature left, ShaderStageSignature right) =>
            CompatibleVariables(left.Inputs, right.Inputs) && CompatibleVariables(left.Outputs, right.Outputs);

        private static bool CompatibleVariables(
            IReadOnlyList<ShaderInterfaceVariable> left,
            IReadOnlyList<ShaderInterfaceVariable> right) =>
            left.Count == right.Count && left.Zip(right, (a, b) =>
                string.Equals(a.Semantic, b.Semantic, StringComparison.Ordinal) &&
                string.Equals(a.Type, b.Type, StringComparison.Ordinal) &&
                a.Location == b.Location &&
                string.Equals(a.Interpolation, b.Interpolation, StringComparison.Ordinal) &&
                string.Equals(a.SystemValue, b.SystemValue, StringComparison.Ordinal)).All(equal => equal);

        private static List<ProgramInfo> BuildPrograms(
            INamedTypeSymbol type,
            string logicalName,
            string contractId,
            IReadOnlyList<EntryInfo> entries,
            IReadOnlyList<ShaderContractEntry> descriptors,
            TranslationContext context,
            ref bool canEmit)
        {
            var explicitPrograms = new List<ProgramInfo>();
            var accessorNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (AttributeData attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ShaderProgramAttribute" } programAttribute ||
                    !TranslationContext.IsInShadersNamespace(programAttribute))
                {
                    continue;
                }

                string programName = attribute.ConstructorArguments.Length > 0
                    ? attribute.ConstructorArguments[0].Value as string ?? string.Empty
                    : string.Empty;
                int kind = attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is int kindValue
                    ? kindValue
                    : -1;
                string[] entryNames = attribute.ConstructorArguments.Length > 2
                    ? attribute.ConstructorArguments[2].Values.Select(value => value.Value as string ?? string.Empty).ToArray()
                    : Array.Empty<string>();
                string id = ShaderStableIds.ForAttribute(attribute, "Program", "program/" + contractId + "/" + programName, context);

                if (string.IsNullOrWhiteSpace(programName) ||
                    entryNames.Length == 0 ||
                    entryNames.Distinct(StringComparer.Ordinal).Count() != entryNames.Length ||
                    entryNames.Any(entryName => !entries.Any(entry => string.Equals(entry.Name, entryName, StringComparison.Ordinal))) ||
                    !IsValidProgramComposition((ShaderProgramKind)kind, entryNames, entries))
                {
                    context.Report("AIBOU092", "Program '" + programName + "' must name existing entries in a compatible stage composition", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                if (explicitPrograms.Any(program => string.Equals(program.Name, programName, StringComparison.Ordinal)))
                {
                    context.Report("AIBOU092", "Program name '" + programName + "' is declared more than once", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                if (!accessorNames.Add(ShaderStableIds.IdentifierKey(programName)))
                {
                    context.Report("AIBOU092", "Program name '" + programName + "' conflicts with another generated accessor name", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                explicitPrograms.Add(new ProgramInfo(id, programName, kind, new EquatableArray<string>(entryNames.ToImmutableArray())));
            }

            if (explicitPrograms.Count > 0)
            {
                foreach (ProgramInfo program in explicitPrograms)
                {
                    if (program.Kind == (int)ShaderProgramKind.Graphics &&
                        !AreInterfacesCompatible(program, entries, descriptors, out string? mismatch))
                    {
                        context.Report("AIBOU094", mismatch ?? "Program '" + program.Name + "' has incompatible stage interfaces", null);
                        canEmit = false;
                    }
                }

                return explicitPrograms;
            }

            EntryInfo[] computeEntries = entries.Where(entry => entry.Stage == (int)ShaderContractStage.Compute).ToArray();
            EntryInfo[] vertexEntries = entries.Where(entry => entry.Stage == (int)ShaderContractStage.Vertex).ToArray();
            EntryInfo[] meshEntries = entries.Where(entry => entry.Stage == (int)ShaderContractStage.Mesh).ToArray();
            EntryInfo[] amplificationEntries = entries.Where(entry => entry.Stage == (int)ShaderContractStage.Amplification).ToArray();
            EntryInfo[] pixelEntries = entries.Where(entry => entry.Stage == (int)ShaderContractStage.Pixel).ToArray();

            var inferredPrograms = new List<ProgramInfo>();
            foreach (EntryInfo compute in computeEntries)
            {
                string computeName = computeEntries.Length == 1 && entries.Count == 1 ? "Compute" : compute.Name;
                inferredPrograms.Add(InferredProgram(contractId, computeName, ShaderProgramKind.Compute, new[] { compute }));
            }

            bool oneVertexProgram = vertexEntries.Length == 1 && pixelEntries.Length == 1 &&
                                    meshEntries.Length == 0 && amplificationEntries.Length == 0;
            bool oneMeshProgram = meshEntries.Length == 1 && pixelEntries.Length == 1 &&
                                  vertexEntries.Length == 0 && amplificationEntries.Length == 0;
            bool oneAmplifiedMeshProgram = amplificationEntries.Length == 1 && meshEntries.Length == 1 &&
                                           pixelEntries.Length == 1 && vertexEntries.Length == 0;
            bool ambiguousGraphics = (vertexEntries.Length > 0 && pixelEntries.Length > 0 && !oneVertexProgram) ||
                                     (meshEntries.Length > 0 && pixelEntries.Length > 0 && !oneMeshProgram && !oneAmplifiedMeshProgram) ||
                                     (amplificationEntries.Length > 0 &&
                                      (meshEntries.Length > 0 || pixelEntries.Length > 0) &&
                                      !oneAmplifiedMeshProgram);

            if (oneVertexProgram)
            {
                ProgramInfo inferred = InferredProgram(contractId, "Pass", ShaderProgramKind.Graphics, new[] { vertexEntries[0], pixelEntries[0] });
                if (!AreInterfacesCompatible(inferred, entries, descriptors, out string? mismatch))
                {
                    context.Report("AIBOU094", mismatch ?? "The inferred vertex/pixel program has incompatible stage interfaces", type.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    inferredPrograms.Add(inferred);
                }
            }

            if (oneMeshProgram)
            {
                ProgramInfo inferred = InferredProgram(contractId, "Pass", ShaderProgramKind.Graphics, new[] { meshEntries[0], pixelEntries[0] });
                if (!AreInterfacesCompatible(inferred, entries, descriptors, out string? mismatch))
                {
                    context.Report("AIBOU094", mismatch ?? "The inferred mesh/pixel program has incompatible stage interfaces", type.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    inferredPrograms.Add(inferred);
                }
            }

            if (oneAmplifiedMeshProgram)
            {
                ProgramInfo inferred = InferredProgram(
                    contractId,
                    "Pass",
                    ShaderProgramKind.Graphics,
                    new[] { amplificationEntries[0], meshEntries[0], pixelEntries[0] });
                if (!AreInterfacesCompatible(inferred, entries, descriptors, out string? mismatch))
                {
                    context.Report("AIBOU094", mismatch ?? "The inferred amplification/mesh/pixel program has incompatible stage interfaces", type.Locations.FirstOrDefault());
                    canEmit = false;
                }
                else
                {
                    inferredPrograms.Add(inferred);
                }
            }

            if (ambiguousGraphics)
            {
                context.Report(
                    "AIBOU093",
                    "Shader '" + logicalName + "' has multiple possible entry compositions; declare each intended pairing with [ShaderProgram]",
                    type.Locations.FirstOrDefault());
                canEmit = false;
            }

            return inferredPrograms;
        }

        private static ProgramInfo InferredProgram(string contractId, string name, ShaderProgramKind kind, IReadOnlyList<EntryInfo> entries)
        {
            string joinedIds = string.Join("|", entries.Select(entry => entry.AssetId));
            string id = ShaderStableIds.Derive("shader/" + contractId + "/program/" + kind + "/" + joinedIds);
            return new ProgramInfo(
                id,
                name,
                (int)kind,
                new EquatableArray<string>(entries.Select(entry => entry.Name).ToImmutableArray()),
                IsInferred: true);
        }

        private static bool IsValidProgramComposition(
            ShaderProgramKind kind,
            IReadOnlyList<string> entryNames,
            IReadOnlyList<EntryInfo> entries)
        {
            EntryInfo[] selected = entryNames.Select(name => entries.First(entry => entry.Name == name)).ToArray();
            if (kind == ShaderProgramKind.Compute)
            {
                return selected.Length == 1 && selected[0].Stage == (int)ShaderContractStage.Compute;
            }

            if (kind != ShaderProgramKind.Graphics)
            {
                return false;
            }

            int[] stages = selected.Select(entry => entry.Stage).ToArray();
            return stages.SequenceEqual(new[] { (int)ShaderContractStage.Vertex, (int)ShaderContractStage.Pixel }) ||
                stages.SequenceEqual(new[] { (int)ShaderContractStage.Mesh, (int)ShaderContractStage.Pixel }) ||
                stages.SequenceEqual(new[]
                {
                    (int)ShaderContractStage.Amplification,
                    (int)ShaderContractStage.Mesh,
                    (int)ShaderContractStage.Pixel,
                });
        }

        private static bool AreInterfacesCompatible(
            ProgramInfo program,
            IReadOnlyList<EntryInfo> entries,
            IReadOnlyList<ShaderContractEntry> descriptors,
            out string? mismatch)
        {
            EntryInfo[] orderedEntries = program.EntryNames.Select(name => entries.First(entry => entry.Name == name)).ToArray();
            for (int i = 0; i + 1 < orderedEntries.Length; i++)
            {
                ShaderContractEntry producer = descriptors.First(entry => entry.Name == orderedEntries[i].Name);
                ShaderContractEntry consumer = descriptors.First(entry => entry.Name == orderedEntries[i + 1].Name);
                foreach (ShaderInterfaceVariable input in consumer.Signature.Inputs)
                {
                    if (input.SystemValue is not null && input.SystemValue != "Position")
                    {
                        continue;
                    }

                    ShaderInterfaceVariable? output = producer.Signature.Outputs.FirstOrDefault(candidate =>
                        string.Equals(candidate.Semantic, input.Semantic, StringComparison.OrdinalIgnoreCase));
                    if (output is null)
                    {
                        mismatch = "Program '" + program.Name + "' input '" + input.Name + "' (" + input.Semantic + ") has no matching preceding-stage output";
                        return false;
                    }

                    if (!string.Equals(output.Type, input.Type, StringComparison.Ordinal) ||
                        !string.Equals(output.Interpolation, input.Interpolation, StringComparison.Ordinal) ||
                        output.Location != input.Location)
                    {
                        mismatch = "Program '" + program.Name + "' interface '" + input.Semantic + "' has incompatible type, location, or interpolation";
                        return false;
                    }
                }
            }

            mismatch = null;
            return true;
        }

        private static List<SurfaceInfo> BuildSurfaces(
            INamedTypeSymbol type,
            string contractId,
            IReadOnlyList<ProgramInfo> programs,
            IReadOnlyList<ShaderContractEntry> descriptors,
            TranslationContext context,
            ref bool canEmit)
        {
            var result = new List<SurfaceInfo>();
            var accessorNames = new HashSet<string>(StringComparer.Ordinal);
            var attributes = new Dictionary<string, AttributeData>(StringComparer.Ordinal);
            foreach (AttributeData attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ShaderSurfaceAttribute" } surfaceAttribute ||
                    !TranslationContext.IsInShadersNamespace(surfaceAttribute))
                {
                    continue;
                }

                string surfaceName = attribute.ConstructorArguments.Length > 0
                    ? attribute.ConstructorArguments[0].Value as string ?? string.Empty
                    : string.Empty;
                TypedConstant surfaceKind = attribute.ConstructorArguments.Length > 1
                    ? attribute.ConstructorArguments[1]
                    : default;
                string[] programNames = surfaceKind.Kind == TypedConstantKind.Array
                    ? attribute.ConstructorArguments[1].Values.Select(value => value.Value as string ?? string.Empty).ToArray()
                    : Array.Empty<string>();
                int family = surfaceKind.Type?.TypeKind == TypeKind.Enum && surfaceKind.Value is int familyValue
                    ? familyValue
                    : 0;
                string id = ShaderStableIds.ForAttribute(attribute, "Surface", "surface/" + contractId + "/" + surfaceName, context);
                int layoutVersion = attribute.NamedArguments
                    .FirstOrDefault(argument => argument.Key == "LayoutVersion").Value.Value is int declaredVersion
                    ? declaredVersion
                    : 1;
                if (string.IsNullOrWhiteSpace(surfaceName) ||
                    programNames.Distinct(StringComparer.Ordinal).Count() != programNames.Length ||
                    programNames.Any(programName => !programs.Any(program => string.Equals(program.Name, programName, StringComparison.Ordinal))) ||
                    (family != 0 && (family < (int)ShaderSurfaceFamily.Standard || family > (int)ShaderSurfaceFamily.Unlit)) ||
                    (family == 0 && programNames.Length == 0) ||
                    layoutVersion < 1)
                {
                    context.Report("AIBOU098", "Surface '" + surfaceName + "' must declare a family or refer to existing, unique program names and use a positive LayoutVersion", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                if (result.Any(surface => string.Equals(surface.Name, surfaceName, StringComparison.Ordinal)))
                {
                    context.Report("AIBOU092", "Surface name '" + surfaceName + "' is declared more than once", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                if (!accessorNames.Add(ShaderStableIds.IdentifierKey(surfaceName)))
                {
                    context.Report("AIBOU092", "Surface name '" + surfaceName + "' conflicts with another generated accessor name", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                attributes[surfaceName] = attribute;
                result.Add(new SurfaceInfo(
                    id,
                    surfaceName,
                    family,
                    new EquatableArray<string>(programNames.ToImmutableArray()),
                    default,
                    layoutVersion));
            }

            foreach (AttributeData attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: "ShaderSurfacePassAttribute" } passAttribute ||
                    !TranslationContext.IsInShadersNamespace(passAttribute))
                {
                    continue;
                }

                string surfaceName = attribute.ConstructorArguments.Length > 0
                    ? attribute.ConstructorArguments[0].Value as string ?? string.Empty
                    : string.Empty;
                int pass = attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is int passValue
                    ? passValue
                    : -1;
                string programName = attribute.ConstructorArguments.Length > 2
                    ? attribute.ConstructorArguments[2].Value as string ?? string.Empty
                    : string.Empty;
                int surfaceIndex = result.FindIndex(surface => string.Equals(surface.Name, surfaceName, StringComparison.Ordinal));
                if (surfaceIndex < 0 ||
                    result[surfaceIndex].Family == 0 ||
                    pass < (int)ShaderSurfacePass.ForwardMain ||
                    pass > (int)ShaderSurfacePass.DepthPrePass ||
                    !programs.Any(program => string.Equals(program.Name, programName, StringComparison.Ordinal)))
                {
                    context.Report("AIBOU098", "Surface pass override '" + surfaceName + "/" + pass + "' must reference a declared family surface and an existing program", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                SurfaceInfo surfaceInfo = result[surfaceIndex];
                if (surfaceInfo.Passes.Items.Any(existing => existing.Pass == pass))
                {
                    context.Report("AIBOU098", "Surface '" + surfaceName + "' declares pass '" + (ShaderSurfacePass)pass + "' more than once", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                string accessorName = ShaderStableIds.IdentifierKey(surfaceName + "_" + (ShaderSurfacePass)pass);
                if (!accessorNames.Add(accessorName))
                {
                    context.Report("AIBOU098", "Surface pass accessor name '" + surfaceName + "_" + (ShaderSurfacePass)pass + "' conflicts with another generated accessor", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                    continue;
                }

                result[surfaceIndex] = surfaceInfo with
                {
                    Passes = new EquatableArray<SurfacePassInfo>(
                        surfaceInfo.Passes.Items.Add(new SurfacePassInfo(pass, programName)))
                };
            }

            foreach (SurfaceInfo surface in result.Where(surface => surface.Passes.Count > 0))
            {
                if (!ValidateSurfacePasses(surface, programs, descriptors, out string? mismatch))
                {
                    context.Report("AIBOU098", mismatch ?? "Surface '" + surface.Name + "' contains an incompatible pass override",
                        attributes.TryGetValue(surface.Name, out AttributeData? source)
                            ? source.ApplicationSyntaxReference?.GetSyntax().GetLocation()
                            : type.Locations.FirstOrDefault());
                    canEmit = false;
                }
            }

            AttributeData[] parameterAttributes = type.GetAttributes()
                .Where(attribute => attribute.AttributeClass is { Name: "SurfaceParameterAttribute" } parameterAttribute &&
                    TranslationContext.IsInShadersNamespace(parameterAttribute))
                .ToArray();
            if (parameterAttributes.Length > 0)
            {
                bool supportedSurface = result.Count == 1 &&
                    result[0].Family == (int)ShaderSurfaceFamily.Standard &&
                    descriptors.All(entry => entry.Stage is
                        ShaderContractStage.Vertex or ShaderContractStage.Pixel or
                        ShaderContractStage.Mesh or ShaderContractStage.Amplification);
                if (!supportedSurface)
                {
                    context.Report(
                        "AIBOU098",
                        "[SurfaceParameter] requires exactly one Standard surface and graphics-stage shader entries",
                        parameterAttributes[0].ApplicationSyntaxReference?.GetSyntax().GetLocation());
                    canEmit = false;
                }

                var parameters = new List<SurfaceParameterInfo>();
                var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parameterAccessorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parameterRows = new HashSet<int>();
                foreach (AttributeData attribute in parameterAttributes)
                {
                    string parameterName = attribute.ConstructorArguments.Length > 0
                        ? attribute.ConstructorArguments[0].Value as string ?? string.Empty
                        : string.Empty;
                    int row = attribute.ConstructorArguments.Length > 1 &&
                        attribute.ConstructorArguments[1].Value is int rowValue
                            ? rowValue
                            : -1;
                    bool isVector = attribute.ConstructorArguments.Length == 6;
                    float x = FloatArgument(attribute, 2);
                    float y = isVector ? FloatArgument(attribute, 3) : 0.0f;
                    float z = isVector ? FloatArgument(attribute, 4) : 0.0f;
                    float w = isVector ? FloatArgument(attribute, 5) : 0.0f;
                    string accessor = ShaderStableIds.IdentifierKey(parameterName);
                    string? invalidReason = null;
                    if (string.IsNullOrWhiteSpace(parameterName) ||
                        attribute.ConstructorArguments.Length is not (3 or 6))
                    {
                        invalidReason = "[SurfaceParameter] requires a non-empty name and either one scalar or four vector defaults";
                    }
                    else if (row < 0 || row > 3)
                    {
                        invalidReason = "Surface parameter '" + parameterName + "' row must be from 0 through 3";
                    }
                    else if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z) || !IsFinite(w))
                    {
                        invalidReason = "Surface parameter '" + parameterName + "' defaults must be finite";
                    }
                    else if (ShaderSurfaceParameterRules.IsReservedName(parameterName))
                    {
                        invalidReason = "Surface parameter name '" + parameterName +
                            "' is reserved by the built-in material layout; choose a distinct name such as 'FinishRoughness'";
                    }
                    else if (!parameterNames.Add(parameterName))
                    {
                        invalidReason = "Surface parameter name '" + parameterName + "' must be unique (case-insensitive)";
                    }
                    else if (!parameterRows.Add(row))
                    {
                        invalidReason = "Surface parameter row " + row.ToString(CultureInfo.InvariantCulture) +
                            " is already declared; each custom row may be assigned once";
                    }
                    else if (!parameterAccessorNames.Add(char.ToUpperInvariant(accessor[0]) + accessor.Substring(1)))
                    {
                        invalidReason = "Surface parameter '" + parameterName + "' conflicts with another generated setter name";
                    }

                    if (invalidReason is not null)
                    {
                        context.Report(
                            "AIBOU098",
                            invalidReason,
                            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
                        canEmit = false;
                        continue;
                    }

                    parameters.Add(new SurfaceParameterInfo(parameterName, row, isVector, x, y, z, w));
                }

                if (result.Count == 1)
                {
                    result[0] = result[0] with
                    {
                        Parameters = new EquatableArray<SurfaceParameterInfo>(parameters.ToImmutableArray())
                    };
                }
            }

            return result;
        }

        private static float FloatArgument(AttributeData attribute, int index) =>
            attribute.ConstructorArguments.Length > index &&
            attribute.ConstructorArguments[index].Value is float value
                ? value
                : float.NaN;

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool ValidateSurfacePasses(
            SurfaceInfo surface,
            IReadOnlyList<ProgramInfo> programs,
            IReadOnlyList<ShaderContractEntry> descriptors,
            out string? mismatch)
        {
            mismatch = null;
            var entriesByName = descriptors.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
            foreach (SurfacePassInfo pass in surface.Passes.Items)
            {
                ProgramInfo? program = programs.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, pass.ProgramName, StringComparison.Ordinal));
                if (program is null || program.Kind != (int)ShaderProgramKind.Graphics)
                {
                    mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass + "' requires a graphics program";
                    return false;
                }

                ShaderContractEntry[] composed = program.EntryNames.Items
                    .Where(entriesByName.ContainsKey)
                    .Select(name => entriesByName[name])
                    .ToArray();
                ShaderContractEntry[] pixels = composed.Where(entry => entry.Stage == ShaderContractStage.Pixel).ToArray();
                ShaderContractEntry[] vertices = composed.Where(entry => entry.Stage == ShaderContractStage.Vertex).ToArray();
                ShaderContractEntry[] meshes = composed.Where(entry => entry.Stage == ShaderContractStage.Mesh).ToArray();
                ShaderContractEntry[] amplifications = composed
                    .Where(entry => entry.Stage == ShaderContractStage.Amplification)
                    .ToArray();
                if (pixels.Length != 1 || vertices.Length > 1 || meshes.Length > 1 ||
                    amplifications.Length > 1 || (vertices.Length == 0) == (meshes.Length == 0))
                {
                    mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass + "' must compose a vertex/pixel or mesh/pixel program";
                    return false;
                }

                bool meshPass = meshes.Length == 1;
                if ((pass.Pass == (int)ShaderSurfacePass.MeshletForward) != meshPass ||
                    (amplifications.Length > 0 && !meshPass))
                {
                    mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass +
                        "' must use a mesh program only for MeshletForward and a vertex program otherwise";
                    return false;
                }

                if (vertices.Any(vertex => !ShaderSurfacePassRules.IsCompatibleVertexLayout(vertex.Signature.Inputs)))
                {
                    mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass +
                        "' uses a vertex input not provided by the standard mesh vertex layout";
                    return false;
                }

                int expectedTargets = ShaderSurfacePassRules.ExpectedColorAttachmentCount((ShaderSurfacePass)pass.Pass);
                ShaderInterfaceVariable[] targets = pixels[0].Signature.Outputs
                    .Where(output => string.Equals(output.SystemValue, "Target", StringComparison.Ordinal))
                    .OrderBy(output => output.Location)
                    .ToArray();
                if (targets.Length != expectedTargets || targets.Where((target, index) => target.Location != index).Any())
                {
                    mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass +
                        "' must declare color targets 0 through " + (expectedTargets - 1);
                    if (expectedTargets == 0)
                    {
                        mismatch = "Surface '" + surface.Name + "' pass '" + (ShaderSurfacePass)pass.Pass + "' must not declare color targets";
                    }
                    return false;
                }
            }

            return true;
        }

        private static ShaderStageSignature BuildSignature(IMethodSymbol method, TranslationContext context)
        {
            var inputs = new List<ShaderInterfaceVariable>();
            var outputs = new List<ShaderInterfaceVariable>();
            foreach (IParameterSymbol parameter in method.Parameters)
            {
                // Primitive index output is not a varying passed between stages.
                if (TranslationContext.HasAttribute(parameter, "MeshIndicesAttribute"))
                {
                    continue;
                }

                if (TranslationContext.HasAttribute(parameter, "MeshVerticesAttribute") &&
                    parameter.Type is INamedTypeSymbol { TypeArguments.Length: > 0 } vertexSpan &&
                    vertexSpan.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Struct } vertexType)
                {
                    outputs.AddRange(Fields(vertexType, context));
                    continue;
                }

                if (TranslationContext.HasAttribute(parameter, "MeshPayloadAttribute"))
                {
                    inputs.Add(new ShaderInterfaceVariable(
                        parameter.Name,
                        "MESH_PAYLOAD",
                        parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        systemValue: "MeshPayload"));
                    continue;
                }

                if (parameter.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct } inputStruct)
                {
                    inputs.AddRange(Fields(inputStruct, context));
                }
                else
                {
                    string? systemValue = ParameterSystemValue(parameter);
                    if (systemValue is not null)
                    {
                        inputs.Add(new ShaderInterfaceVariable(
                            parameter.Name,
                            "SV_" + systemValue.ToUpperInvariant(),
                            parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            systemValue: systemValue));
                    }
                }
            }

            if (method.ReturnType is INamedTypeSymbol { TypeKind: TypeKind.Struct } outputStruct)
            {
                outputs.AddRange(Fields(outputStruct, context));
            }
            else if (!method.ReturnsVoid)
            {
                AttributeData? targetAttribute = TranslationContext.GetReturnAttribute(method, "SvTargetAttribute");
                if (targetAttribute is not null)
                {
                    int target = targetAttribute.ConstructorArguments.Length > 0 && targetAttribute.ConstructorArguments[0].Value is int value ? value : 0;
                    outputs.Add(new ShaderInterfaceVariable(
                        "return",
                        "SV_TARGET" + target.ToString(CultureInfo.InvariantCulture),
                        method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        target,
                        systemValue: "Target"));
                }
            }

            return new ShaderStageSignature(inputs, outputs);
        }

        private static IEnumerable<ShaderInterfaceVariable> Fields(INamedTypeSymbol type, TranslationContext context)
        {
            int varyingLocation = 0;
            int vertexLocation = 0;
            foreach (IFieldSymbol field in ShaderEmitter.InstanceFields(type))
            {
                string semantic;
                int location;
                string? systemValue = null;
                string interpolation = "Perspective";
                if (TranslationContext.GetAttribute(field, "VertexInputAttribute") is { } vertexInput)
                {
                    string baseSemantic = vertexInput.ConstructorArguments.Length > 0
                        ? vertexInput.ConstructorArguments[0].Value as string ?? "TEXCOORD"
                        : "TEXCOORD";
                    int index = vertexInput.ConstructorArguments.Length > 1 && vertexInput.ConstructorArguments[1].Value is int semanticIndex
                        ? semanticIndex
                        : 0;
                    semantic = baseSemantic + index.ToString(CultureInfo.InvariantCulture);
                    location = vertexLocation;
                    foreach (KeyValuePair<string, TypedConstant> named in vertexInput.NamedArguments)
                    {
                        if (named.Key == "Location" && named.Value.Value is int explicitLocation && explicitLocation >= 0)
                        {
                            location = explicitLocation;
                        }
                    }

                    vertexLocation++;
                }
                else if (TranslationContext.HasAttribute(field, "SvPositionAttribute"))
                {
                    semantic = "SV_POSITION";
                    location = -1;
                    systemValue = "Position";
                }
                else if (TranslationContext.GetAttribute(field, "SvTargetAttribute") is { } targetAttribute)
                {
                    int target = targetAttribute.ConstructorArguments.Length > 0 && targetAttribute.ConstructorArguments[0].Value is int targetIndex ? targetIndex : 0;
                    semantic = "SV_TARGET" + target.ToString(CultureInfo.InvariantCulture);
                    location = target;
                    systemValue = "Target";
                }
                else
                {
                    semantic = "TEXCOORD" + varyingLocation.ToString(CultureInfo.InvariantCulture);
                    location = varyingLocation++;
                    if (TranslationContext.HasAttribute(field, "NoInterpolationAttribute") ||
                        context.Classify(field.Type).IsInteger)
                    {
                        interpolation = "Flat";
                    }
                    else if (TranslationContext.HasAttribute(field, "NoPerspectiveAttribute"))
                    {
                        interpolation = "NoPerspective";
                    }
                }

                yield return new ShaderInterfaceVariable(
                    field.Name,
                    semantic,
                    field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    location,
                    interpolation,
                    systemValue);
            }
        }

        private static string? ParameterSystemValue(IParameterSymbol parameter)
        {
            if (TranslationContext.HasAttribute(parameter, "SvVertexIdAttribute"))
            {
                return "VertexId";
            }

            if (TranslationContext.HasAttribute(parameter, "SvInstanceIdAttribute"))
            {
                return "InstanceId";
            }

            if (TranslationContext.HasAttribute(parameter, "SvDispatchThreadIdAttribute"))
            {
                return "DispatchThreadId";
            }

            if (TranslationContext.HasAttribute(parameter, "SvGroupIdAttribute"))
            {
                return "GroupId";
            }

            if (TranslationContext.HasAttribute(parameter, "SvGroupThreadIdAttribute"))
            {
                return "GroupThreadId";
            }

            if (TranslationContext.HasAttribute(parameter, "SvIsFrontFaceAttribute"))
            {
                return "IsFrontFace";
            }

            return null;
        }

        private static bool TryCreateResource(
            IFieldSymbol field,
            INamedTypeSymbol owner,
            TranslationContext context,
            string contractId,
            out ShaderResourceDescriptor? descriptor)
        {
            ShaderType type = context.Classify(field.Type);
            AttributeData? binding = TranslationContext.GetAttribute(field, "ShaderBindingAttribute");
            bool isConstantBuffer = TranslationContext.HasAttribute(field, "ConstantBufferAttribute") ||
                                    TranslationContext.HasAttribute(field.Type, "ConstantBufferAttribute");
            if (binding is null || (!type.IsResource && !isConstantBuffer))
            {
                descriptor = null;
                return false;
            }

            ShaderResourceKind kind = isConstantBuffer
                ? ShaderResourceKind.ConstantBuffer
                : type.Kind switch
                {
                    ShaderTypeKind.Texture2D or ShaderTypeKind.DepthTexture2D => ShaderResourceKind.Texture,
                    ShaderTypeKind.RwTexture2D => ShaderResourceKind.StorageTexture,
                    ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler => ShaderResourceKind.Sampler,
                    ShaderTypeKind.AccelerationStructure => ShaderResourceKind.AccelerationStructure,
                    _ => ShaderResourceKind.StorageBuffer,
                };
            ShaderResourceAccess access = type.Kind is ShaderTypeKind.RwTexture2D or ShaderTypeKind.RwStructuredBuffer
                ? ShaderResourceAccess.ReadWrite
                : ShaderResourceAccess.ReadOnly;
            uint group = binding.ConstructorArguments.Length > 0 && binding.ConstructorArguments[0].Value is int groupValue
                ? unchecked((uint)groupValue)
                : 0u;
            uint slot = binding.ConstructorArguments.Length > 1 && binding.ConstructorArguments[1].Value is int slotValue
                ? unchecked((uint)slotValue)
                : 0u;
            int registerValue = -1;
            int spaceValue = 0;
            foreach (KeyValuePair<string, TypedConstant> pair in binding.NamedArguments)
            {
                if (pair.Key == "Register" && pair.Value.Value is int register)
                {
                    registerValue = register;
                }
                else if (pair.Key == "Space" && pair.Value.Value is int space)
                {
                    spaceValue = space;
                }
            }
            bool dynamicOffset = binding.NamedArguments.Any(pair => pair.Key == "DynamicOffset" && pair.Value.Value is true);
            int arrayLength = TranslationContext.GetAttribute(field, "ArrayLengthAttribute") is { ConstructorArguments.Length: > 0 } arrayAttribute &&
                              arrayAttribute.ConstructorArguments[0].Value is int arraySize
                ? arraySize
                : 1;
            string scope = SymbolEqualityComparer.Default.Equals(owner, field.ContainingType)
                ? string.Empty
                : SourceModuleName(field.ContainingType) + "/";
            string id = ShaderStableIds.ForSymbol(field, "shader/" + contractId + "/resource/" + scope + field.Name, context);
            int inlineByteSize = 0;
            string? layoutFingerprint = null;
            if (isConstantBuffer)
            {
                inlineByteSize = LayoutChecker.CSharpSize(context, field.Type) ?? 0;
                if (field.Type is INamedTypeSymbol constantType)
                {
                    layoutFingerprint = LayoutChecker.Fingerprint(context, constantType);
                }
            }

            ShaderResourceSampleType sampleType = type.Kind switch
            {
                ShaderTypeKind.DepthTexture2D => ShaderResourceSampleType.Depth,
                ShaderTypeKind.Texture2D when type.Scalar == ShaderTypeKind.Int => ShaderResourceSampleType.Sint,
                ShaderTypeKind.Texture2D when type.Scalar == ShaderTypeKind.UInt => ShaderResourceSampleType.Uint,
                ShaderTypeKind.Texture2D => ShaderResourceSampleType.Float,
                _ => ShaderResourceSampleType.None,
            };
            ShaderResourceSamplerType samplerType = type.Kind switch
            {
                ShaderTypeKind.Sampler => ShaderResourceSamplerType.Filtering,
                ShaderTypeKind.ComparisonSampler => ShaderResourceSamplerType.Comparison,
                _ => ShaderResourceSamplerType.None,
            };
            foreach (KeyValuePair<string, TypedConstant> pair in binding.NamedArguments)
            {
                if (pair.Key == "SampleType" && pair.Value.Value is int sampleTypeValue && type.Kind is ShaderTypeKind.Texture2D or ShaderTypeKind.DepthTexture2D)
                {
                    sampleType = (ShaderResourceSampleType)sampleTypeValue;
                }
                else if (pair.Key == "SamplerType" && pair.Value.Value is int samplerTypeValue && type.Kind is ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler)
                {
                    samplerType = (ShaderResourceSamplerType)samplerTypeValue;
                }
            }

            descriptor = new ShaderResourceDescriptor(
                id,
                field.Name,
                kind,
                access,
                field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                group,
                slot,
                System.Math.Max(arrayLength, 1),
                format: type.Kind == ShaderTypeKind.RwTexture2D ? "rgba16float" : null,
                hasDynamicOffset: dynamicOffset,
                register: unchecked((uint)(registerValue >= 0 ? registerValue : slotValueForRegister(binding))),
                space: unchecked((uint)spaceValue),
                byteSize: unchecked((uint)System.Math.Max(inlineByteSize, 0)),
                sampleType: sampleType,
                samplerType: samplerType,
                layoutFingerprint: layoutFingerprint);
            return true;
        }

        private static int slotValueForRegister(AttributeData binding) =>
            binding.ConstructorArguments.Length > 1 && binding.ConstructorArguments[1].Value is int slot ? slot : 0;

        private static void ValidateBindings(INamedTypeSymbol type, TranslationContext context, ref bool canEmit)
        {
            foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>())
            {
                AttributeData? binding = TranslationContext.GetAttribute(field, "ShaderBindingAttribute");
                bool isConstantBuffer = TranslationContext.HasAttribute(field, "ConstantBufferAttribute") ||
                                        TranslationContext.HasAttribute(field.Type, "ConstantBufferAttribute");
                ShaderType shaderType = context.Classify(field.Type);
                if (binding is null)
                {
                    if (isConstantBuffer)
                    {
                        context.Report("AIBOU096", "Constant buffer '" + field.Name + "' requires [ShaderBinding]", field.Locations.FirstOrDefault());
                        canEmit = false;
                    }

                    continue;
                }

                int group = binding.ConstructorArguments.Length > 0 && binding.ConstructorArguments[0].Value is int groupValue ? groupValue : -1;
                int slot = binding.ConstructorArguments.Length > 1 && binding.ConstructorArguments[1].Value is int slotValue ? slotValue : -1;
                int register = -1;
                int space = 0;
                int sampleType = 0;
                int samplerType = 0;
                foreach (KeyValuePair<string, TypedConstant> pair in binding.NamedArguments)
                {
                    if (pair.Key == "Register" && pair.Value.Value is int r)
                    {
                        register = r;
                    }
                    else if (pair.Key == "Space" && pair.Value.Value is int s)
                    {
                        space = s;
                    }
                    else if (pair.Key == "SampleType" && pair.Value.Value is int st)
                    {
                        sampleType = st;
                    }
                    else if (pair.Key == "SamplerType" && pair.Value.Value is int smt)
                    {
                        samplerType = smt;
                    }
                }

                bool isTexture = shaderType.Kind is ShaderTypeKind.Texture2D or ShaderTypeKind.DepthTexture2D or ShaderTypeKind.RwTexture2D;
                bool isSampler = shaderType.Kind is ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler;
                bool validType = isConstantBuffer
                    ? shaderType.Kind == ShaderTypeKind.Struct
                    : shaderType.IsResource;
                int? constantByteSize = isConstantBuffer ? LayoutChecker.CSharpSize(context, field.Type) : 0;
                bool validSample = Enum.IsDefined(typeof(ShaderResourceSampleType), sampleType) &&
                                   (sampleType == 0 || isTexture);
                bool validSampler = Enum.IsDefined(typeof(ShaderResourceSamplerType), samplerType) &&
                                    (samplerType == 0 || isSampler);
                if (group < 0 || slot < 0 || register < -1 || space < 0 ||
                    !validType || !validSample || !validSampler ||
                    (shaderType.Kind == ShaderTypeKind.DepthTexture2D && sampleType != 0 && sampleType != (int)ShaderResourceSampleType.Depth) ||
                    (shaderType.Kind == ShaderTypeKind.Texture2D && shaderType.Scalar == ShaderTypeKind.Int && sampleType != 0 && sampleType != (int)ShaderResourceSampleType.Sint) ||
                    (shaderType.Kind == ShaderTypeKind.Texture2D && shaderType.Scalar == ShaderTypeKind.UInt && sampleType != 0 && sampleType != (int)ShaderResourceSampleType.Uint) ||
                    (shaderType.Kind == ShaderTypeKind.Texture2D && shaderType.Scalar is not (ShaderTypeKind.Int or ShaderTypeKind.UInt) && sampleType == (int)ShaderResourceSampleType.Depth) ||
                    (shaderType.Kind == ShaderTypeKind.RwTexture2D && sampleType != 0) ||
                    (shaderType.Kind == ShaderTypeKind.Sampler && samplerType == (int)ShaderResourceSamplerType.Comparison) ||
                    (shaderType.Kind == ShaderTypeKind.ComparisonSampler && samplerType != 0 && samplerType != (int)ShaderResourceSamplerType.Comparison) ||
                    (isConstantBuffer && constantByteSize.GetValueOrDefault() <= 0))
                {
                    context.Report("AIBOU096", "Shader binding '" + field.Name + "' has an invalid slot, access, or incompatible resource type", field.Locations.FirstOrDefault());
                    canEmit = false;
                }
            }
        }

        private static void CollectReferences(
            IMethodSymbol method,
            INamedTypeSymbol shaderType,
            TranslationContext context,
            HashSet<IFieldSymbol> resources,
            SortedDictionary<string, INamedTypeSymbol> modules,
            HashSet<IMethodSymbol> visited,
            SortedSet<string> variantNames)
        {
            method = method.OriginalDefinition;
            if (!visited.Add(method))
            {
                return;
            }

            if (!SymbolEqualityComparer.Default.Equals(method.ContainingType, shaderType) &&
                TranslationContext.HasAttribute(method.ContainingType, "ShaderModuleAttribute"))
            {
                modules[method.ContainingType.ToDisplayString()] = method.ContainingType;
            }

            foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
            {
                SyntaxNode syntax = reference.GetSyntax();
                SemanticModel model = context.GetModel(syntax.SyntaxTree);
                foreach (SyntaxNode node in syntax.DescendantNodesAndSelf())
                {
                    ISymbol? symbol = model.GetSymbolInfo(node).Symbol;
                    if (node is InvocationExpressionSyntax invocation &&
                        symbol is IMethodSymbol invokedMethod &&
                        invokedMethod.Name == "IsDefined" &&
                        invokedMethod.ContainingType.ToDisplayString() == "Aibou.Shaders.ShaderDefines" &&
                        invocation.ArgumentList.Arguments.FirstOrDefault() is { } argument &&
                        model.GetConstantValue(argument.Expression) is { HasValue: true, Value: string variantName } &&
                        !string.IsNullOrWhiteSpace(variantName))
                    {
                        variantNames.Add(variantName);
                    }

                    if (symbol is IFieldSymbol field)
                    {
                        if (TranslationContext.GetAttribute(field, "ShaderBindingAttribute") is not null)
                        {
                            resources.Add(field.OriginalDefinition);
                        }

                        if (!SymbolEqualityComparer.Default.Equals(field.ContainingType, shaderType) &&
                            TranslationContext.HasAttribute(field.ContainingType, "ShaderModuleAttribute"))
                        {
                            modules[field.ContainingType.ToDisplayString()] = field.ContainingType;
                        }
                    }
                    else if (symbol is IMethodSymbol called &&
                             called.MethodKind == MethodKind.Ordinary &&
                             (SymbolEqualityComparer.Default.Equals(called.ContainingType, shaderType) ||
                              TranslationContext.HasAttribute(called.ContainingType, "ShaderModuleAttribute")))
                    {
                        CollectReferences(called, shaderType, context, resources, modules, visited, variantNames);
                    }
                }
            }
        }

        private static string SourceModuleName(INamedTypeSymbol module)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(module, "ShaderModuleAttribute");
            if (attribute is not null)
            {
                if (attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string path && !string.IsNullOrWhiteSpace(path))
                {
                    return path;
                }

                foreach (KeyValuePair<string, TypedConstant> pair in attribute.NamedArguments)
                {
                    if (pair.Key == "LogicalPath" && pair.Value.Value is string logicalPath && !string.IsNullOrWhiteSpace(logicalPath))
                    {
                        return logicalPath;
                    }
                }
            }

            return module.Name;
        }

        private static string DependencyKey(ShaderDependency dependency) =>
            dependency.Kind + "|" + (dependency.AssetId ?? string.Empty) + "|" + dependency.Name + "|" + (dependency.LogicalPath ?? string.Empty);

        private static ShaderContractStageMask StageMask(int stage) => (ShaderContractStage)stage switch
        {
            ShaderContractStage.Vertex => ShaderContractStageMask.Vertex,
            ShaderContractStage.Pixel => ShaderContractStageMask.Pixel,
            ShaderContractStage.Compute => ShaderContractStageMask.Compute,
            ShaderContractStage.Mesh => ShaderContractStageMask.Mesh,
            ShaderContractStage.Amplification => ShaderContractStageMask.Amplification,
            _ => ShaderContractStageMask.None,
        };
    }
}
