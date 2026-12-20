using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Exporters;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;
using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ContentTests
{
    [Fact]
    public async Task CloseUpVrm_PreservesOriginalGeometryWithoutSimplifiedLods()
    {
        byte[] data = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
        using var normal = new MemoryStream(data);
        using var exposed = new MemoryStream([0, 0, .. data], 1, data.Length + 1, false, true) { Position = 1 };
        var full = await new VrmAssetImporter().ImportModelAsync("avatar.vrm", normal);
        var quick = await new VrmAssetImporter { GenerateLods = false }.ImportModelAsync("avatar.vrm", exposed);
        var mesh = quick.Meshes[0];
        var lod = Assert.Single(mesh.Lods);
        Assert.NotEmpty(lod.Meshlets);
        Assert.Equal(full.Meshes[0].Indices[..(int)full.Meshes[0].Lods[0].IndexCount], mesh.Indices);
        Assert.Equal(full.Meshes[0].MorphTargets.Length, mesh.MorphTargets.Length);
        Assert.Equal(full.Meshes[0].Bounds, mesh.Bounds);
        Assert.Equal(exposed.Length, exposed.Position);
    }

    [Fact]
    public async Task ProceduralGlb_ReusesGeometryAndRoundTripsLodZeroAndPaint()
    {
        var vertices = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }.Select(p => new AibouVertex
        {
            Position = p,
            Normal = Vector3.UnitZ,
            Tangent = new(1, 0, 0, -1),
            TexCoord = new(p.X, p.Y),
            TexCoord1 = new(p.Y, p.X),
            Color = new(.125f, .5f, .75f, 1)
        }).ToArray();
        var mesh = new AibouMesh
        {
            Name = "Ear",
            Vertices = vertices,
            Indices = [2, 1, 0, 0, 1, 2],
            Lods = [new() { LodIndex = 1, IndexCount = 3 }, new() { LodIndex = 0, IndexOffset = 3, IndexCount = 3 }]
        };
        var gold = new AibouMaterial
        {
            Name = "Brass",
            AlphaCutoff = .42f,
            DoubleSided = true,
            Scalars = { [MaterialParameterNames.Metallic] = .54f },
            Vectors = { [MaterialParameterNames.Emissive] = new(4, 2, 1, 0) }
        };
        var scene = new GltfSceneBuilder();
        int head = scene.AddNode("Head \"雪\"");
        scene.AddNode("Ear.L", mesh, gold, parent: head);
        scene.AddNode("Ear.R", mesh, parent: head);
        using var glb = new MemoryStream();
        scene.WriteGlb(glb);
        byte[] first = glb.ToArray();
        using var text = new MemoryStream();
        scene.WriteGltf(text);
        var root = JsonNode.Parse(text.ToArray())!;
        string uri = (string)root["buffers"]![0]!["uri"]!;
        var payload = Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]);
        int jsonSize = BitConverter.ToInt32(first, 12);
        Assert.Equal(0, jsonSize % 4);
        Assert.Equal(first.Length, BitConverter.ToInt32(first, 8));
        Assert.Equal(payload, first[(28 + jsonSize)..]);
        Assert.Equal(3 * (12 + 12 + 16 + 8 + 8 + 16) + 12, payload.Length);
        Assert.Equal(1f, (float)root["accessors"]![0]!["max"]![1]!);
        glb.Position = 0;
        var model = await new GltfAssetImporter().ImportModelAsync("ears.glb", glb);
        Assert.Equal("Head \"雪\"", model.Nodes[0].Name);
        Assert.Equal([0, 1], model.MeshMaterialIndices);
        Assert.Equal(.54f, model.Materials[0].GetScalar(MaterialParameterNames.Metallic));
        Assert.Equal(.42f, model.Materials[0].AlphaCutoff);
        Assert.True(model.Materials[0].DoubleSided);
        Assert.Equal(4, model.Materials[0].GetScalar(MaterialParameterNames.EmissiveStrength));
        Assert.Equal(new Vector4(1, .5f, .25f, 0), model.Materials[0].GetVector(MaterialParameterNames.Emissive));
        Assert.All(model.Meshes, imported =>
        {
            Assert.Equal(3u, imported.Lods[0].IndexCount);
            Assert.Equal(new uint[] { 0, 1, 2 }, imported.Indices[..3]);
            Assert.Equal(vertices[1].TexCoord1, imported.Vertices[1].TexCoord1);
            Assert.Equal(vertices[1].Color, imported.Vertices[1].Color);
            Assert.Equal(vertices[1].Tangent, imported.Vertices[1].Tangent);
        });
        using var second = new MemoryStream();
        scene.WriteGlb(second);
        Assert.Equal(first, second.ToArray());
    }

    [Fact]
    public async Task GltfSkinning_ImportsVariableEightInfluencesAndReportsExplicitReduction()
    {
        using var source = CreateVariableInfluenceGlb();
        var fullImporter = new GltfAssetImporter();
        ModelImportResult fullImport = await fullImporter.ImportModelWithDiagnosticsAsync("weighted.glb", source);
        AibouModelPackage package = fullImport.Package;
        AibouMesh mesh = Assert.Single(package.Meshes);
        Assert.Equal(104, System.Runtime.InteropServices.Marshal.SizeOf<AibouVertex>());
        Assert.Empty(fullImport.SkinningDiagnostics);
        Assert.Equal(new uint[] { 4, 0, 1 }, mesh.SkinInfluenceRanges.Select(range => range.Count));
        Assert.Equal(5, mesh.SkinInfluences.Length);
        AibouSkinInfluenceRange firstRange = mesh.SkinInfluenceRanges[0];
        Assert.Equal(1f, mesh.Vertices[0].BoneWeights.X + mesh.Vertices[0].BoneWeights.Y
            + mesh.Vertices[0].BoneWeights.Z + mesh.Vertices[0].BoneWeights.W
            + mesh.SkinInfluences.Skip((int)firstRange.Offset).Take((int)firstRange.Count).Sum(influence => influence.Weight));

        Matrix4x4[] current = Enumerable.Range(0, 8).Select(i => Matrix4x4.CreateTranslation(i, 0, 0)).ToArray();
        Matrix4x4[] previous = Enumerable.Range(0, 8).Select(i => Matrix4x4.CreateTranslation(i + 10, 0, 0)).ToArray();
        var evaluated = AibouSkinning.EvaluatePosition(mesh, 0, current, previous, Vector3.Zero);
        Assert.Equal(3.5f, evaluated.Current.X, 5);
        Assert.Equal(13.5f, evaluated.Previous.X, 5);

        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteMesh(cooked, mesh);
        cooked.Position = 0;
        AibouMesh decoded = AibouBinaryCodec.ReadMesh(cooked);
        Assert.Equal(mesh.SkinInfluenceRanges, decoded.SkinInfluenceRanges);
        Assert.Equal(mesh.SkinInfluences, decoded.SkinInfluences);
        Assert.Equal(evaluated, AibouSkinning.EvaluatePosition(decoded, 0, current, previous, Vector3.Zero));
        byte[] cookedBytes = cooked.ToArray();
        int extensionOffset = cookedBytes.AsSpan().IndexOf(BitConverter.GetBytes(0x494E464Cu));
        Assert.True(extensionOffset >= 0);
        byte[] previousSchemaBytes = [.. cookedBytes];
        BitConverter.GetBytes((ushort)1).CopyTo(previousSchemaBytes, 4);
        using (var previousSchema = new MemoryStream(previousSchemaBytes))
        {
            Assert.Equal(mesh.SkinInfluences, AibouBinaryCodec.ReadMesh(previousSchema).SkinInfluences);
        }
        byte[] malformedTag = [.. cookedBytes];
        malformedTag[extensionOffset] ^= 0x80;
        using (var malformed = new MemoryStream(malformedTag))
        {
            Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMesh(malformed));
        }
        byte[] malformedWeight = [.. cookedBytes];
        int skinWeightOffset = extensionOffset + sizeof(uint) + sizeof(int)
            + mesh.SkinInfluenceRanges.Length * System.Runtime.InteropServices.Marshal.SizeOf<AibouSkinInfluenceRange>()
            + sizeof(int) + sizeof(uint);
        BitConverter.GetBytes(float.NaN).CopyTo(malformedWeight, skinWeightOffset);
        using (var malformed = new MemoryStream(malformedWeight))
        {
            Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMesh(malformed));
        }
        using var cookedPackage = new MemoryStream();
        AibouBinaryCodec.WriteModelPackage(cookedPackage, package);
        cookedPackage.Position = 0;
        AibouModelPackage decodedPackage = AibouBinaryCodec.ReadModelPackage(cookedPackage);
        Assert.Equal(mesh.SkinInfluences, Assert.Single(decodedPackage.Meshes).SkinInfluences);

        using var reducedSource = CreateVariableInfluenceGlb();
        var reducedImporter = new GltfAssetImporter(null, new GltfSkinningOptions { MaximumInfluences = 4 });
        ModelImportResult reducedImport = await reducedImporter.ImportModelWithDiagnosticsAsync("weighted.glb", reducedSource);
        AibouMesh reduced = Assert.Single(reducedImport.Package.Meshes);
        SkinInfluenceReductionDiagnostic diagnostic = Assert.Single(reducedImport.SkinningDiagnostics);
        Assert.Equal(2, diagnostic.ReducedVertexCount);
        Assert.Equal(.2f, diagnostic.MaximumDiscardedWeight);
        Assert.Equal(.7f, diagnostic.TotalDiscardedWeight, 5);
        Assert.Empty(reduced.SkinInfluences);
        Assert.All(reduced.Vertices, vertex => Assert.Equal(1f,
            vertex.BoneWeights.X + vertex.BoneWeights.Y + vertex.BoneWeights.Z + vertex.BoneWeights.W));

        using var rejectedSource = CreateVariableInfluenceGlb();
        var rejectImporter = new GltfAssetImporter(null, new GltfSkinningOptions
        {
            MaximumInfluences = 4,
            ReductionPolicy = SkinInfluenceReductionPolicy.Reject
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => rejectImporter.ImportModelAsync("weighted.glb", rejectedSource));

        using var vrmSource = CreateVariableInfluenceGlb();
        var vrmImporter = new VrmAssetImporter(new GltfSkinningOptions { MaximumInfluences = 4 });
        ModelImportResult vrmImport = await vrmImporter.ImportModelWithDiagnosticsAsync("weighted.vrm", vrmSource);
        AibouMesh vrmMesh = Assert.Single(vrmImport.Package.Meshes);
        Assert.Empty(vrmMesh.SkinInfluences);
        Assert.Equal(2, Assert.Single(vrmImport.SkinningDiagnostics).ReducedVertexCount);
    }

    [Fact]
    public async Task GltfSkinning_ConcurrentImportsKeepReductionDiagnosticsLocal()
    {
        using var reducedSource = CreateVariableInfluenceGlb();
        using var fullSource = CreateVariableInfluenceGlb(includeSecondSet: false);
        using var barrier = new Barrier(2);
        var importer = new GltfAssetImporter(
            [new ImportBarrierHandler(barrier)],
            new GltfSkinningOptions { MaximumInfluences = 4 });

        Task<ModelImportResult> reducedTask = Task.Factory.StartNew(
            () => importer.ImportModelWithDiagnosticsAsync("reduced.glb", reducedSource),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();
        Task<ModelImportResult> fullTask = Task.Factory.StartNew(
            () => importer.ImportModelWithDiagnosticsAsync("full.glb", fullSource),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();
        ModelImportResult[] results = await Task.WhenAll(reducedTask, fullTask);

        Assert.Equal(2, Assert.Single(results[0].SkinningDiagnostics).ReducedVertexCount);
        Assert.Empty(results[1].SkinningDiagnostics);
    }

    private sealed class ImportBarrierHandler(Barrier barrier) : IGltfExtensionHandler
    {
        public void OnDocumentParsed(
            System.Text.Json.JsonElement root,
            AibouModelPackage package,
            IDictionary<int, string> humanoidBoneMap)
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Concurrent imports did not reach the synchronization point.");
            }
        }
    }

    [Fact]
    public void AibouSkinning_EvaluatesExtendedInfluencesWithoutAllocations()
    {
        var mesh = new AibouMesh
        {
            Vertices =
            [
                new AibouVertex
                {
                    BoneIndex0 = 0,
                    BoneIndex1 = 1,
                    BoneIndex2 = 2,
                    BoneIndex3 = 3,
                    BoneWeights = new Vector4(0.2f)
                }
            ],
            SkinInfluenceRanges = [new AibouSkinInfluenceRange { Offset = 0, Count = 1 }],
            SkinInfluences = [new AibouSkinInfluence { BoneIndex = 4, Weight = 0.2f }]
        };
        Matrix4x4[] palette = Enumerable.Range(0, 5)
            .Select(i => Matrix4x4.CreateTranslation(i, 0f, 0f)).ToArray();
        _ = AibouSkinning.EvaluatePosition(mesh, 0, palette, palette, Vector3.Zero);
        long before = GC.GetAllocatedBytesForCurrentThread();
        float result = 0f;
        for (int i = 0; i < 10_000; i++)
        {
            result += AibouSkinning.EvaluatePosition(mesh, 0, palette, palette, Vector3.Zero).Current.X;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.True(result > 0f);
    }

    private static MemoryStream CreateVariableInfluenceGlb(bool includeSecondSet = true)
    {
        using var binary = new MemoryStream();
        using (var writer = new BinaryWriter(binary, Encoding.UTF8, leaveOpen: true))
        {
            foreach (Vector3 position in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY })
            {
                writer.Write(position.X);
                writer.Write(position.Y);
                writer.Write(position.Z);
            }
            writer.Write(new byte[] { 0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3 });
            WriteWeights(writer, [.125f, .125f, .125f, .125f, .25f, .25f, .25f, .25f, .2f, .2f, .2f, .2f]);
            writer.Write(new byte[] { 4, 5, 6, 7, 4, 5, 6, 7, 4, 5, 6, 7 });
            WriteWeights(writer, [.125f, .125f, .125f, .125f, 0, 0, 0, 0, .2f, 0, 0, 0]);
        }
        byte[] bin = binary.ToArray();
        int[] offsets = [0, 36, 48, 96, 108];
        int[] lengths = [36, 12, 48, 12, 48];
        var attributes = new JsonObject
        {
            ["POSITION"] = 0,
            ["JOINTS_0"] = 1,
            ["WEIGHTS_0"] = 2
        };
        if (includeSecondSet)
        {
            attributes["JOINTS_1"] = 3;
            attributes["WEIGHTS_1"] = 4;
        }

        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
            ["bufferViews"] = new JsonArray(Enumerable.Range(0, 5).Select(i => (JsonNode)new JsonObject
            {
                ["buffer"] = 0,
                ["byteOffset"] = offsets[i],
                ["byteLength"] = lengths[i]
            }).ToArray()),
            ["accessors"] = new JsonArray(
                new JsonObject { ["bufferView"] = 0, ["componentType"] = 5126, ["count"] = 3, ["type"] = "VEC3" },
                new JsonObject { ["bufferView"] = 1, ["componentType"] = 5121, ["count"] = 3, ["type"] = "VEC4" },
                new JsonObject { ["bufferView"] = 2, ["componentType"] = 5126, ["count"] = 3, ["type"] = "VEC4" },
                new JsonObject { ["bufferView"] = 3, ["componentType"] = 5121, ["count"] = 3, ["type"] = "VEC4" },
                new JsonObject { ["bufferView"] = 4, ["componentType"] = 5126, ["count"] = 3, ["type"] = "VEC4" }),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["name"] = "Variable",
                ["primitives"] = new JsonArray(new JsonObject
                {
                    ["attributes"] = attributes
                })
            })
        };
        byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
        int paddedLength = (json.Length + 3) & ~3;
        var glb = new MemoryStream();
        using (var writer = new BinaryWriter(glb, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x46546C67u);
            writer.Write(2u);
            writer.Write((uint)(12 + 8 + paddedLength + 8 + bin.Length));
            writer.Write((uint)paddedLength);
            writer.Write(0x4E4F534Au);
            writer.Write(json);
            for (int i = json.Length; i < paddedLength; i++)
            {
                writer.Write((byte)' ');
            }
            writer.Write((uint)bin.Length);
            writer.Write(0x004E4942u);
            writer.Write(bin);
        }
        glb.Position = 0;
        return glb;

        static void WriteWeights(BinaryWriter writer, float[] weights)
        {
            foreach (float weight in weights)
            {
                writer.Write(weight);
            }
        }
    }

    [Fact]
    public void ReadMesh_RejectsNegativeVertexCount()
    {
        using var malformed = new MemoryStream();
        using (var writer = new BinaryWriter(malformed, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x55424941u);
            writer.Write((ushort)1);
            writer.Write((byte)1);
            writer.Write(string.Empty);
            for (int i = 0; i < 6; i++)
            {
                writer.Write(0f);
            }

            writer.Write(-1);
        }

        malformed.Position = 0;
        Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMesh(malformed));
    }

    [Fact]
    public async Task ContentManager_InstancesSharedRigidPartsAtParentRelativePivots()
    {
        var mesh = new AibouMesh
        {
            Vertices = [new(), new() { Position = Vector3.UnitX }, new() { Position = Vector3.UnitY }],
            Indices = [0, 1, 2]
        };
        var scene = new GltfSceneBuilder();
        int parent = scene.AddNode("Root", localTransform: new(new(5, 6, 7), Quaternion.Identity, new(2, 3, 1)));
        scene.AddNode("Left", mesh, localTransform: new(-Vector3.UnitX, Quaternion.Identity, Vector3.One), parent: parent);
        scene.AddNode("Right", mesh, localTransform: new(Vector3.UnitX, Quaternion.Identity, Vector3.One), parent: parent);
        using var stream = new MemoryStream();
        scene.WriteGlb(stream);
        using var host = AibouHostBuilder.Create().AddContentSystem()
            .AddContentProvider(_ => new MemoryTestProvider(stream.ToArray())).Build();
        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var handle = await content.LoadModelAsync("mem://puppet.glb");
        Assert.True(content.TryGetModel(handle, out var model));
        Assert.Single(model!.Primitives);
        Assert.Equal(3, model.Nodes.Length);
        Assert.Equal(0, model.Nodes[2].ParentIndex);
        Assert.Equal(0, model.Nodes[1].FirstPrimitive);
        Assert.Equal(0, model.Nodes[2].FirstPrimitive);
        Assert.Equal(new Vector3(3, 6, 7), model.Bounds.Min);
        Assert.Equal(new Vector3(9, 9, 7), model.Bounds.Max);
    }

    [Fact]
    public void ProceduralScene_RejectsInvalidAndUnsupportedInputsBeforeWriting()
    {
        var scene = new GltfSceneBuilder();
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.AddNode("Loop", parent: 0));
        var mesh = new AibouMesh
        {
            Name = "Rim",
            Vertices = [new(), new() { Position = Vector3.UnitX }, new() { Position = Vector3.UnitY }],
            Indices = [0, 1, 3]
        };
        scene.AddNode("Rim", mesh);
        using var stream = new MemoryStream();
        Assert.Contains("Rim", Assert.Throws<InvalidDataException>(() => scene.WriteGlb(stream)).Message);
        mesh.Indices[2] = 2;
        mesh.Vertices[0].Position.X = float.NaN;
        Assert.Throws<InvalidDataException>(() => scene.WriteGltf(stream));
        mesh.Vertices[0].Position.X = 0;
        scene.AddNode("Ribbon", mesh, new AibouMaterial { ShaderTemplate = "Custom/Pattern" });
        Assert.Throws<NotSupportedException>(() => scene.WriteGlb(stream));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void RegisterMaterial_CachesFallbackParametersBeforeRendering()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var material = new AibouMaterial();
        material.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.2f, 0.4f, 0.6f, 1f));
        material.SetScalar(MaterialParameterNames.Metallic, 0.7f);
        var handle = content.RegisterMaterial(material);
        material.SetVector(MaterialParameterNames.BaseColor, Vector4.Zero);
        material.SetScalar(MaterialParameterNames.Metallic, 0f);

        Assert.True(content.TryGetMaterialFallback(handle, out var cached));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), cached.BaseColor);
        Assert.Equal(0.7f, cached.MaterialParams.Y);
    }

    [Fact]
    public void RetroTexturePolicy_QuantizesRegisteredTexturesAndStpAlpha()
    {
        using var host = AibouHostBuilder.Create()
            .AddContentSystem(options => options.RetroTexturePolicy = RetroTexturePolicy.Rgb555Stp1BitAlpha)
            .Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var handle = content.RegisterTexture(new AibouTexture
        {
            Width = 2,
            Height = 1,
            RgbaPixels = [128, 128, 128, 127, 128, 128, 128, 128]
        });
        Assert.True(content.TryGetTexture(handle, out var texture));
        Assert.Equal((byte)0, texture!.RgbaPixels[3]);
        Assert.Equal((byte)255, texture.RgbaPixels[7]);
        Assert.Contains(texture.RgbaPixels[0], Enumerable.Range(0, 32)
            .Select(code => (byte)((code * 255 + 15) / 31)));
    }

    [Fact]
    public async Task NonSeekableLoadsStopAtLimitAndCanRetry()
    {
        byte[] glb = SampleAssetGenerator.GeneratePbrGltf2Glb();
        var provider = new StreamingProvider(glb);
        using var host = AibouHostBuilder.Create().AddContentSystem(o => o.MaxAssetBytes = glb.Length)
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        await Assert.ThrowsAsync<InvalidDataException>(() => content.LoadModelAsync("mem://bounded.glb"));
        Assert.Equal(glb.Length + 1, provider.FirstReadBytes);
        Assert.True((await content.LoadModelAsync("mem://bounded.glb")).IsValid);
    }

    private sealed class StreamingProvider(byte[] bytes) : IContentProvider
    {
        private ForwardStream? _first;
        public long FirstReadBytes => _first!.BytesRead;
        public string Name => "stream";
        public bool CanHandle(string uri) => true;
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(_first is null ? _first = new ForwardStream([.. bytes, 1, 2, 3]) : new ForwardStream(bytes));

        private sealed class ForwardStream(byte[] data) : MemoryStream(data, writable: false)
        {
            public override bool CanSeek => false;
            public long BytesRead { get; private set; }
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = Read(buffer.Span);
                BytesRead += read;
                return ValueTask.FromResult(read);
            }
        }
    }

    [Fact]
    public async Task ContentManager_DistinguishesCaseSensitiveUrisInFlightAndInCache()
    {
        var provider = new MultiKindGatedProvider();
        using var host = AibouHostBuilder.Create().AddContentSystem()
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var upper = content.LoadTextureAsync("mem://Hero.bmp");
        var lower = content.LoadTextureAsync("mem://hero.bmp");
        provider.Release.TrySetResult();
        Assert.NotEqual(await upper, await lower);
        Assert.Equal(await upper, await content.LoadTextureAsync("mem://Hero.bmp"));
        Assert.Equal(await lower, await content.LoadTextureAsync("mem://hero.bmp"));
        Assert.Equal(2, provider.Reads);
    }

    [Fact]
    public async Task ContentManager_SingleFlightsConcurrentModelLoads()
    {
        byte[] source = SampleAssetGenerator.GeneratePbrGltf2Glb();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new MemoryTestProvider(source, release.Task);
        using var host = AibouHostBuilder.Create().AddContentSystem()
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();

        Task<AssetHandle<AibouModel>>[] loads = Enumerable.Range(0, 100)
            .Select(_ => content.LoadModelAsync("mem://shared.glb")).ToArray();
        release.SetResult();
        AssetHandle<AibouModel>[] handles = await Task.WhenAll(loads);

        Assert.All(handles, handle => Assert.Equal(handles[0], handle));
        Assert.Equal(1, provider.Reads);
        Assert.Equal(100, content.LoadRequestCount);
        Assert.Equal(99, content.SharedLoadCount);
    }

    [Fact]
    public async Task ContentManager_SingleFlightsOneHundredRequestsPerAssetKind()
    {
        var provider = new MultiKindGatedProvider();
        using var host = AibouHostBuilder.Create().AddContentSystem()
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();

        Task<AssetHandle<AibouModel>>[] models = Enumerable.Range(0, 100)
            .Select(_ => content.LoadModelAsync("mem://shared.glb")).ToArray();
        Task<AssetHandle<AibouMaterial>>[] materials = Enumerable.Range(0, 100)
            .Select(_ => content.LoadMaterialAsync("mem://shared.mat.json")).ToArray();
        Task<AssetHandle<AibouTexture>>[] textures = Enumerable.Range(0, 100)
            .Select(_ => content.LoadTextureAsync("mem://shared.bmp")).ToArray();
        provider.Release.TrySetResult();

        AssetHandle<AibouModel>[] modelHandles = await Task.WhenAll(models);
        AssetHandle<AibouMaterial>[] materialHandles = await Task.WhenAll(materials);
        AssetHandle<AibouTexture>[] textureHandles = await Task.WhenAll(textures);
        Assert.All(modelHandles, handle => Assert.Equal(modelHandles[0], handle));
        Assert.All(materialHandles, handle => Assert.Equal(materialHandles[0], handle));
        Assert.All(textureHandles, handle => Assert.Equal(textureHandles[0], handle));
        Assert.Equal(3, provider.Reads);
        Assert.Equal(300, content.LoadRequestCount);
        Assert.Equal(297, content.SharedLoadCount);
    }

    [Fact]
    public async Task ContentManager_CancelledWaiterDoesNotPoisonSharedLoad()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new MemoryTestProvider(ready: release.Task);
        using var host = AibouHostBuilder.Create().AddContentSystem()
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();
        using var cancellation = new CancellationTokenSource();
        var cancelled = content.LoadModelAsync("mem://cancelled.glb", cancellation.Token);
        var survivor = content.LoadModelAsync("mem://cancelled.glb");
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        release.SetResult();
        AssetHandle<AibouModel> handle = await survivor;

        Assert.Equal(1, provider.Reads);
        Assert.True(handle.IsValid);
        Assert.True(content.CancelledLoadWaiterCount >= 1);
    }

    [Fact]
    public async Task ContentLoadPipeline_PrioritizesWorkBoundsQueueAndPublishesDiagnostics()
    {
        var provider = new GatedMemoryProvider();
        using var host = AibouHostBuilder.Create()
            .AddContentSystem(options =>
            {
                options.MaxConcurrentLoads = 1;
                options.MaxQueuedLoads = 2;
            })
            .AddContentProvider(_ => provider).Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();
        long loadMeasurements = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == ContentDiagnostics.InstrumentationName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.content.load.requests")
            {
                Interlocked.Add(ref loadMeasurements, measurement);
            }
        });
        meterListener.Start();

        int activities = 0;
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ContentDiagnostics.InstrumentationName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = _ => Interlocked.Increment(ref activities)
        };
        ActivitySource.AddActivityListener(activityListener);

        Task<AssetHandle<AibouModel>> active = content.LoadModelAsync("mem://active.glb");
        await provider.FirstOpened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<AssetHandle<AibouModel>> background = content.LoadModelAsync("mem://background.glb", ContentLoadPriority.Background);
        Task<AssetHandle<AibouModel>> critical = content.LoadModelAsync("mem://critical.glb", ContentLoadPriority.Critical);
        Assert.Equal(2, content.LoadQueueDepth);
        await Assert.ThrowsAsync<InvalidOperationException>(() => content.LoadModelAsync("mem://saturated.glb"));
        Assert.Equal(1, content.LoadQueueSaturationCount);

        provider.Release.TrySetResult();
        await Task.WhenAll(active, background, critical);
        Assert.Equal(
            ["mem://active.glb", "mem://critical.glb", "mem://background.glb"],
            provider.Opened.ToArray());
        Assert.True(content.PendingUploadCount > 0);
        Assert.True(content.PendingUploadBytes > 0);
        while (content.TryDequeueUpload(out _))
        { }
        Assert.Equal(0, content.PendingUploadBytes);

        AssetHandle<AibouModel> retried = await content.LoadModelAsync("mem://saturated.glb");
        Assert.True(retried.IsValid);
        await content.LoadModelAsync("mem://active.glb");
        Assert.Equal(1, content.CacheHitCount);
        Assert.Equal(6, content.LoadRequestCount);
        Assert.True(Interlocked.Read(ref loadMeasurements) >= 6);
        Assert.True(activities >= 4);
        Assert.Equal(2, content.LoadQueueWaitCount);
        Assert.True(content.TotalLoadQueueWait > TimeSpan.Zero);
    }

    [Fact]
    public async Task ContentManager_DisposeCancelsActiveAndQueuedLoads()
    {
        var provider = new GatedMemoryProvider();
        var budgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        var content = new ContentManager(
            new ContentSystemOptions { MaxConcurrentLoads = 1, MaxQueuedLoads = 1 },
            budgets);
        content.RegisterProvider(provider);
        content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
        content.RegisterTexture(new AibouTexture { Width = 1, Height = 1, RgbaPixels = [1, 1, 1, 255] });
        Assert.True(budgets.GetStats(Aibou.Core.Memory.MemoryDomain.AssetCache).CurrentBytes > 0);

        Task<AssetHandle<AibouModel>> active = content.LoadModelAsync("mem://active.glb");
        await provider.FirstOpened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<AssetHandle<AibouModel>> queued = content.LoadModelAsync("mem://queued.glb");
        Assert.Equal(1, content.LoadQueueDepth);

        content.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Equal(0, content.LoadQueueDepth);
        Assert.Equal(0, content.LoadedModelCount);
        Assert.Equal(0, budgets.GetStats(Aibou.Core.Memory.MemoryDomain.AssetCache).CurrentBytes);
    }

    [Fact]
    public void ContentManager_BoundsUploadQueueAndReportsOverflow()
    {
        using var host = AibouHostBuilder.Create()
            .AddContentSystem(options => options.UploadQueueCapacity = 1).Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();
        content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
        content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });

        Assert.Equal(2, content.PendingUploadCount);
        Assert.Equal(1, content.DroppedUploadCount);
        Assert.True(content.TryDequeueUpload(out var first));
        Assert.True(content.TryDequeueUpload(out var second));
        Assert.NotEqual(first.AssetId, second.AssetId);
        Assert.True(content.ReportGpuResidency(first, 4096, isResident: true));
        Assert.Equal(4096, content.GpuResidentBytes);
        Assert.False(content.ReportGpuResidency(first with { Version = first.Version + 1 }, 4096, isResident: true));
        Assert.True(content.ReportGpuResidency(first, 0, isResident: false));
        Assert.Equal(0, content.GpuResidentBytes);
        Assert.Equal(0, content.PendingUploadCount);
        Assert.Equal(1, content.RecoveredUploadCount);
    }

    [Fact]
    public async Task ContentCacheBudgetPolicies_ObserveWarnEvictAndRejectAsConfigured()
    {
        var mesh = new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] };
        var defaultOptions = new ContentSystemOptions { CacheBudgetBytes = 1 };
        Assert.Equal(ContentCacheBudgetPolicy.Observe, defaultOptions.CacheBudgetPolicy);
        using (var observed = new ContentManager(defaultOptions, new Aibou.Core.Memory.MemoryBudgetTracker()))
        {
            observed.RegisterMesh(mesh);
            Assert.True(observed.CpuResidentBytes > 1);
            Assert.Equal(0, observed.CacheBudgetWarningCount);
            Assert.Equal(0, observed.CacheBudgetRejectionCount);
        }

        using (var warned = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = 1, CacheBudgetPolicy = ContentCacheBudgetPolicy.Warn },
            new Aibou.Core.Memory.MemoryBudgetTracker()))
        {
            warned.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
            Assert.Equal(1, warned.CacheBudgetWarningCount);
            Assert.True(warned.CpuResidentBytes > 1);
        }

        using (var evicted = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = 1, CacheBudgetPolicy = ContentCacheBudgetPolicy.Evict },
            new Aibou.Core.Memory.MemoryBudgetTracker()))
        {
            var first = evicted.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
            var second = evicted.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
            Assert.False(evicted.TryGetMesh(first, out _));
            Assert.True(evicted.TryGetMesh(second, out _));
            Assert.True(evicted.EvictedAssetCount >= 1);
        }

        var rejectBudgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        using (var rejected = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = 1, CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject },
            rejectBudgets))
        {
            Assert.Throws<InvalidOperationException>(() =>
                rejected.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] }));
            Assert.Equal(0, rejected.CpuResidentBytes);
            Assert.Equal(0, rejected.PendingUploadCount);
            Assert.Equal(1, rejected.CacheBudgetRejectionCount);
        }

        var reservedBudgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        using (var accepted = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = 4096, CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject },
            reservedBudgets))
        {
            accepted.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
            Assert.True(accepted.CpuResidentBytes > 0);
        }
        Assert.Equal(0, reservedBudgets.GetStats(Aibou.Core.Memory.MemoryDomain.AssetCache).CurrentBytes);

        using var rejectedPackage = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = 1, CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject },
            new Aibou.Core.Memory.MemoryBudgetTracker());
        rejectedPackage.RegisterProvider(new MemoryTestProvider());
        await Assert.ThrowsAsync<InvalidOperationException>(() => rejectedPackage.LoadModelAsync("mem://reject.glb"));
        Assert.Equal(0, rejectedPackage.LoadedModelCount);
        Assert.Equal(0, rejectedPackage.PendingUploadCount);
        Assert.Equal(0, rejectedPackage.CpuResidentBytes);
    }

    [Fact]
    public void ContentCache_HardLimitOverridesObserveAndRejectsWithoutAccountingLeak()
    {
        var budgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        using var content = new ContentManager(
            new ContentSystemOptions { CacheBudgetBytes = long.MaxValue, CacheHardLimitBytes = 1 },
            budgets);

        Assert.Throws<InvalidOperationException>(() =>
            content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] }));

        Assert.Equal(0, content.CpuResidentBytes);
        Assert.Equal(1, content.CacheBudgetRejectionCount);
        Assert.Equal(0, content.PendingUploadCount);
    }

    [Fact]
    public void ContentCache_EvictsToHardLimitAndReportsTheEffectiveRejectingLimit()
    {
        var budgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        using (var evicted = new ContentManager(
            new ContentSystemOptions
            {
                CacheBudgetBytes = 4096,
                CacheHardLimitBytes = 512,
                CacheBudgetPolicy = ContentCacheBudgetPolicy.Evict
            },
            budgets))
        {
            AssetHandle<AibouMesh>[] handles = Enumerable.Range(0, 4)
                .Select(_ => evicted.RegisterMesh(new AibouMesh
                {
                    Vertices = [new(), new(), new()],
                    Indices = [0, 1, 2]
                }))
                .ToArray();

            Assert.False(evicted.TryGetMesh(handles[0], out _));
            Assert.True(evicted.TryGetMesh(handles[^1], out _));
            Assert.True(evicted.EvictedAssetCount >= 1);
            Assert.InRange(evicted.CpuResidentBytes, 0, 512);
        }

        using var rejected = new ContentManager(
            new ContentSystemOptions
            {
                CacheBudgetBytes = 4096,
                CacheHardLimitBytes = 512,
                CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject
            },
            new Aibou.Core.Memory.MemoryBudgetTracker());
        var error = Assert.Throws<InvalidOperationException>(() =>
            rejected.RegisterMesh(new AibouMesh
            {
                Vertices = Enumerable.Repeat(new AibouVertex(), 32).ToArray(),
                Indices = []
            }));

        Assert.Contains("budget 512 bytes", error.Message);
        Assert.Equal(0, rejected.CpuResidentBytes);
    }

    [Fact]
    public void ContentCache_RejectPolicyEnforcesAdvisoryEvenWhenHardLimitIsHigher()
    {
        using var content = new ContentManager(
            new ContentSystemOptions
            {
                CacheBudgetBytes = 1,
                CacheHardLimitBytes = 4096,
                CacheBudgetPolicy = ContentCacheBudgetPolicy.Reject
            },
            new Aibou.Core.Memory.MemoryBudgetTracker());

        Assert.Throws<InvalidOperationException>(() =>
            content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] }));
        Assert.Equal(0, content.CpuResidentBytes);
    }

    [Fact]
    public void ContentOptions_DoNotReplaceExplicitHostBudgetOverrides()
    {
        var budgets = new Aibou.Core.Memory.MemoryBudgetTracker();
        budgets.SetPolicy(Aibou.Core.Memory.MemoryDomain.AssetCache, new Aibou.Core.Memory.MemoryBudgetPolicy(2048, 512));
        using var content = new ContentManager(new ContentSystemOptions(), budgets);

        var policy = budgets.GetPolicy(Aibou.Core.Memory.MemoryDomain.AssetCache);
        Assert.Equal(2048, policy.AdvisoryBytes);
        Assert.Equal(512, policy.HardLimitBytes);
    }

    [Fact]
    public void ContentOptions_RejectNegativeHardCacheBudget()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ContentManager(
                new ContentSystemOptions { CacheHardLimitBytes = -1 },
                new Aibou.Core.Memory.MemoryBudgetTracker()));
    }

    [Fact]
    public void ContentManager_EvictionRemovesStaleUploadTicketsBeforeReusingCapacity()
    {
        using var content = new ContentManager(
            new ContentSystemOptions { UploadQueueCapacity = 1 },
            new Aibou.Core.Memory.MemoryBudgetTracker());
        var evicted = content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
        Assert.Equal(1, content.PendingUploadCount);
        Assert.True(content.EvictUnused(1) >= 1);

        var live = content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
        Assert.Equal(0, content.DroppedUploadCount);
        Assert.Equal(1, content.PendingUploadCount);
        Assert.True(content.TryDequeueUpload(out var ticket));
        Assert.Equal(live.Id, ticket.AssetId);
        Assert.NotEqual(evicted.Id, ticket.AssetId);
    }

    [Fact]
    public void ContentResidency_ExplicitReferencesProtectEachAssetKindUntilReleased()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();
        var mesh = content.RegisterMesh(new AibouMesh { Vertices = [new(), new(), new()], Indices = [0, 1, 2] });
        var material = content.RegisterMaterial(new AibouMaterial());
        var texture = content.RegisterTexture(new AibouTexture { Width = 1, Height = 1, RgbaPixels = [1, 2, 3, 4] });
        var skeleton = content.RegisterSkeleton(new AibouSkeleton());
        var animation = content.RegisterAnimationClip(new AibouAnimationClip());

        Assert.True(content.Retain(mesh));
        Assert.True(content.Retain(material));
        Assert.True(content.Retain(texture));
        Assert.True(content.Retain(skeleton));
        Assert.True(content.Retain(animation));
        Assert.Equal(0, content.EvictUnused(long.MaxValue));
        Assert.True(content.TryGetMesh(mesh, out _));
        Assert.True(content.TryGetMaterial(material, out _));
        Assert.True(content.TryGetTexture(texture, out _));
        Assert.True(content.TryGetSkeleton(skeleton, out _));
        Assert.True(content.TryGetAnimationClip(animation, out _));

        Assert.True(content.Release(mesh));
        Assert.True(content.Release(material));
        Assert.True(content.Release(texture));
        Assert.True(content.Release(skeleton));
        Assert.True(content.Release(animation));
        Assert.True(content.EvictUnused(long.MaxValue) >= 5);
        Assert.False(content.TryGetMesh(mesh, out _));
        Assert.False(content.TryGetMaterial(material, out _));
        Assert.False(content.TryGetTexture(texture, out _));
        Assert.False(content.TryGetSkeleton(skeleton, out _));
        Assert.False(content.TryGetAnimationClip(animation, out _));
        Assert.False(content.Release(mesh));
    }

    [Fact]
    public void ContentResidency_PinnedMaterialKeepsItsTextureRegardlessOfHotReloadSupport()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().Build();
        host.Start();
        var content = (ContentManager)host.Services.GetRequiredService<IContentManager>();
        var texture = content.RegisterTexture(new AibouTexture { Width = 1, Height = 1, RgbaPixels = [4, 3, 2, 1] });
        var materialAsset = new AibouMaterial();
        materialAsset.SetTexture("albedo", texture);
        var material = content.RegisterMaterial(materialAsset);

        Assert.True(content.Retain(material));
        content.EvictUnused(long.MaxValue);
        Assert.True(content.TryGetTexture(texture, out _));
        Assert.True(content.TryGetMaterial(material, out _));

        Assert.True(content.Release(material));
        content.EvictUnused(long.MaxValue);
        content.EvictUnused(long.MaxValue);
        Assert.False(content.TryGetMaterial(material, out _));
        Assert.False(content.TryGetTexture(texture, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateParentFromSecondSkin_SortsBeforeHeadAndRemapsMeshAndAnimation(bool unweightedNeck)
    {
        byte[] source = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
        int jsonLength = BitConverter.ToInt32(source, 12);
        JsonNode root = JsonNode.Parse(source.AsSpan(20, jsonLength))!;
        root["skins"] = new JsonArray(
            new JsonObject { ["joints"] = JsonNode.Parse("[2]") },
            new JsonObject { ["joints"] = JsonNode.Parse("[1,2]") });
        root["nodes"]![4]!["skin"] = 1;
        if (unweightedNeck)
        {
            var nodes = root["nodes"]!.AsArray();
            nodes[1]!["children"] = new JsonArray(nodes.Count);
            nodes.Add(JsonNode.Parse("""{"name":"Neck","translation":[0,0.2,0],"children":[2]}"""));
        }
        root["animations"]![0]!["channels"]![0]!["target"]!["node"] = 2;
        int binOffset = 20 + jsonLength;
        int binLength = BitConverter.ToInt32(source, binOffset);
        byte[] bin = source.AsSpan(binOffset + 8, binLength).ToArray();
        int jointsOffset = (int)root["bufferViews"]![4]!["byteOffset"]!;
        int vertexCount = (int)root["accessors"]![0]!["count"]!;
        for (int i = 0; i < vertexCount * 4; i++)
        {
            BitConverter.GetBytes((ushort)1).CopyTo(bin, jointsOffset + i * 2);
        }

        using var buffer = VrmBuffer(root, bin);
        var pkg = await new VrmAssetImporter().ImportModelAsync("late-parent.vrm", buffer);
        Assert.NotNull(pkg.Skeleton);
        int head = pkg.Skeleton.HeadBoneIndex;
        // The unweighted humanoid hips are also part of the resolved avatar skeleton.
        Assert.Equal("hips", pkg.Skeleton.Joints[0].HumanoidBoneName);
        Assert.Equal("Spine", pkg.Skeleton.Joints[1].Name);
        Assert.Equal(unweightedNeck ? 3 : 2, head);
        Assert.Equal(head - 1, pkg.Skeleton.Joints[head].ParentIndex);
        if (unweightedNeck)
        {
            var neck = pkg.Skeleton.Joints[2];
            Assert.Equal("Neck", neck.Name);
            Assert.Equal(1, neck.ParentIndex);
            Assert.Equal(.2f, neck.RestLocalTransform.Position.Y);
        }
        for (int i = 0; i < pkg.Skeleton.Joints.Length; i++)
        {
            Assert.True(pkg.Skeleton.Joints[i].ParentIndex < i);
        }

        Assert.Equal(head, pkg.Meshes[0].HeadBoneIndex);
        Assert.All(pkg.Meshes[0].Vertices, vertex => Assert.Equal((uint)head, vertex.BoneIndex0));
        Assert.Contains(pkg.Animations[0].JointChannels,
            channel => channel.JointIndex == head && channel.Rotations is not null);
    }

    [Fact]
    public async Task GltfAndVrmImporters_ProduceDecoupledRuntimeAssetsAndCookRoundTrip()
    {
        var gltfImporter = new GltfAssetImporter();
        var vrmImporter = new VrmAssetImporter();

        Assert.True(gltfImporter.CanImport("test.glb"));
        Assert.False(gltfImporter.CanImport("avatar.vrm"));
        Assert.False(gltfImporter.CanImport("scene.gltf"));
        Assert.True(vrmImporter.CanImport("avatar.vrm"));
        Assert.False(vrmImporter.CanImport("test.glb"));

        using var pbrStream = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pbrPkg = await gltfImporter.ImportModelAsync("test.glb", pbrStream);
        Assert.Single(pbrPkg.Meshes);
        Assert.Equal(4, pbrPkg.Meshes[0].Lods.Length);
        Assert.NotEmpty(pbrPkg.Meshes[0].Lods[0].Meshlets);
        Assert.Equal(MaterialShadingModel.PbrMetallicRoughness, pbrPkg.Materials[0].ShadingModel);
        Assert.Equal(0.28f, pbrPkg.Materials[0].GetScalar(MaterialParameterNames.Roughness));
        Assert.Equal(new Vector4(0.92f, 0.74f, 0.36f, 1f),
            pbrPkg.Materials[0].GetVector(MaterialParameterNames.BaseColor));

        // .aiboubin binary codec round-trip + bad magic rejection
        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteMesh(cooked, pbrPkg.Meshes[0]);
        Assert.Equal((ushort)2, BitConverter.ToUInt16(cooked.ToArray(), 4));
        cooked.Position = 0;
        AibouMesh decoded = AibouBinaryCodec.ReadMesh(cooked);
        Assert.Equal(pbrPkg.Meshes[0].Vertices.Length, decoded.Vertices.Length);
        Assert.Equal(pbrPkg.Meshes[0].Lods.Length, decoded.Lods.Length);
        byte[] legacyBytes = cooked.ToArray()[..^12];
        BitConverter.GetBytes((ushort)1).CopyTo(legacyBytes, 4);
        using var legacyCooked = new MemoryStream(legacyBytes);
        AibouMesh legacyDecoded = AibouBinaryCodec.ReadMesh(legacyCooked);
        Assert.Empty(legacyDecoded.SkinInfluenceRanges);
        Assert.Empty(legacyDecoded.SkinInfluences);

        using var badStream = new MemoryStream([0, 1, 2, 3, 4, 5, 6, 7]);
        Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMesh(badStream));

        using var vrmStream = new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
        var vrmPkg = await vrmImporter.ImportModelAsync("avatar.vrm", vrmStream);
        Assert.Equal(MaterialShadingModel.MToon, vrmPkg.Materials[0].ShadingModel);
        Assert.True(vrmPkg.Materials[0].Vectors.ContainsKey(MaterialParameterNames.ShadeColor));
        Assert.Equal(new Vector4(0, 0, 0, 1), vrmPkg.Materials[0].GetVector(MaterialParameterNames.OutlineColor));
        Assert.NotNull(vrmPkg.Skeleton);
        Assert.Equal(4, vrmPkg.Skeleton!.Joints.Length);
        Assert.Contains(vrmPkg.Avatar.Expressions, e => e.Name == "happy" && e.IsPreset);
        Assert.Single(vrmPkg.Animations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AvatarBindings_ResolvePrimitivesAndUnweightedNodesAndSurviveCooking(bool legacy)
    {
        byte[] source = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
        int jsonLength = BitConverter.ToInt32(source, 12);
        var root = JsonNode.Parse(source.AsSpan(20, jsonLength))!;
        var nodes = root["nodes"]!.AsArray();
        var extensions = root["extensions"]!.AsObject();
        var meshes = root["meshes"]!.AsArray();
        meshes.Add(meshes[0]!.DeepClone());
        var primitives = meshes[1]!["primitives"]!.AsArray();
        primitives.Add(primitives[0]!.DeepClone());
        nodes.Add(JsonNode.Parse("""{"mesh":1,"skin":0}"""));
        nodes.Add(JsonNode.Parse("""{"name":"Fringe","translation":[0,0.1,0]}"""));
        nodes[2]!["children"] = JsonNode.Parse("[6]");
        if (legacy)
        {
            extensions.Remove("VRMC_vrm");
            root["materials"]![0]!.AsObject().Remove("extensions");
            extensions["VRM"] = JsonNode.Parse("""
                {
                  "meta":{"title":"Demo","author":"A","allowedUserName":"OnlyAuthor"},
                  "materialProperties":[{"name":"Face","shader":"VRM/MToon","vectorProperties":{"_ShadeColor":[1,0,0,1]},
                    "floatProperties":{"_RimLift":0.3,"_SrcBlend":5,"_DstBlend":10}}],
                  "blendShapeMaster":{"blendShapeGroups":[{"presetName":"joy","isBinary":true,
                    "binds":[{"mesh":1,"index":2,"weight":25},{"mesh":0,"index":0,"weight":50}],
                    "materialValues":[{"materialName":"Face","propertyName":"_Color","targetValue":[0,1,0,1]}]}]},
                  "firstPerson":{"firstPersonBone":2,"lookAtTypeName":"BlendShape","lookAtVerticalUp":{"xRange":60,"yRange":0.8},
                    "meshAnnotations":[{"mesh":1,"firstPersonFlag":"ThirdPersonOnly"}]},
                  "secondaryAnimation":{"colliderGroups":[{"node":2,"colliders":[{"offset":{"x":1},"radius":0.1}]}],
                    "boneGroups":[{"bones":[6],"center":2,"stiffiness":0.4,"colliderGroups":[0]}]}
                }
                """);
        }
        else
        {
            var vrm = extensions["VRMC_vrm"]!;
            vrm["meta"] = JsonNode.Parse("""{"name":"Demo","authors":["A"],"allowRedistribution":false}""");
            vrm["expressions"]!["custom"] = JsonNode.Parse("""
                {"Happy":{},"Grin":{"isBinary":true,"overrideBlink":"block","overrideMouth":"blend",
                  "morphTargetBinds":[{"node":5,"index":2,"weight":0.25},{"node":4,"index":0,"weight":0.5}],
                  "materialColorBinds":[{"material":0,"type":"color","targetValue":[0,1,0,1]}],
                  "textureTransformBinds":[{"material":0,"offset":[0,0.5]}]}}
                """);
            vrm["firstPerson"] = JsonNode.Parse("""{"meshAnnotations":[{"node":5,"type":"thirdPersonOnly"}]}""");
            vrm["lookAt"] = JsonNode.Parse("""{"type":"expression","rangeMapVerticalUp":{"inputMaxValue":60,"outputScale":0.8}}""");
            extensions["VRMC_springBone"] = JsonNode.Parse("""
                {"colliders":[{"node":2,"shape":{"capsule":{"offset":[1,0,0],"tail":[0,1,0],"radius":0.1}}}],
                 "colliderGroups":[{"colliders":[0]}],
                 "springs":[{"center":2,"joints":[{"node":2,"stiffness":0.4},{"node":6}],"colliderGroups":[0]}]}
                """);
            nodes[3]!["extensions"] = JsonNode.Parse("""
                {"VRMC_node_constraint":{"constraint":{"aim":{"source":6,"aimAxis":"NegativeZ","weight":0.7}}}}
                """);
        }
        using var input = VrmBuffer(root, source[(28 + jsonLength)..]);
        var package = await new VrmAssetImporter().ImportModelAsync("demo.vrm", input);
        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteModelPackage(cooked, package);
        cooked.Position = 0;
        var model = AibouBinaryCodec.ReadModelPackage(cooked);
        var avatar = model.Avatar;
        Assert.Equal("Demo", avatar.Metadata.Name);
        Assert.Equal("A", Assert.Single(avatar.Metadata.Authors));
        var expression = Assert.Single(avatar.Expressions, e => e.Name == (legacy ? "happy" : "Grin"));
        Assert.Equal(legacy, expression.IsPreset);
        Assert.True(expression.IsBinary);
        Assert.Equal(new AvatarMorphBind[] { new(1, 2, 0.25f), new(2, 2, 0.25f), new(0, 0, 0.5f) }, expression.MorphBinds);
        Assert.Equal(new AvatarMaterialBind(0, MaterialParameterNames.BaseColor, new(0, 1, 0, 1)), Assert.Single(expression.MaterialBinds));
        Assert.Equal(2, avatar.FirstPerson!.Annotations.Length);
        Assert.Equal(new AvatarMeshAnnotation(2, AvatarVisibility.ThirdPersonOnly), avatar.FirstPerson.Annotations[1]);
        Assert.True(avatar.LookAt!.UseExpressions);
        Assert.Equal(new AvatarRangeMap(60, 0.8f), avatar.LookAt.VerticalUp);
        var spring = Assert.Single(avatar.Springs);
        Assert.Equal(0.4f, spring.Joints[0].Stiffness);
        Assert.Equal(2, spring.CenterJointIndex);
        Assert.Equal(0, Assert.Single(spring.ColliderIndices));
        Assert.Equal("Fringe", model.Skeleton!.Joints[spring.Joints[legacy ? 0 : 1].JointIndex].Name);
        var collider = Assert.Single(avatar.Colliders);
        if (legacy)
        {
            Assert.Equal("OnlyAuthor", avatar.Metadata.Permissions["allowedUserName"]);
            Assert.Equal(-Vector3.UnitX, collider.Offset);
            Assert.Equal(collider.Offset, collider.Tail);
            Assert.Equal(MaterialShadingModel.MToon, model.Materials[0].ShadingModel);
            Assert.Equal(0.3f, model.Materials[0].GetScalar("parametricRimLiftFactor"));
            Assert.DoesNotContain("_SrcBlend", model.Materials[0].Scalars.Keys);
            Assert.Equal(new Vector4(1, 0, 0, 1), model.Materials[0].GetVector(MaterialParameterNames.ShadeColor));
        }
        else
        {
            Assert.Equal("false", avatar.Metadata.Permissions["allowRedistribution"]);
            Assert.Contains(avatar.Expressions, e => e.IsPreset && e.Name == "happy");
            Assert.Contains(avatar.Expressions, e => !e.IsPreset && e.Name == "Happy#2");
            Assert.Equal(AvatarOverride.Block, expression.OverrideBlink);
            Assert.Equal(AvatarOverride.Blend, expression.OverrideMouth);
            Assert.Equal(new AvatarTextureBind(0, Vector2.One, new(0, 0.5f)), Assert.Single(expression.TextureBinds));
            Assert.Equal(Vector3.UnitY, collider.Tail);
            Assert.Equal(new AvatarConstraint(3, 4, AvatarConstraintKind.Aim, -Vector3.UnitZ, 0.7f), Assert.Single(avatar.Constraints));
        }
    }

    private static MemoryStream VrmBuffer(JsonNode root, byte[] bin)
    {
        byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
        int paddedLength = (json.Length + 3) & ~3;
        var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x46546C67u);
        writer.Write(2u);
        writer.Write((uint)(12 + 8 + paddedLength + 8 + bin.Length));
        writer.Write((uint)paddedLength);
        writer.Write(0x4E4F534Au);
        writer.Write(json);
        for (int i = json.Length; i < paddedLength; i++)
        {
            writer.Write((byte)' ');
        }
        writer.Write((uint)bin.Length);
        writer.Write(0x004E4942u);
        writer.Write(bin);
        buffer.Position = 0;
        return buffer;
    }

    [Fact]
    public async Task CookedAvatarReload_CommitsSkeletonAndClipsWithAvatar()
    {
        const string uri = "mem://actor.aiboubin";
        using var initial = new MemoryStream();
        using var source = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        AibouBinaryCodec.WriteModelPackage(initial, await new GltfAssetImporter().ImportModelAsync("actor.glb", source));
        using var content = new ContentManager(new ContentSystemOptions(), new Aibou.Core.Memory.MemoryBudgetTracker());
        content.RegisterProvider(new MemoryTestProvider(initial.ToArray()));
        var handle = await content.LoadModelAsync(uri);
        Assert.True(content.TryGetModel(handle, out var original));
        Assert.Empty(original!.Avatar.Expressions);
        Assert.False(original.Skeleton.IsValid);

        using var replacement = new MemoryStream();
        using var vrm = new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
        AibouBinaryCodec.WriteModelPackage(replacement, await new VrmAssetImporter().ImportModelAsync("actor.vrm", vrm));
        Assert.True(await content.ReloadFromBytesAsync(uri, replacement.ToArray()));
        Assert.Equal(1, content.CommitReloads());
        Assert.True(content.TryGetModel(handle, out var reloaded));
        Assert.Equal("VRM1", reloaded!.Avatar.Metadata.Format);
        Assert.True(content.TryGetSkeleton(reloaded.Skeleton, out var skeleton));
        Assert.Equal("head", skeleton!.Joints[skeleton.HeadBoneIndex].HumanoidBoneName);
        Assert.True(content.TryGetAnimationClip(Assert.Single(reloaded.Animations), out var clip));
        Assert.Equal("WaveAndSmile", clip!.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VrmFacingAndHeadJoint_AreNormalizedAndResolvedPerMeshSkin(bool vrmZero)
    {
        byte[] source = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
        int jsonLength = BitConverter.ToInt32(source, 12);
        JsonNode root = JsonNode.Parse(source.AsSpan(20, jsonLength))!;
        JsonArray meshes = (JsonArray)root["meshes"]!;
        meshes.Add(meshes[0]!.DeepClone());
        root["nodes"]![2]!["translation"] = JsonNode.Parse("[0.2,0.35,-0.4]");
        root["nodes"]![2]!["rotation"] = JsonNode.Parse("[0.1,0.2,0.3,0.9]");
        meshes[0]!["primitives"]![0]!["targets"]![0]!["NORMAL"] = 7;
        meshes[1]!["primitives"]![0]!["targets"]![0]!["NORMAL"] = 7;
        JsonArray skins = (JsonArray)root["skins"]!;
        JsonNode secondSkin = skins[0]!.DeepClone();
        secondSkin["joints"] = JsonNode.Parse("[0,2,1,3,5]");
        skins.Add(secondSkin);
        ((JsonArray)root["nodes"]!).Add((JsonNode)new JsonObject { ["name"] = "ExtraFaceBone" });
        ((JsonArray)root["nodes"]!).Add((JsonNode)new JsonObject { ["mesh"] = 1, ["skin"] = 1 });
        if (vrmZero)
        {
            ((JsonObject)root["extensions"]!).Remove("VRMC_vrm");
            root["extensions"]!["VRM"] = new JsonObject
            {
                ["humanoid"] = new JsonObject
                {
                    ["humanBones"] = new JsonArray(new JsonObject { ["bone"] = "head", ["node"] = 2 })
                }
            };
        }
        int oldBinPosition = 20 + jsonLength;
        int binLength = BitConverter.ToInt32(source, oldBinPosition);
        byte[] bin = source.AsSpan(oldBinPosition + 8, binLength).ToArray();
        int ibmOffset = (int)root["bufferViews"]![6]!["byteOffset"]!;
        BitConverter.GetBytes(0.3f).CopyTo(bin, ibmOffset + 2 * 64 + 12 * 4);
        BitConverter.GetBytes(-0.7f).CopyTo(bin, ibmOffset + 2 * 64 + 14 * 4);
        int morphOffset = (int)root["bufferViews"]![7]!["byteOffset"]!;
        BitConverter.GetBytes(0.06f).CopyTo(bin, morphOffset);
        int vertexCount = (int)root["accessors"]![0]!["count"]!;
        int jointsOffset = bin.Length;
        byte[] remappedJoints = bin.AsSpan((int)root["bufferViews"]![4]!["byteOffset"]!,
            (int)root["bufferViews"]![4]!["byteLength"]!).ToArray();
        for (int i = 0; i < vertexCount * 4; i++)
        {
            ushort joint = BitConverter.ToUInt16(remappedJoints, i * 2);
            if (joint == 1 || joint == 2)
            {
                BitConverter.GetBytes((ushort)(3 - joint)).CopyTo(remappedJoints, i * 2);
            }
        }
        BitConverter.GetBytes((ushort)4).CopyTo(remappedJoints, (vertexCount - 1) * 8);
        bin = [.. bin, .. remappedJoints];
        ((JsonArray)root["bufferViews"]!).Add(JsonNode.Parse(
            $"{{\"buffer\":0,\"byteOffset\":{jointsOffset},\"byteLength\":{remappedJoints.Length}}}"));
        ((JsonArray)root["accessors"]!).Add(JsonNode.Parse(
            $"{{\"bufferView\":13,\"componentType\":5123,\"count\":{vertexCount},\"type\":\"VEC4\"}}"));
        meshes[1]!["primitives"]![0]!["attributes"]!["JOINTS_0"] = 13;
        int tangentOffset = bin.Length;
        using (var tangentBin = new MemoryStream())
        {
            tangentBin.Write(bin);
            using (var writer = new BinaryWriter(tangentBin, Encoding.UTF8, leaveOpen: true))
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    writer.Write(0.3f);
                    writer.Write(0.4f);
                    writer.Write(0.5f);
                    writer.Write(-1f);
                }
            }

            bin = tangentBin.ToArray();
        }
        ((JsonArray)root["bufferViews"]!).Add(JsonNode.Parse(
            $"{{\"buffer\":0,\"byteOffset\":{tangentOffset},\"byteLength\":{vertexCount * 16}}}"));
        ((JsonArray)root["accessors"]!).Add(JsonNode.Parse(
            $"{{\"bufferView\":14,\"componentType\":5126,\"count\":{vertexCount},\"type\":\"VEC4\"}}"));
        int translationOffset = bin.Length;
        using (var translationBin = new MemoryStream())
        {
            translationBin.Write(bin);
            using (var writer = new BinaryWriter(translationBin, Encoding.UTF8, leaveOpen: true))
            {
                for (int i = 0; i < 5; i++)
                {
                    writer.Write(0.1f + i * 0.02f);
                    writer.Write(0.3f);
                    writer.Write(-0.2f);
                }
            }

            bin = translationBin.ToArray();
        }
        ((JsonArray)root["bufferViews"]!).Add(JsonNode.Parse(
            $"{{\"buffer\":0,\"byteOffset\":{translationOffset},\"byteLength\":60}}"));
        ((JsonArray)root["accessors"]!).Add(JsonNode.Parse(
            "{\"bufferView\":15,\"componentType\":5126,\"count\":5,\"type\":\"VEC3\"}"));
        ((JsonArray)root["animations"]![0]!["samplers"]!).Add(JsonNode.Parse(
            "{\"input\":10,\"interpolation\":\"LINEAR\",\"output\":15}"));
        ((JsonArray)root["animations"]![0]!["channels"]!).Add(JsonNode.Parse(
            "{\"sampler\":2,\"target\":{\"node\":2,\"path\":\"translation\"}}"));
        meshes[0]!["primitives"]![0]!["attributes"]!["TANGENT"] = 14;
        meshes[1]!["primitives"]![0]!["attributes"]!["TANGENT"] = 14;
        int secondBindOffset = bin.Length;
        using (var bindBin = new MemoryStream())
        {
            bindBin.Write(bin);
            using var writer = new BinaryWriter(bindBin, Encoding.UTF8, leaveOpen: true);
            for (int i = 0; i < 5; i++)
            {
                Matrix4x4 matrix = Matrix4x4.Identity;
                matrix.M41 = i == 4 ? 1.25f : 0f;
                foreach (float component in new[]
                {
                    matrix.M11, matrix.M12, matrix.M13, matrix.M14,
                    matrix.M21, matrix.M22, matrix.M23, matrix.M24,
                    matrix.M31, matrix.M32, matrix.M33, matrix.M34,
                    matrix.M41, matrix.M42, matrix.M43, matrix.M44
                })
                {
                    writer.Write(component);
                }
            }
            bin = bindBin.ToArray();
        }
        ((JsonArray)root["bufferViews"]!).Add(JsonNode.Parse(
            $"{{\"buffer\":0,\"byteOffset\":{secondBindOffset},\"byteLength\":320}}"));
        ((JsonArray)root["accessors"]!).Add(JsonNode.Parse(
            "{\"bufferView\":16,\"componentType\":5126,\"count\":5,\"type\":\"MAT4\"}"));
        secondSkin["inverseBindMatrices"] = 16;
        root["buffers"]![0]!["byteLength"] = bin.Length;
        using var buffer = VrmBuffer(root, bin);
        var pkg = await new VrmAssetImporter().ImportModelAsync("two-skins.vrm", buffer);

        Assert.NotNull(pkg.Skeleton);
        Assert.Equal(2, pkg.Skeleton.HeadBoneIndex);
        Assert.Equal(6, pkg.Skeleton.Joints.Length);
        Assert.Equal("Head", pkg.Skeleton.Joints[4].Name);
        Assert.Equal(2, pkg.Skeleton.Joints[4].PrimaryJointIndex);
        Assert.Equal(-1, pkg.Skeleton.Joints[2].PrimaryJointIndex);
        Assert.Equal("ExtraFaceBone", pkg.Skeleton.Joints[5].Name);
        Assert.Equal(vrmZero ? -1.25f : 1.25f, pkg.Skeleton.Joints[5].InverseBindMatrix.M41, 5);
        Assert.Equal(2, pkg.Meshes.Count);
        Assert.Equal(2, pkg.Meshes[0].HeadBoneIndex);
        Assert.Equal(4, pkg.Meshes[1].HeadBoneIndex);
        for (int i = 0; i < vertexCount - 1; i++)
        {
            Assert.Equal(pkg.Meshes[0].Vertices[i].BoneIndex0 == 2u ? 4u : pkg.Meshes[0].Vertices[i].BoneIndex0,
                pkg.Meshes[1].Vertices[i].BoneIndex0);
        }

        Assert.Equal(5u, pkg.Meshes[1].Vertices[^1].BoneIndex0);
        Assert.Contains(pkg.Animations[0].JointChannels,
            channel => channel.JointIndex == 4 && channel.Translations is not null);
        for (int i = 0; i < pkg.Skeleton.Joints.Length; i++)
        {
            Assert.True(pkg.Skeleton.Joints[i].ParentIndex < i);
        }

        var sourceVertex = pkg.Meshes[0].Vertices.First(vertex =>
            MathF.Abs(vertex.Position.X) > 0.05f && MathF.Abs(vertex.Position.Z) > 0.05f);
        float facing = vrmZero ? -1f : 1f;
        Assert.Equal(facing * 0.3f, sourceVertex.Tangent.X, 5);
        Assert.Equal(0.4f, sourceVertex.Tangent.Y, 5);
        Assert.Equal(facing * 0.5f, sourceVertex.Tangent.Z, 5);
        Assert.Equal(-1f, sourceVertex.Tangent.W);
        Assert.Equal(facing * 0.2f, pkg.Skeleton.Joints[2].RestLocalTransform.Position.X, 5);
        Assert.Equal(facing * -0.4f, pkg.Skeleton.Joints[2].RestLocalTransform.Position.Z, 5);
        Assert.Equal(facing * 0.1f, pkg.Skeleton.Joints[2].RestLocalTransform.Rotation.X, 5);
        Assert.Equal(facing * 0.3f, pkg.Skeleton.Joints[2].RestLocalTransform.Rotation.Z, 5);
        Assert.Equal(facing * 0.3f, pkg.Skeleton.Joints[2].InverseBindMatrix.M41, 5);
        Assert.Equal(facing * -0.7f, pkg.Skeleton.Joints[2].InverseBindMatrix.M43, 5);
        Assert.Equal(facing * MathF.Sin(0.45f * 0.5f), pkg.Animations[0].JointChannels[0].Rotations![1].Z, 5);
        Assert.Equal(facing * 0.12f, pkg.Animations[0].JointChannels[1].Translations![1].X, 5);
        Assert.Equal(facing * -0.2f, pkg.Animations[0].JointChannels[1].Translations![1].Z, 5);
        Vector3 morph = pkg.Meshes[0].MorphTargets[0].PositionDeltas[0];
        Vector3 normalMorph = pkg.Meshes[0].MorphTargets[0].NormalDeltas[0];
        Assert.Equal(morph, normalMorph);
        Assert.Equal(facing * 0.06f, morph.X, 5);
        Assert.Equal(vrmZero ? -0.03f : 0.03f, morph.Z, 5);
        if (vrmZero)
        {
            using var vrm1Stream = new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
            AibouMesh canonical = (await new VrmAssetImporter().ImportModelAsync("baseline.vrm", vrm1Stream)).Meshes[0];
            AibouVertex original = canonical.Vertices.First(vertex =>
                MathF.Abs(vertex.Position.X) > 0.05f && MathF.Abs(vertex.Position.Z) > 0.05f);
            Assert.Equal(-original.Position.X, sourceVertex.Position.X, 5);
            Assert.Equal(original.Position.Y, sourceVertex.Position.Y, 5);
            Assert.Equal(-original.Position.Z, sourceVertex.Position.Z, 5);
            Assert.Equal(-original.Normal.X, sourceVertex.Normal.X, 5);
            Assert.Equal(original.Normal.Y, sourceVertex.Normal.Y, 5);
            Assert.Equal(-original.Normal.Z, sourceVertex.Normal.Z, 5);
        }
        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteMesh(cooked, pkg.Meshes[1]);
        cooked.Position = 0;
        AibouMesh decoded = AibouBinaryCodec.ReadMesh(cooked);
        Assert.Equal(4, decoded.HeadBoneIndex);
        Assert.Equal(pkg.Meshes[1].Vertices[0].Position, decoded.Vertices[0].Position);
    }

    [Fact]
    public async Task ContentManager_CachesAsyncLoadsAndEvictsLru()
    {
        using var host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddContentProvider(_ => new MemoryTestProvider())
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();

        var h1 = await content.LoadModelAsync("mem://a.glb");
        var h1Cached = await content.LoadModelAsync("mem://a.glb");
        Assert.Equal(h1, h1Cached);

        host.Tick(1.0 / 60.0);
        var h2 = await content.LoadModelAsync("mem://b.vrm");
        Assert.Equal(2, content.LoadedModelCount);
        Assert.True(content.TryGetModel(h2, out var m2) && m2 is not null);
        Assert.True(content.TryDequeueUpload(out _));

        int evicted = content.EvictUnused(targetBytesToFree: 1);
        Assert.True(evicted >= 1);
        Assert.True(content.LoadedModelCount < 2);
    }

    private sealed class MemoryTestProvider(byte[]? glb = null, Task? ready = null) : IContentProvider
    {
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);
        public string Name => "MemoryTest";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            if (ready is not null)
            {
                await ready.WaitAsync(cancellationToken);
            }

            byte[] bytes = uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)
                ? SampleAssetGenerator.GenerateVrm1HumanoidAvatar()
                : glb ?? SampleAssetGenerator.GeneratePbrGltf2Glb();
            return new MemoryStream(bytes, writable: false);
        }

    }

    private sealed class GatedMemoryProvider : IContentProvider
    {
        public readonly TaskCompletionSource FirstOpened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<string> Opened = new();
        public string Name => "GatedMemory";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);

        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            Opened.Enqueue(uri);
            FirstOpened.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb(), writable: false);
        }
    }

    private sealed class MultiKindGatedProvider : IContentProvider
    {
        private readonly byte[] _model = SampleAssetGenerator.GeneratePbrGltf2Glb();
        private readonly byte[] _material = Encoding.UTF8.GetBytes("""{"version":1,"template":"Aibou/Standard"}""");
        private readonly byte[] _texture = CreateMinimalBmpRgba(1, 1, 32, 64, 128, 255);
        private int _reads;
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads => Volatile.Read(ref _reads);
        public string Name => "MultiKindGated";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);

        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            await Release.Task.WaitAsync(cancellationToken);
            byte[] bytes = uri.EndsWith(".mat.json", StringComparison.OrdinalIgnoreCase) ? _material
                : uri.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ? _texture
                : _model;
            return new MemoryStream(bytes, writable: false);
        }
    }

    private static byte[] CreateMinimalBmpRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        int pixelBytes = width * height * 4;
        byte[] data = new byte[54 + pixelBytes];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BitConverter.TryWriteBytes(data.AsSpan(2, 4), data.Length);
        BitConverter.TryWriteBytes(data.AsSpan(10, 4), 54);
        BitConverter.TryWriteBytes(data.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(data.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(data.AsSpan(22, 4), -height);
        BitConverter.TryWriteBytes(data.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(data.AsSpan(28, 2), (short)32);
        BitConverter.TryWriteBytes(data.AsSpan(34, 4), pixelBytes);
        data[54] = b;
        data[55] = g;
        data[56] = r;
        data[57] = a;
        return data;
    }
}
