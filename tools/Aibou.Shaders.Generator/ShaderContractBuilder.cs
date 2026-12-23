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
            TranslationContext context)
        {
            string contractLogicalName = sourceModule
                ? "module/" + SourceModuleName(type)
                : "shader/" + name;
            string contractId = ShaderStableIds.ForSymbol(type, contractLogicalName, context);
            bool canEmit = true;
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
                        resource.HasDynamicOffset);
                }
            }

            var programs = BuildPrograms(type, name, contractId, entriesWithIds, entryDescriptors, context, ref canEmit);
            var programDescriptors = programs.Select(program => new ShaderProgramDescriptor(
                program.AssetId,
                program.Name,
                (ShaderProgramKind)program.Kind,
                program.EntryNames.Select(entryName => entriesWithIds.First(entry => entry.Name == entryName).AssetId).ToArray(),
                program.EntryNames.Aggregate(0u, (features, entryName) =>
                    features | unchecked((uint)entriesWithIds.First(entry => entry.Name == entryName).RequiredFeatures)))).ToArray();

            var surfaces = BuildSurfaces(type, name, contractId, programs, context, ref canEmit);
            var surfaceDescriptors = surfaces.Select(surface => new ShaderSurfaceDescriptor(
                surface.AssetId,
                surface.Name,
                surface.ProgramNames.Select(programName => programs.First(program => program.Name == programName).AssetId).ToArray())).ToArray();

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
                new EquatableArray<string>(stableIds.ToImmutableArray()),
                hasPass,
                canEmit);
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
            string logicalName,
            string contractId,
            IReadOnlyList<ProgramInfo> programs,
            TranslationContext context,
            ref bool canEmit)
        {
            var result = new List<SurfaceInfo>();
            var accessorNames = new HashSet<string>(StringComparer.Ordinal);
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
                string[] programNames = attribute.ConstructorArguments.Length > 1
                    ? attribute.ConstructorArguments[1].Values.Select(value => value.Value as string ?? string.Empty).ToArray()
                    : Array.Empty<string>();
                string id = ShaderStableIds.ForAttribute(attribute, "Surface", "surface/" + contractId + "/" + surfaceName, context);
                if (string.IsNullOrWhiteSpace(surfaceName) ||
                    programNames.Length == 0 ||
                    programNames.Distinct(StringComparer.Ordinal).Count() != programNames.Length ||
                    programNames.Any(programName => !programs.Any(program => string.Equals(program.Name, programName, StringComparison.Ordinal))))
                {
                    context.Report("AIBOU092", "Surface '" + surfaceName + "' must refer to existing, unique program names", attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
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

                result.Add(new SurfaceInfo(id, surfaceName, new EquatableArray<string>(programNames.ToImmutableArray())));
            }

            return result;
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
            bool dynamicOffset = binding.NamedArguments.Any(pair => pair.Key == "DynamicOffset" && pair.Value.Value is true);
            int arrayLength = TranslationContext.GetAttribute(field, "ArrayLengthAttribute") is { ConstructorArguments.Length: > 0 } arrayAttribute &&
                              arrayAttribute.ConstructorArguments[0].Value is int arraySize
                ? arraySize
                : 1;
            string scope = SymbolEqualityComparer.Default.Equals(owner, field.ContainingType)
                ? string.Empty
                : SourceModuleName(field.ContainingType) + "/";
            string id = ShaderStableIds.ForSymbol(field, "shader/" + contractId + "/resource/" + scope + field.Name, context);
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
                hasDynamicOffset: dynamicOffset);
            return true;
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
