using Aibou.Shaders.Contracts;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderContractTests
{
    [Fact]
    public void CodecProducesCanonicalJsonAndRoundTripsTheContract()
    {
        ShaderContract contract = CreateContract(reverseCollections: false);

        string json = ShaderContractCodec.Serialize(contract);
        ShaderContract decoded = ShaderContractCodec.Deserialize(json);

        Assert.Equal(json, ShaderContractCodec.Serialize(decoded));
        Assert.Equal(ShaderContract.CurrentSchemaVersion, decoded.SchemaVersion);
        Assert.Equal(1u, decoded.RequiredFeatures);
        Assert.True(ShaderContractCodec.IsCompatible(decoded));
        Assert.False(ShaderContractCodec.IsCompatible(decoded.SchemaVersion + 1));
        Assert.Equal("vs_6_6", decoded.Compatibility.MinimumHlslProfile);
        Assert.Equal(2, decoded.Entries.Count);
        Assert.Equal(ShaderContractStage.Vertex, decoded.FindEntry(VertexEntryId)!.Stage);
        Assert.Equal(ShaderContractStage.Pixel, decoded.FindEntry(PixelEntryId)!.Stage);
        Assert.Equal(new[] { VertexEntryId, PixelEntryId }, decoded.FindProgram(ProgramId)!.EntryIds);
        Assert.Equal(new[] { ProgramId }, decoded.FindSurface(SurfaceId)!.ProgramIds);
        var programReference = new ShaderProgramReference(Guid.Parse(decoded.AssetId), Guid.Parse(ProgramId));
        Assert.Equal(decoded.FindProgram(programReference.ProgramId), decoded.Programs[0]);
        Assert.Equal("Aibou/Surface", decoded.Dependencies[0].LogicalPath);
        Assert.Equal(ShaderResourceKind.Texture, decoded.Resources[0].Kind);
        Assert.Equal("TEXCOORD0", decoded.Entries[1].Signature.Inputs[0].Semantic);
    }

    [Fact]
    public void CodecSortsSetLikeCollectionsButPreservesProgramStageOrder()
    {
        string forward = ShaderContractCodec.Serialize(CreateContract(reverseCollections: false));
        string reversed = ShaderContractCodec.Serialize(CreateContract(reverseCollections: true));

        Assert.Equal(forward, reversed);
        Assert.Contains("\"entryIds\":[\"" + VertexEntryId + "\",\"" + PixelEntryId + "\"]", forward);
    }

    [Fact]
    public void CodecRoundTripsStandardSurfaceFamilyAndCanonicalPassMappings()
    {
        string forward = ShaderContractCodec.Serialize(CreateSurfaceContract(reversePasses: false));
        string reversed = ShaderContractCodec.Serialize(CreateSurfaceContract(reversePasses: true));

        Assert.Equal(forward, reversed);
        ShaderSurfaceDescriptor surface = Assert.Single(ShaderContractCodec.Deserialize(forward).Surfaces);
        Assert.Equal(ShaderSurfaceFamily.Standard, surface.Family);
        Assert.Equal(new[] { ShaderSurfacePass.ForwardMain, ShaderSurfacePass.Outline },
            surface.Passes.Select(pass => pass.Pass).ToArray());
        Assert.All(surface.Passes, pass => Assert.Equal(ProgramId, pass.ProgramId));
        Assert.All(surface.Passes, pass => Assert.Equal("Surfaces/Paint", pass.LogicalPath));
    }

    [Fact]
    public void CodecRejectsSurfacePassesWithInvalidFamilyOrAttachmentSignature()
    {
        Assert.Throws<ArgumentException>(() =>
            ShaderContractCodec.Serialize(CreateSurfaceContract(family: ShaderSurfaceFamily.None)));
        Assert.Throws<ArgumentException>(() =>
            ShaderContractCodec.Serialize(CreateSurfaceContract(invalidAttachments: true)));
        Assert.Throws<ArgumentException>(() =>
            ShaderContractCodec.Serialize(CreateSurfaceContractWithIncompatibleVertexPass()));
    }

    [Fact]
    public void CodecRejectsUnsupportedSchemasAndNonCanonicalAssetIds()
    {
        string json = ShaderContractCodec.Serialize(CreateContract(reverseCollections: false));

        Assert.Throws<FormatException>(() =>
            ShaderContractCodec.Deserialize(json.Replace($"\"schemaVersion\":{ShaderContract.CurrentSchemaVersion}",
                "\"schemaVersion\":999", StringComparison.Ordinal)));
        Assert.Throws<ArgumentException>(() =>
            ShaderContractCodec.Serialize(new ShaderContract(
                "A0000000-0000-0000-0000-000000000001",
                "bad-id",
                ShaderContractKind.Program)));
    }

    [Fact]
    public void CodecRejectsDuplicateJsonPropertiesAndBrokenReferences()
    {
        Assert.Throws<FormatException>(() => ShaderContractCodec.Deserialize("{\"schemaVersion\":1,\"schemaVersion\":1}"));

        ShaderContract contract = CreateContract(reverseCollections: false);
        ShaderProgramDescriptor invalidProgram = new(
            "50000000-0000-0000-0000-000000000001",
            "Missing",
            ShaderProgramKind.Graphics,
            new[] { "60000000-0000-0000-0000-000000000099" });
        ShaderContract invalid = new(
            contract.AssetId,
            contract.Name,
            contract.Kind,
            contract.Entries,
            contract.Resources,
            contract.Dependencies,
            contract.VariantDomains,
            new[] { invalidProgram },
            contract.Surfaces,
            contract.LogicalPath,
            contract.Compatibility);

        Assert.Throws<ArgumentException>(() => ShaderContractCodec.Serialize(invalid));
    }

    [Fact]
    public void StableIdsRequireCanonicalLowercaseGuidFormat()
    {
        const string id = "e6a54f22-0fc4-41b9-8d2f-64e082e5b77f";
        Assert.True(ShaderContractCodec.TryParseStableId(id, out Guid parsed));
        Assert.Equal(Guid.Parse(id), parsed);
        Assert.False(ShaderContractCodec.TryParseStableId(id.ToUpperInvariant(), out _));
        Assert.False(ShaderContractCodec.TryParseStableId("vertex-entry", out _));
    }

    [Fact]
    public void EmptyLibraryTemplateAndIncludeContractsRoundTrip()
    {
        ShaderContractKind[] kinds =
        [
            ShaderContractKind.Library,
            ShaderContractKind.Template,
            ShaderContractKind.Include,
        ];

        for (int index = 0; index < kinds.Length; index++)
        {
            var contract = new ShaderContract(
                "90000000-0000-0000-0000-00000000000" + (index + 1),
                kinds[index].ToString(),
                kinds[index]);

            ShaderContract decoded = ShaderContractCodec.Deserialize(ShaderContractCodec.Serialize(contract));

            Assert.Equal(kinds[index], decoded.Kind);
            Assert.Empty(decoded.Entries);
            Assert.Empty(decoded.Programs);
            Assert.Empty(decoded.Surfaces);
        }
    }

    [Fact]
    public void ComputeProgramRoundTripsStageAndThreadGroupSignature()
    {
        const string computeEntryId = "a0000000-0000-0000-0000-000000000001";
        const string computeProgramId = "b0000000-0000-0000-0000-000000000001";
        var entry = new ShaderContractEntry(
            computeEntryId,
            "CullCS",
            ShaderContractStage.Compute,
            new ShaderStageSignature(),
            requiredFeatures: 4,
            threadGroupSizeX: 8,
            threadGroupSizeY: 4,
            threadGroupSizeZ: 1);
        var contract = new ShaderContract(
            "c0000000-0000-0000-0000-000000000001",
            "Compute",
            ShaderContractKind.Program,
            entries: new[] { entry },
            programs: new[]
            {
                new ShaderProgramDescriptor(computeProgramId, "Cull", ShaderProgramKind.Compute, new[] { computeEntryId }),
            });

        ShaderContract decoded = ShaderContractCodec.Deserialize(ShaderContractCodec.Serialize(contract));

        Assert.Equal(ShaderContractStage.Compute, decoded.Entries[0].Stage);
        Assert.Equal((8, 4, 1),
            (decoded.Entries[0].ThreadGroupSizeX, decoded.Entries[0].ThreadGroupSizeY, decoded.Entries[0].ThreadGroupSizeZ));
        Assert.Equal(ShaderProgramKind.Compute, decoded.Programs[0].Kind);
    }

    [Fact]
    public void EntryFallbacksRoundTripAndRejectCycles()
    {
        const string portableId = "d0000000-0000-0000-0000-000000000001";
        const string waveId = "d0000000-0000-0000-0000-000000000002";
        var portable = new ShaderContractEntry(
            portableId,
            "Portable",
            ShaderContractStage.Pixel,
            new ShaderStageSignature());
        var wave = new ShaderContractEntry(
            waveId,
            "Wave",
            ShaderContractStage.Pixel,
            new ShaderStageSignature(),
            requiredFeatures: (uint)Aibou.Shaders.ShaderFeature.WaveOperations,
            fallbackEntryId: portableId);
        var valid = new ShaderContract(
            "d0000000-0000-0000-0000-000000000003",
            "Fallbacks",
            ShaderContractKind.Program,
            entries: new[] { portable, wave });

        ShaderContract decoded = ShaderContractCodec.Deserialize(ShaderContractCodec.Serialize(valid));

        Assert.Equal(portableId, decoded.FindEntry(waveId)!.FallbackEntryId);
        var cycle = new ShaderContract(
            valid.AssetId,
            valid.Name,
            valid.Kind,
            entries: new[]
            {
                new ShaderContractEntry(portableId, "Portable", ShaderContractStage.Pixel, new ShaderStageSignature(), fallbackEntryId: waveId),
                new ShaderContractEntry(waveId, "Wave", ShaderContractStage.Pixel, new ShaderStageSignature(), fallbackEntryId: portableId),
            });
        Assert.Throws<ArgumentException>(() => ShaderContractCodec.Serialize(cycle));
    }

    private static ShaderContract CreateContract(bool reverseCollections)
    {
        var vertex = new ShaderContractEntry(
            VertexEntryId,
            "MainVS",
            ShaderContractStage.Vertex,
            new ShaderStageSignature(
                outputs: new[]
                {
                    new ShaderInterfaceVariable("uv", "TEXCOORD0", "float2", location: 0),
                    new ShaderInterfaceVariable("position", "SV_Position", "float4", location: -1, systemValue: "Position"),
                }),
            requiredFeatures: 2,
            resourceIds: new[] { TextureResourceId },
            dependencyIds: new[] { DependencyId });
        var pixel = new ShaderContractEntry(
            PixelEntryId,
            "MainPS",
            ShaderContractStage.Pixel,
            new ShaderStageSignature(
                inputs: new[] { new ShaderInterfaceVariable("uv", "TEXCOORD0", "float2", location: 0) },
                outputs: new[] { new ShaderInterfaceVariable("color", "SV_Target0", "float4", location: 0, systemValue: "Target") }),
            requiredFeatures: 0,
            resourceIds: new[] { TextureResourceId });
        var entries = reverseCollections
            ? new[] { pixel, vertex }
            : new[] { vertex, pixel };

        var resource = new ShaderResourceDescriptor(
            TextureResourceId,
            "Albedo",
            ShaderResourceKind.Texture,
            ShaderResourceAccess.ReadOnly,
            "Texture2D<float4>",
            group: 1,
            binding: 2,
            visibility: ShaderContractStageMask.Pixel,
            format: "rgba8unorm");
        var dependency = new ShaderDependency(
            "Surface",
            ShaderDependencyKind.Include,
            DependencyId,
            "Aibou/Surface");
        var quality = new ShaderVariantDomain(
            "70000000-0000-0000-0000-000000000001",
            "Quality",
            ShaderVariantDomainKind.Quality,
            new[] { "Low", "High" });
        var program = new ShaderProgramDescriptor(
            ProgramId,
            "Forward",
            ShaderProgramKind.Graphics,
            new[] { VertexEntryId, PixelEntryId },
            requiredFeatures: 2);
        var surface = new ShaderSurfaceDescriptor(SurfaceId, "Surface", new[] { ProgramId });

        return new ShaderContract(
            "10000000-0000-0000-0000-000000000001",
            "Example",
            ShaderContractKind.Program,
            entries,
            new[] { resource },
            new[] { dependency },
            new[] { quality },
            new[] { program },
            new[] { surface },
            logicalPath: "Passes/Example",
            compatibility: new ShaderCompatibility(minimumHlslProfile: "vs_6_6"),
            requiredFeatures: 1);
    }

    private static ShaderContract CreateSurfaceContract(
        bool reversePasses = false,
        bool invalidAttachments = false,
        ShaderSurfaceFamily family = ShaderSurfaceFamily.Standard)
    {
        var vertex = new ShaderContractEntry(
            VertexEntryId,
            "MainVS",
            ShaderContractStage.Vertex,
            new ShaderStageSignature(
                inputs: new[] { new ShaderInterfaceVariable("position", "POSITION0", "float3", location: 0) },
                outputs: new[] { new ShaderInterfaceVariable("position", "SV_POSITION", "float4", systemValue: "Position") }));
        ShaderInterfaceVariable[] targets = Enumerable.Range(0, invalidAttachments ? 1 : 4)
            .Select(index => new ShaderInterfaceVariable(
                "target" + index,
                "SV_TARGET" + index,
                "float4",
                location: index,
                systemValue: "Target"))
            .ToArray();
        var pixel = new ShaderContractEntry(
            PixelEntryId,
            "MainPS",
            ShaderContractStage.Pixel,
            new ShaderStageSignature(
                outputs: targets));
        var program = new ShaderProgramDescriptor(
            ProgramId,
            "Main",
            ShaderProgramKind.Graphics,
            new[] { VertexEntryId, PixelEntryId });
        ShaderSurfacePassDescriptor[] passes =
        [
            new(ShaderSurfacePass.ForwardMain, ProgramId, "Surfaces/Paint"),
            new(ShaderSurfacePass.Outline, ProgramId, "Surfaces/Paint")
        ];
        if (reversePasses)
        {
            Array.Reverse(passes);
        }

        return new ShaderContract(
            "10000000-0000-0000-0000-000000000009",
            "Surface",
            ShaderContractKind.Program,
            entries: new[] { vertex, pixel },
            programs: new[] { program },
            surfaces: new[]
            {
                new ShaderSurfaceDescriptor(SurfaceId, "Paint", family: family, passes: passes)
            });
    }

    private static ShaderContract CreateSurfaceContractWithIncompatibleVertexPass()
    {
        const string outlineVertexId = "20000000-0000-0000-0000-000000000002";
        const string outlineProgramId = "50000000-0000-0000-0000-000000000002";
        var vertex = new ShaderContractEntry(
            VertexEntryId,
            "MainVS",
            ShaderContractStage.Vertex,
            new ShaderStageSignature(
                inputs: new[] { new ShaderInterfaceVariable("position", "POSITION0", "float3", location: 0) },
                outputs: new[] { new ShaderInterfaceVariable("position", "SV_POSITION", "float4", systemValue: "Position") }));
        var outlineVertex = new ShaderContractEntry(
            outlineVertexId,
            "OutlineVS",
            ShaderContractStage.Vertex,
            new ShaderStageSignature(
                inputs: new[] { new ShaderInterfaceVariable("custom", "CUSTOM0", "float3", location: 0) },
                outputs: new[] { new ShaderInterfaceVariable("position", "SV_POSITION", "float4", systemValue: "Position") }));
        var pixel = new ShaderContractEntry(
            PixelEntryId,
            "MainPS",
            ShaderContractStage.Pixel,
            new ShaderStageSignature(outputs: Enumerable.Range(0, 4)
                .Select(index => new ShaderInterfaceVariable(
                    "target" + index,
                    "SV_TARGET" + index,
                    "float4",
                    location: index,
                    systemValue: "Target"))
                .ToArray()));
        var forwardProgram = new ShaderProgramDescriptor(
            ProgramId,
            "Forward",
            ShaderProgramKind.Graphics,
            new[] { VertexEntryId, PixelEntryId });
        var outlineProgram = new ShaderProgramDescriptor(
            outlineProgramId,
            "Outline",
            ShaderProgramKind.Graphics,
            new[] { outlineVertexId, PixelEntryId });
        return new ShaderContract(
            "10000000-0000-0000-0000-000000000009",
            "IncompatibleVertexSurface",
            ShaderContractKind.Program,
            entries: new[] { vertex, outlineVertex, pixel },
            programs: new[] { forwardProgram, outlineProgram },
            surfaces:
            [
                new ShaderSurfaceDescriptor(
                    SurfaceId,
                    "Paint",
                    family: ShaderSurfaceFamily.Standard,
                    passes:
                    [
                        new ShaderSurfacePassDescriptor(ShaderSurfacePass.ForwardMain, ProgramId, "Surfaces/Paint"),
                        new ShaderSurfacePassDescriptor(ShaderSurfacePass.Outline, outlineProgramId, "Surfaces/Paint")
                    ])
            ]);
    }

    private const string VertexEntryId = "20000000-0000-0000-0000-000000000001";
    private const string PixelEntryId = "30000000-0000-0000-0000-000000000001";
    private const string TextureResourceId = "40000000-0000-0000-0000-000000000001";
    private const string ProgramId = "50000000-0000-0000-0000-000000000001";
    private const string SurfaceId = "60000000-0000-0000-0000-000000000001";
    private const string DependencyId = "80000000-0000-0000-0000-000000000001";
}
