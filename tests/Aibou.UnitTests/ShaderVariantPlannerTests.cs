using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderVariantPlannerTests
{
    [Fact]
    public void PackagedShadowStages_ExactlyCoverIndependentQualityAndDrawDomain()
    {
        var catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        var shader = catalog.Shaders.Single(asset => asset.Name == ShaderLibrary.StandardTemplateName);
        var state = RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
        const ShaderPassId pass = ShaderPassId.ShadowCaster;
        ShaderSet Set(params ShaderSetQuality[] qualities) => new(
            [shader], [new("stone", shader, ShaderFeatureFlags.None, ShadingModelId.Pbr, state)],
            [new("base", ShaderCapabilityFlags.None, [new(pass, 1)])], qualities: qualities);
        ShaderVariantArchive Cook(ShaderSet set) => ShaderVariantArchive.Open("wgsl", ShaderSetCooker.Cook(
            set, "wgsl", RhiShaderTarget.Wgsl, catalog.SourceProvider, new PrecompiledWgslShaderCompiler()));
        var set = Set(new("base"), new("cutout", ShaderFeatureFlags.AlphaTest));
        var complete = Cook(set);
        var incomplete = Cook(Set(new ShaderSetQuality("base")));
        var empty = new InMemoryShaderSourceProvider();
        ShaderVariantCache Replay(ShaderVariantArchive archive) =>
            new(archive, new ShaderPreprocessor(empty), empty, _ => shader, RhiShaderTarget.Wgsl);
        var replay = Replay(complete);
        var omitted = Replay(incomplete);
        var expected = new HashSet<ShaderVariantKey>();
        foreach (var draw in new[] { ShaderFeatureFlags.None, ShaderFeatureFlags.Skinned,
            ShaderFeatureFlags.Morph, ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph })
        {
            var solid = new ShaderPermutationKey(draw, ShadingModelId.Pbr);
            var cutout = new ShaderPermutationKey(draw | ShaderFeatureFlags.AlphaTest, ShadingModelId.Pbr);
            expected.Add(new(shader.Id, pass, ShaderStage.Vertex, solid));
            expected.Add(new(shader.Id, pass, ShaderStage.Vertex, cutout));
            expected.Add(new(shader.Id, pass, ShaderStage.Pixel, cutout));
        }
        var planned = set.PlanPipelineVariants().Entries.SelectMany(entry => entry.Stages.Select(stage =>
            new ShaderVariantKey(entry.Key.ShaderId, entry.Key.Pass, stage.Stage, entry.Key.Permutation)));
        Assert.True(expected.SetEquals(planned));
        Assert.Equal(expected.Count, complete.VariantIdentities.Count);
        Assert.All(complete.VariantIdentities, identity => Assert.StartsWith("program:v1:", identity));
        foreach (var key in expected)
        {
            Assert.NotEmpty(replay.GetOrCompile(key));
            if (key.Permutation.FeatureFlags.HasFlag(ShaderFeatureFlags.AlphaTest))
            {
                Assert.Throws<InvalidOperationException>(() => omitted.GetOrCompile(key));
            }
        }
    }

    [Fact]
    public void Plan_EnumeratesIndependentFiveAxisDomainAndDeduplicatesNormalizedKeys()
    {
        Quality[] qualities = [new("low", ShaderFeatureFlags.None), new("high", ShaderFeatureFlags.AlphaTest)];
        Material[] materials = [new("stone", ShaderFeatureFlags.None), new("leaf", ShaderFeatureFlags.AlphaTest)];
        Mesh[] meshes =
        [
            new("static", ShaderFeatureFlags.None),
            new("skinned", ShaderFeatureFlags.Skinned),
            new("pre-skinned", ShaderFeatureFlags.None)
        ];
        Pass[] passes =
        [
            new(ShaderPassId.ForwardMain, 1, false),
            new(ShaderPassId.ShadowCaster, 2, false),
            new(ShaderPassId.MeshletForward, 3, true)
        ];
        Hardware[] hardware =
        [
            new("base", false),
            new("mesh", true)
        ];
        RenderStateKey state = RenderStateKey.Create(
            RhiCullMode.Back,
            RhiBlendMode.Opaque,
            RhiDepthMode.ReadWriteLessEqual);

        ShaderVariantPlan plan = ShaderVariantPlanner.Plan(
            qualities,
            materials,
            meshes,
            passes,
            hardware,
            static choice => choice.Name,
            static choice => choice.Name,
            static choice => choice.Name,
            static choice => choice.PassId.ToString(),
            static choice => choice.Name,
            (quality, material, mesh, pass, tier) =>
            {
                if (pass.RequiresMeshHardware && !tier.MeshHardware)
                {
                    return ShaderVariantPlanCandidate.Exclude(
                        "hardware",
                        $"Tier '{tier.Name}' does not provide mesh-shader support.");
                }

                ShaderPermutationKey key = ShaderVariantPlanner.Normalize(
                    quality.Features | material.Features | mesh.Features,
                    ShadingModelId.MToon,
                    ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.Skinned,
                    pass.PassId);
                return ShaderVariantPlanCandidate.Include(new PipelineVariantKey(
                    1,
                    pass.PassId,
                    pass.Layout,
                    state,
                    key));
            });

        HashSet<PipelineVariantKey> independentlyEnumerated = [];
        foreach (Quality quality in qualities)
        {
            foreach (Material material in materials)
            {
                foreach (Mesh mesh in meshes)
                {
                    foreach (Pass pass in passes)
                    {
                        foreach (Hardware tier in hardware)
                        {
                            if (pass.RequiresMeshHardware && !tier.MeshHardware)
                            {
                                continue;
                            }

                            ShaderFeatureFlags features =
                                (quality.Features | material.Features | mesh.Features) &
                                (ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.Skinned);
                            ShadingModelId model = pass.PassId == ShaderPassId.ShadowCaster
                                ? ShadingModelId.Pbr
                                : ShadingModelId.MToon;
                            independentlyEnumerated.Add(new PipelineVariantKey(
                                1,
                                pass.PassId,
                                pass.Layout,
                                state,
                                new ShaderPermutationKey(features, model)));
                        }
                    }
                }
            }
        }

        Assert.True(independentlyEnumerated.SetEquals(plan.Variants));
        Assert.Equal(qualities.Length * materials.Length * meshes.Length * passes.Length * hardware.Length, plan.CandidateCount);
        Assert.Equal(plan.CandidateCount - 12, plan.IncludedCandidateCount);
        Assert.Equal(plan.IncludedCandidateCount - plan.Variants.Count, plan.DeduplicatedCandidateCount);
        Assert.Equal(new[] { "quality", "material", "mesh", "pass", "hardware" }, plan.AxisCounts.Select(axis => axis.Axis));
        Assert.Equal(qualities.Length, plan.AxisCounts[0].ChoiceCount);
        Assert.Equal(meshes.Length, plan.AxisCounts[2].ChoiceCount);
        Assert.Equal(12, plan.AxisCounts.Single(axis => axis.Axis == "hardware").RejectedCandidateCount);
        Assert.All(plan.AxisCounts, axis => Assert.Equal(plan.CandidateCount, axis.CandidateCount));
    }

    [Fact]
    public void ShaderSetPlan_ReportsQualityAndMeshCountsAndDeduplicatesPreSkinnedAlias()
    {
        ShaderAsset shader = new(
            1,
            "Planner/Surface",
            ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.Skinned,
            ShadingModelId.Pbr);
        shader.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        RenderStateKey state = RenderStateKey.Create(
            RhiCullMode.Back,
            RhiBlendMode.Opaque,
            RhiDepthMode.ReadWriteLessEqual);
        ShaderSet set = new(
            [shader],
            [new ShaderSetMaterial("surface", shader, ShaderFeatureFlags.None, ShadingModelId.Pbr, state)],
            [new ShaderSetTier("desktop", ShaderCapabilityFlags.None,
                [new ShaderSetPass(ShaderPassId.ForwardMain, 1)])],
            qualities:
            [
                new ShaderSetQuality("low"),
                new ShaderSetQuality("high", ShaderFeatureFlags.AlphaTest)
            ]);

        ShaderVariantPlan plan = set.PlanPipelineVariants();

        Assert.Equal(2, plan.AxisCounts.Single(axis => axis.Axis == "quality").ChoiceCount);
        Assert.Equal(5, plan.AxisCounts.Single(axis => axis.Axis == "mesh").ChoiceCount);
        Assert.Equal(10, plan.CandidateCount);
        Assert.Equal(4, plan.Variants.Count);
        Assert.Equal(6, plan.DeduplicatedCandidateCount);
        Assert.All(plan.Entries, entry =>
        {
            Assert.Contains(entry.Stages, stage => stage.Stage == ShaderStage.Vertex);
            Assert.Contains(entry.Stages, stage => stage.Stage == ShaderStage.Pixel);
        });
    }

    [Fact]
    public void Plan_UsesLinkedShadowStagesForNormalizedAlphaTestVariants()
    {
        ShaderAsset shader = new(
            2,
            "Planner/Shadow",
            ShaderFeatureFlags.AlphaTest,
            ShadingModelId.Pbr);
        shader.AssignPass(ShaderPassId.ShadowCaster, new ShaderPassSource
        {
            LogicalPath = "Passes/Shadow",
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = "ShadowPS"
        });
        RenderStateKey state = RenderStateKey.Create(
            RhiCullMode.Back,
            RhiBlendMode.Opaque,
            RhiDepthMode.ReadWriteLessEqual);
        ShaderSet set = new(
            [shader],
            [
                new ShaderSetMaterial("opaque", shader, ShaderFeatureFlags.None, ShadingModelId.Pbr, state),
                new ShaderSetMaterial("cutout", shader, ShaderFeatureFlags.AlphaTest, ShadingModelId.Pbr, state)
            ],
            [new ShaderSetTier("desktop", ShaderCapabilityFlags.None,
                [new ShaderSetPass(ShaderPassId.ShadowCaster, 1)])]);

        ShaderVariantPlan plan = set.PlanPipelineVariants();

        Assert.NotEmpty(plan.Entries);
        foreach (ShaderVariantPlanEntry entry in plan.Entries)
        {
            bool alphaTest = (entry.Key.Permutation.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0;
            Assert.Contains(entry.Stages, stage => stage.Stage == ShaderStage.Vertex);
            Assert.Equal(alphaTest, entry.Stages.Any(stage => stage.Stage == ShaderStage.Pixel));
        }
    }

    [Fact]
    public void Cook_TypedGeneratedEntryUsesOnlyItsContractAndEntryRequirements()
    {
        const string contractId = "8d19745f-9ce1-4e50-a216-fdc2f421fd8a";
        const string portableId = "5643220f-35ae-4d32-8b29-079edfe083f1";
        const string advancedId = "76ab2c73-31c7-41b7-a171-16b06f93d922";
        const string source = "@compute @workgroup_size(1) fn Portable() {}";
        ShaderContract contract = new(
            contractId,
            "TypedGenerated",
            ShaderContractKind.Library,
            entries:
            [
                new ShaderContractEntry(portableId, "Portable", ShaderContractStage.Compute, new ShaderStageSignature()),
                new ShaderContractEntry(
                    advancedId,
                    "Advanced",
                    ShaderContractStage.Compute,
                    new ShaderStageSignature(),
                    (uint)ShaderFeature.BindlessResources)
            ]);
        GeneratedShaderModule module = new(
            "TypedGenerated",
            [new GeneratedShaderArtifact(
                ShaderLanguage.Wgsl,
                source,
                "Shaders/TypedGenerated.wgsl",
                entryIds: [portableId])],
            [
                new GeneratedShaderEntry("Portable", ShaderStageKind.Compute, AssetId: portableId),
                new GeneratedShaderEntry(
                    "Advanced",
                    ShaderStageKind.Compute,
                    RequiredFeatures: ShaderFeature.BindlessResources,
                    AssetId: advancedId)
            ],
            ShaderFeature.None,
            contract);
        ShaderSet set = new(
            [],
            [],
            [new ShaderSetTier("webgpu", ShaderCapabilityFlags.None, [])],
            extraGeneratedShaderEntries:
            [
                new ShaderSetExtraGeneratedShaderEntry(
                    module,
                    "Portable",
                    RequestName: "TypedPortable")
            ]);

        byte[] bytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RhiShaderTarget.Wgsl,
            new MemoryShaderSourceProvider(new Dictionary<string, string>()),
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);

        Assert.Single(archive.VariantIdentities);
    }

    [Fact]
    public void Plan_RejectsExpansionPastFiniteStandardLimitWithoutPruning()
    {
        RepeatedChoiceList<string> unboundedQuality = new(ShaderVariantPlanner.MaximumCandidates + 1);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            ShaderVariantPlanner.Plan(
                unboundedQuality,
                new[] { "material" },
                new[] { "mesh" },
                new[] { "pass" },
                new[] { "hardware" },
                static value => value,
                static value => value,
                static value => value,
                static value => value,
                static value => value,
                static (_, _, _, _, _) => throw new Xunit.Sdk.XunitException("Oversized plans must fail before candidate evaluation.")));

        Assert.Contains("'quality' axis", error.Message, StringComparison.Ordinal);
        Assert.Contains("No legal variants were pruned.", error.Message, StringComparison.Ordinal);
    }

    private readonly record struct Quality(string Name, ShaderFeatureFlags Features);
    private readonly record struct Material(string Name, ShaderFeatureFlags Features);
    private readonly record struct Mesh(string Name, ShaderFeatureFlags Features);
    private readonly record struct Pass(ShaderPassId PassId, byte Layout, bool RequiresMeshHardware);
    private readonly record struct Hardware(string Name, bool MeshHardware);

    private sealed class RepeatedChoiceList<T>(int count) : IReadOnlyList<T>
    {
        public int Count { get; } = count;
        public T this[int index] => throw new Xunit.Sdk.XunitException("Oversized plans must fail before indexing their axes.");

        public IEnumerator<T> GetEnumerator() =>
            throw new Xunit.Sdk.XunitException("Oversized plans must fail before enumerating their axes.");

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MemoryShaderSourceProvider(IReadOnlyDictionary<string, string> sources) : IShaderSourceProvider
    {
        public bool TryReadSource(string logicalPath, out string source) =>
            sources.TryGetValue(logicalPath, out source!);
    }
}
