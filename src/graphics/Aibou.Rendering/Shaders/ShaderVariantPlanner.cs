namespace Aibou.Rendering.Shaders;

/// <summary>Enumerates the shared finite quality/material/mesh/pass/hardware domain for shader variants.</summary>
public static class ShaderVariantPlanner
{
    /// <summary>Hard safety bound; a larger plan fails in full rather than silently pruning legal variants.</summary>
    public const int MaximumCandidates = 1_000_000;

    /// <summary>Normalizes material and draw features using the same rules used by cooker planning.</summary>
    public static ShaderPermutationKey Normalize(
        ShaderFeatureFlags features,
        ShadingModelId shadingModel,
        ShaderFeatureFlags templateSupportedFeatures,
        ShaderPassId pass)
    {
        uint masked = (uint)(features & templateSupportedFeatures & ShaderPermutationKey.GetPassRelevantFeatures(pass));
        ShadingModelId normalizedModel = pass is ShaderPassId.ShadowCaster or ShaderPassId.RsmCaster or ShaderPassId.DepthPrePass
            ? ShadingModelId.Pbr
            : shadingModel;
        return new ShaderPermutationKey(masked, (byte)normalizedModel);
    }

    /// <summary>Enumerates all five declared axes, records exclusions, and deduplicates normalized keys.</summary>
    internal static ShaderVariantPlan Plan<TQuality, TMaterial, TMesh, TPass, THardware>(
        IReadOnlyList<TQuality> qualities,
        IReadOnlyList<TMaterial> materials,
        IReadOnlyList<TMesh> meshes,
        IReadOnlyList<TPass> passes,
        IReadOnlyList<THardware> hardware,
        Func<TQuality, string> qualityName,
        Func<TMaterial, string> materialName,
        Func<TMesh, string> meshName,
        Func<TPass, string> passName,
        Func<THardware, string> hardwareName,
        Func<TQuality, TMaterial, TMesh, TPass, THardware, ShaderVariantPlanCandidate> evaluate)
    {
        ArgumentNullException.ThrowIfNull(qualities);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(meshes);
        ArgumentNullException.ThrowIfNull(passes);
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(qualityName);
        ArgumentNullException.ThrowIfNull(materialName);
        ArgumentNullException.ThrowIfNull(meshName);
        ArgumentNullException.ThrowIfNull(passName);
        ArgumentNullException.ThrowIfNull(hardwareName);
        ArgumentNullException.ThrowIfNull(evaluate);

        string[] axisNames = ["quality", "material", "mesh", "pass", "hardware"];
        int[] axisSizes = [qualities.Count, materials.Count, meshes.Count, passes.Count, hardware.Count];
        long candidateCount = 1;
        for (int i = 0; i < axisSizes.Length; i++)
        {
            try
            {
                candidateCount = checked(candidateCount * axisSizes[i]);
            }
            catch (OverflowException exception)
            {
                throw ExpansionLimit(axisNames[i], axisSizes[i], long.MaxValue, exception);
            }
        }

        if (candidateCount > MaximumCandidates)
        {
            int expandingAxis = Array.IndexOf(axisSizes, axisSizes.Max());
            throw ExpansionLimit(axisNames[expandingAxis], axisSizes[expandingAxis], candidateCount);
        }

        Dictionary<PipelineVariantKey, ShaderStageRequest[]> entries = [];
        List<ShaderVariantPlanRejection> rejections = [];
        long included = 0;
        long deduplicated = 0;
        Dictionary<string, long> rejectedByAxis = new(StringComparer.Ordinal);

        foreach (TQuality quality in qualities)
        {
            foreach (TMaterial material in materials)
            {
                foreach (TMesh mesh in meshes)
                {
                    foreach (TPass pass in passes)
                    {
                        foreach (THardware tier in hardware)
                        {
                            ShaderVariantPlanCandidate result = evaluate(quality, material, mesh, pass, tier);
                            if (result.Key is { } key)
                            {
                                included++;
                                ShaderStageRequest[] stages = result.Stages.ToArray();
                                if (entries.TryGetValue(key, out ShaderStageRequest[]? existingStages))
                                {
                                    deduplicated++;
                                    if (!existingStages.SequenceEqual(stages))
                                    {
                                        throw new InvalidOperationException(
                                            $"Equivalent normalized pipeline key '{key.Pass}' resolved to inconsistent linked stage requests.");
                                    }
                                }
                                else
                                {
                                    entries.Add(key, stages);
                                }

                                continue;
                            }

                            if (result.RejectedAxis is not { } rejectedAxis || result.RejectionReason is not { } reason)
                            {
                                throw new InvalidOperationException("A shader plan candidate must either include a key or explain its exclusion.");
                            }

                            rejectedByAxis[rejectedAxis] = rejectedByAxis.GetValueOrDefault(rejectedAxis) + 1;
                            rejections.Add(new ShaderVariantPlanRejection(
                                rejectedAxis,
                                $"{qualityName(quality)} / {materialName(material)} / {meshName(mesh)} / {passName(pass)} / {hardwareName(tier)}",
                                reason));
                        }
                    }
                }
            }
        }

        string[] reasons =
        [
            "Each declared quality choice contributes shader features; unsupported choices are rejected and normalized keys deduplicate.",
            "Each declared material contributes its shader, features, shading model, and fixed-function render state.",
            "Static, skinned, morphed, combined, and pre-skinned draws are finite; pre-skinned aliases static after normalization.",
            "Only tier-enabled passes with compatible material state are included.",
            "Capability tiers gate pass and shader requirements; unsupported requirements are reported as exclusions."
        ];
        ShaderVariantPlanAxisCount[] axisCounts = axisNames
            .Select((axis, index) => new ShaderVariantPlanAxisCount(
                axis,
                axisSizes[index],
                candidateCount,
                rejectedByAxis.GetValueOrDefault(axis),
                reasons[index]))
            .ToArray();

        return new ShaderVariantPlan(
            entries.Select(static pair =>
                new ShaderVariantPlanEntry(pair.Key, Array.AsReadOnly(pair.Value))),
            axisCounts,
            rejections,
            candidateCount,
            included,
            deduplicated);
    }

    private static InvalidOperationException ExpansionLimit(
        string axis,
        int choiceCount,
        long candidateCount,
        Exception? innerException = null) =>
        new(
            $"Shader variant plan expands to {candidateCount:N0} candidates; refusing standard use beyond the finite planner limit of {MaximumCandidates:N0}. " +
            $"The '{axis}' axis declares {choiceCount:N0} choices. No legal variants were pruned.",
            innerException);
}
