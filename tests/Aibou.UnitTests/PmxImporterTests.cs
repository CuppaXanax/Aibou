using System.Numerics;
using System.Text;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PmxImporterTests
{
    [Fact]
    public async Task ImportModelAsync_ParsesUtf16AndUtf8HeadersAndRejectsInvalidHeaders()
    {
        var importer = new PmxAssetImporter();
        Assert.True(importer.CanImport("models/miyabi.pmx"));
        Assert.True(importer.CanImport("MODELS/ANBY.PMX"));
        Assert.False(importer.CanImport("models/avatar.vrm"));

        byte[] utf16Bytes = BuildFullFeaturedPmx(encoding: 0, version: 2.0f);
        using (var ms = new MemoryStream(utf16Bytes))
        {
            AibouModelPackage pkg = await importer.ImportModelAsync("utf16.pmx", ms);
            Assert.Equal("TestModelEN", pkg.Name);
        }

        byte[] utf8Bytes = BuildFullFeaturedPmx(encoding: 1, version: 2.1f);
        using (var ms = new MemoryStream(utf8Bytes))
        {
            AibouModelPackage pkg = await importer.ImportModelAsync("utf8.pmx", ms);
            Assert.Equal("TestModelEN", pkg.Name);
        }

        // Invalid magic
        using (var badMagic = new MemoryStream(new byte[32]))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportModelAsync("bad.pmx", badMagic));
        }

        // Unsupported version (1.0)
        byte[] badVer = (byte[])utf16Bytes.Clone();
        BitConverter.GetBytes(1.0f).CopyTo(badVer, 4);
        using (var badVerStream = new MemoryStream(badVer))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportModelAsync("v1.pmx", badVerStream));
        }
    }

    [Fact]
    public async Task ImportModelAsync_ConvertsCoordinatesWindingWeightsEdgeScaleAndMultiMaterials()
    {
        byte[] pmxBytes = BuildFullFeaturedPmx(encoding: 0, version: 2.0f);
        var importer = new PmxAssetImporter();

        using var ms = new MemoryStream(pmxBytes);
        AibouModelPackage pkg = await importer.ImportModelAsync("character.pmx", ms);

        // Multi-material mesh splitting: 2 materials -> 2 meshes with LODs, meshlets, and bounds
        Assert.Equal(2, pkg.Materials.Count);
        Assert.Equal(2, pkg.Meshes.Count);
        Assert.Equal([0, 1], pkg.MeshMaterialIndices);

        AibouMesh bodyMesh = pkg.Meshes[0];
        AibouMesh hairMesh = pkg.Meshes[1];

        Assert.Equal("Body", bodyMesh.Name);
        Assert.Equal("Hair", hairMesh.Name);
        Assert.Equal(4, bodyMesh.Lods.Length);
        Assert.NotEmpty(bodyMesh.Lods[0].Meshlets);
        Assert.Equal(4, hairMesh.Lods.Length);
        Assert.NotEmpty(hairMesh.Lods[0].Meshlets);

        // Coordinate conversion (0.08f scale + Z flip) on vertex 0 of Body:
        // PMX pos = (10, 20, 5) -> Aibou pos = (0.8, 1.6, -0.4)
        // PMX normal = (0, 0, -1) -> Aibou normal = (0, 0, +1)
        AibouVertex v0 = bodyMesh.Vertices[0];
        Assert.True(Vector3.Distance(new Vector3(0.8f, 1.6f, -0.4f), v0.Position) < 1e-4f);
        Assert.True(Vector3.Distance(new Vector3(0f, 0f, 1f), v0.Normal) < 1e-4f);
        Assert.Equal(new Vector2(0.25f, 0.75f), v0.TexCoord1);
        Assert.Equal(new Vector4(1f, 1f, 1f, 1.5f), v0.Color); // edgeScale stored in Color.W

        // Winding flip: PMX triangle (0, 1, 2) -> Aibou CCW (0, 2, 1)
        Assert.Equal(0u, bodyMesh.Indices[0]);
        Assert.Equal(2u, bodyMesh.Indices[1]);
        Assert.Equal(1u, bodyMesh.Indices[2]);

        // Tangents are computed and unit-length
        foreach (AibouVertex v in bodyMesh.Vertices)
        {
            var t = new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z);
            Assert.InRange(t.Length(), 0.99f, 1.01f);
            Assert.True(MathF.Abs(v.Tangent.W) is > 0.99f and < 1.01f);
        }

        // Skinning weights:
        // v0 = BDEF1 (old bone 0 -> sorted head bone 2), weight (1, 0, 0, 0)
        // v1 = BDEF2 (old bones 1, 2 -> sorted bones 0, 1), weights (0.25, 0.75, 0, 0)
        // v2 = BDEF4 (old bones 0, 1, 2, 1), raw weights (1, 1, 2, 0) -> normalized (0.25, 0.25, 0.5, 0)
        // hair v0 = SDEF (old bones 2, 0), w0 = 0.6 -> normalized (0.6, 0.4, 0, 0)
        Assert.Equal(new Vector4(1f, 0f, 0f, 0f), bodyMesh.Vertices[0].BoneWeights);
        Assert.True(Vector4.Distance(new Vector4(0.25f, 0.75f, 0f, 0f), bodyMesh.Vertices[1].BoneWeights) < 1e-5f);
        Assert.True(Vector4.Distance(new Vector4(0.25f, 0.25f, 0.5f, 0f), bodyMesh.Vertices[2].BoneWeights) < 1e-5f);
        Assert.True(Vector4.Distance(new Vector4(0.6f, 0.4f, 0f, 0f), hairMesh.Vertices[0].BoneWeights) < 1e-5f);

        // MToon parameter-bag mapping
        AibouMaterial bodyMat = pkg.Materials[0];
        Assert.Equal(MaterialShadingModel.MToon, bodyMat.ShadingModel);
        Assert.Equal(MaterialBlendMode.Opaque, bodyMat.BlendMode);
        Assert.False(bodyMat.DoubleSided);
        Assert.Equal(new Vector4(0.9f, 0.8f, 0.7f, 1.0f), bodyMat.GetVector(MaterialParameterNames.BaseColor));
        Assert.True(Vector4.Distance(new Vector4(0.45f, 0.4f, 0.35f, 1f), bodyMat.GetVector(MaterialParameterNames.ShadeColor)) < 1e-5f);
        Assert.Equal(Vector4.Zero, bodyMat.GetVector(MaterialParameterNames.Emissive));
        Assert.Equal(2.5f * 0.002f, bodyMat.GetScalar(MaterialParameterNames.OutlineWidth), precision: 6);
        Assert.Equal(new Vector4(0.1f, 0.05f, 0.05f, 1.0f), bodyMat.GetVector(MaterialParameterNames.OutlineColor));

        AibouMaterial hairMat = pkg.Materials[1];
        Assert.Equal(MaterialShadingModel.MToon, hairMat.ShadingModel);
        Assert.Equal(MaterialBlendMode.AlphaBlend, hairMat.BlendMode); // diffuse.W = 0.8 < 0.999f
        Assert.True(hairMat.DoubleSided); // flag bit 0
        Assert.Equal(0f, hairMat.GetScalar(MaterialParameterNames.OutlineWidth)); // edge flag bit 4 unset
    }

    [Fact]
    public async Task ImportModelAsync_SortsSkeletonHierarchyDetectsHeadBoneAndExtractsVertexMorphs()
    {
        byte[] pmxBytes = BuildFullFeaturedPmx(encoding: 0, version: 2.0f);
        var importer = new PmxAssetImporter();

        using var ms = new MemoryStream(pmxBytes);
        AibouModelPackage pkg = await importer.ImportModelAsync("character.pmx", ms);

        // Bones in PMX were intentionally out-of-order:
        // old 0 = "頭" (parent = old 2)
        // old 1 = "Root" (parent = -1)
        // old 2 = "Spine" (parent = old 1, with IK + inherit + fixed axis + local axis + external parent)
        Assert.NotNull(pkg.Skeleton);
        Assert.Equal(3, pkg.Skeleton.Joints.Length);

        for (int i = 0; i < pkg.Skeleton.Joints.Length; i++)
        {
            Assert.True(pkg.Skeleton.Joints[i].ParentIndex < i);
        }

        int rootIdx = Array.FindIndex(pkg.Skeleton.Joints, j => j.Name == "Root");
        int spineIdx = Array.FindIndex(pkg.Skeleton.Joints, j => j.Name == "Spine");
        int headIdx = Array.FindIndex(pkg.Skeleton.Joints, j => j.Name == "頭");

        Assert.Equal(0, rootIdx);
        Assert.Equal(1, spineIdx);
        Assert.Equal(2, headIdx);
        Assert.Equal(-1, pkg.Skeleton.Joints[rootIdx].ParentIndex);
        Assert.Equal(rootIdx, pkg.Skeleton.Joints[spineIdx].ParentIndex);
        Assert.Equal(spineIdx, pkg.Skeleton.Joints[headIdx].ParentIndex);

        // Head bone detected from Japanese "頭"
        Assert.Equal(headIdx, pkg.Skeleton.HeadBoneIndex);
        Assert.Equal("head", pkg.Skeleton.Joints[headIdx].HumanoidBoneName);
        Assert.Equal(headIdx, pkg.Meshes[0].HeadBoneIndex);
        Assert.Equal(headIdx, pkg.Meshes[1].HeadBoneIndex);

        // Inverse bind matrix for head (PMX pos (0, 20, 2) -> Aibou (0, 1.6, -0.16))
        Matrix4x4 expectedIbm = Matrix4x4.CreateTranslation(new Vector3(0f, -1.6f, 0.16f));
        Assert.True(Vector3.Distance(expectedIbm.Translation, pkg.Skeleton.Joints[headIdx].InverseBindMatrix.Translation) < 1e-4f);

        // Vertex bone indices remapped to sorted indices:
        // Body v0 used old bone 0 ("頭") -> now headIdx (2)
        // Body v1 used old bones 1 ("Root"), 2 ("Spine") -> now (0, 1)
        Assert.Equal((uint)headIdx, pkg.Meshes[0].Vertices[0].BoneIndex0);
        Assert.Equal((uint)rootIdx, pkg.Meshes[0].Vertices[1].BoneIndex0);
        Assert.Equal((uint)spineIdx, pkg.Meshes[0].Vertices[1].BoneIndex1);

        // Vertex morph extracted cleanly despite Group/Bone/UV/Material/Flip/Impulse morphs in the same table
        Assert.Single(pkg.Meshes[0].MorphTargets);
        AibouMorphTarget smile = pkg.Meshes[0].MorphTargets[0];
        Assert.Equal("Smile", smile.Name);
        Assert.Equal(pkg.Meshes[0].Vertices.Length, smile.PositionDeltas.Length);
        // PMX delta (1, 2, 3) -> Aibou (0.08, 0.16, -0.24)
        Assert.True(Vector3.Distance(new Vector3(0.08f, 0.16f, -0.24f), smile.PositionDeltas[0]) < 1e-5f);
        AvatarExpression Expression(string name) => Assert.Single(pkg.Avatar.Expressions, e => e.Name == name);
        Assert.Equal(new AvatarMorphBind[] { new(0, 0, 1), new(1, 1, 1) }, Expression("Smile").MorphBinds);
        Assert.True(Expression("happy").IsPreset);
        Assert.Equal(Expression("Smile").MorphBinds, Expression("happy").MorphBinds);
        Assert.Equal(Expression("Smile").MorphBinds, Expression("Group").MorphBinds);
        Assert.Equal(0.5f, Expression("FlipMorph").MorphBinds[1].Weight);
        Assert.Equal(headIdx, Assert.Single(Expression("BoneMorph").BoneBinds).JointIndex);
        Assert.Equal("spine", pkg.Skeleton.Joints[spineIdx].HumanoidBoneName);
        Assert.Equal(new AvatarConstraint(spineIdx, rootIdx, AvatarConstraintKind.Rotation, Vector3.Zero, 0.5f),
            Assert.Single(pkg.Avatar.Constraints));
        Assert.Contains(Expression("MatMorph").MaterialBinds, b => b.Parameter == MaterialParameterNames.BaseColor &&
            b.Target == pkg.Materials[0].GetVector(MaterialParameterNames.BaseColor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContentManager_LoadsPmxWithSiblingTexturesByDefault(bool relative)
    {
        string tempDir = Path.Combine(AppContext.BaseDirectory, "pmx-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // Write valid 1x1 BMPs for base color & ramp, plus an unsupported .spa file that must be skipped gracefully
            byte[] bmp1x1 = CreateMinimal1x1Bmp(200, 100, 50);
            File.WriteAllBytes(Path.Combine(tempDir, "body.bmp"), bmp1x1);
            File.WriteAllBytes(Path.Combine(tempDir, "toon.bmp"), bmp1x1);
            File.WriteAllBytes(Path.Combine(tempDir, "env.spa"), [0x00, 0x01, 0x02]);

            string pmxPath = Path.Combine(tempDir, "model.pmx");
            File.WriteAllBytes(pmxPath, BuildFullFeaturedPmx(encoding: 1, version: 2.0f));

            using var host = AibouHostBuilder.Create()
                .AddContentSystem(options => options.ContentRoot = tempDir)
                .Build();
            host.Start();

            var content = host.Services.GetRequiredService<ContentManager>();
            AssetHandle<AibouModel> modelHandle = await content.LoadModelAsync(relative ? "model.pmx" : pmxPath);

            Assert.True(content.TryGetModel(modelHandle, out AibouModel? model));
            Assert.NotNull(model);
            Assert.Equal(2, model.Meshes.Length);
            Assert.Equal(2, model.Materials.Length);
            Assert.Contains(model.Avatar.Expressions, e => e.Name == "Smile" && e.MorphBinds.Length == 2);
            Assert.True(model.Skeleton.IsValid);

            Assert.True(content.TryGetMaterial(model.Materials[0], out AibouMaterial? bodyMat));
            Assert.NotNull(bodyMat);
            Assert.True(bodyMat.GetTexture(MaterialParameterNames.BaseColor).IsValid);
            Assert.True(bodyMat.GetTexture(MaterialParameterNames.Ramp).IsValid);

            Assert.True(content.TryGetTexture(bodyMat.GetTexture(MaterialParameterNames.BaseColor), out AibouTexture? baseTex));
            Assert.NotNull(baseTex);
            Assert.Equal(1u, baseTex.Width);
            Assert.Equal(1u, baseTex.Height);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static byte[] CreateMinimal1x1Bmp(byte r, byte g, byte b)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        // BITMAPFILEHEADER (14 bytes)
        bw.Write((byte)'B');
        bw.Write((byte)'M');
        bw.Write(58u); // total file size
        bw.Write((ushort)0);
        bw.Write((ushort)0);
        bw.Write(54u); // pixel data offset
        // BITMAPINFOHEADER (40 bytes)
        bw.Write(40u);
        bw.Write(1); // width
        bw.Write(1); // height
        bw.Write((ushort)1); // planes
        bw.Write((ushort)24); // bpp
        bw.Write(0u); // compression (BI_RGB)
        bw.Write(4u); // image size
        bw.Write(2835);
        bw.Write(2835);
        bw.Write(0u);
        bw.Write(0u);
        // 1x1 BGR pixel + 1 pad byte
        bw.Write(b);
        bw.Write(g);
        bw.Write(r);
        bw.Write((byte)0);
        return ms.ToArray();
    }

    private static byte[] BuildFullFeaturedPmx(byte encoding, float version)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        // Header
        bw.Write(Encoding.ASCII.GetBytes("PMX "));
        bw.Write(version);
        bw.Write((byte)8); // globals count
        bw.Write(encoding); // 0=UTF-16LE, 1=UTF-8
        bw.Write((byte)1); // additionalVec4Count = 1
        bw.Write((byte)2); // vertexIndexSize = ushort
        bw.Write((byte)1); // textureIndexSize = sbyte
        bw.Write((byte)1); // materialIndexSize = sbyte
        bw.Write((byte)1); // boneIndexSize = sbyte
        bw.Write((byte)1); // morphIndexSize = sbyte
        bw.Write((byte)1); // rigidBodyIndexSize = sbyte

        WritePmxString(bw, "テストモデル", encoding);
        WritePmxString(bw, "TestModelEN", encoding);
        WritePmxString(bw, "コメント", encoding);
        WritePmxString(bw, "CommentEN", encoding);

        // Vertices (6 vertices: 3 for Body, 3 for Hair)
        bw.Write(6);

        // v0: BDEF1 (bone 0 = "頭"), edgeScale = 1.5
        WriteVertexHeader(bw, new Vector3(10, 20, 5), new Vector3(0, 0, -1), new Vector2(0, 0), new Vector4(0.25f, 0.75f, 0, 1));
        bw.Write((byte)0); // BDEF1
        bw.Write((sbyte)0);
        bw.Write(1.5f);

        // v1: BDEF2 (bones 1, 2, w0 = 0.25), edgeScale = 1.0
        WriteVertexHeader(bw, new Vector3(15, 20, 5), new Vector3(0, 0, -1), new Vector2(1, 0), new Vector4(0.5f, 0.5f, 0, 1));
        bw.Write((byte)1); // BDEF2
        bw.Write((sbyte)1);
        bw.Write((sbyte)2);
        bw.Write(0.25f);
        bw.Write(1.0f);

        // v2: BDEF4 (bones 0, 1, 2, 1, weights 1, 1, 2, 0 -> normalized 0.25, 0.25, 0.5, 0), edgeScale = 0.5
        WriteVertexHeader(bw, new Vector3(10, 25, 5), new Vector3(0, 0, -1), new Vector2(0, 1), new Vector4(0, 0, 0, 0));
        bw.Write((byte)2); // BDEF4
        bw.Write((sbyte)0);
        bw.Write((sbyte)1);
        bw.Write((sbyte)2);
        bw.Write((sbyte)1);
        bw.Write(1.0f);
        bw.Write(1.0f);
        bw.Write(2.0f);
        bw.Write(0.0f);
        bw.Write(0.5f);

        // v3: SDEF (bones 2, 0, w0 = 0.6 + 36 bytes C/R0/R1), edgeScale = 1.0
        WriteVertexHeader(bw, new Vector3(0, 22, 0), new Vector3(0, 1, 0), new Vector2(0, 0), Vector4.Zero);
        bw.Write((byte)3); // SDEF
        bw.Write((sbyte)2);
        bw.Write((sbyte)0);
        bw.Write(0.6f);
        WriteVec3(bw, new Vector3(1, 2, 3)); // C
        WriteVec3(bw, new Vector3(4, 5, 6)); // R0
        WriteVec3(bw, new Vector3(7, 8, 9)); // R1
        bw.Write(1.0f);

        // v4: QDEF (type 4, bones 1, 2, -1, -1)
        WriteVertexHeader(bw, new Vector3(2, 22, 0), new Vector3(0, 1, 0), new Vector2(1, 0), Vector4.Zero);
        bw.Write((byte)4); // QDEF
        bw.Write((sbyte)1);
        bw.Write((sbyte)2);
        bw.Write((sbyte)-1);
        bw.Write((sbyte)-1);
        bw.Write(0.5f);
        bw.Write(0.5f);
        bw.Write(0.0f);
        bw.Write(0.0f);
        bw.Write(1.0f);

        // v5: BDEF1 (bone 0)
        WriteVertexHeader(bw, new Vector3(0, 24, 2), new Vector3(0, 1, 0), new Vector2(0, 1), Vector4.Zero);
        bw.Write((byte)0); // BDEF1
        bw.Write((sbyte)0);
        bw.Write(1.0f);

        // Surfaces (6 indices = 2 triangles)
        bw.Write(6);
        bw.Write((ushort)0);
        bw.Write((ushort)1);
        bw.Write((ushort)2);
        bw.Write((ushort)3);
        bw.Write((ushort)4);
        bw.Write((ushort)5);

        // Textures (4 entries: valid base, valid ramp, .spa to skip, missing file to skip)
        bw.Write(4);
        WritePmxString(bw, "body.bmp", encoding);
        WritePmxString(bw, "toon.bmp", encoding);
        WritePmxString(bw, "env.spa", encoding);
        WritePmxString(bw, "missing.png", encoding);

        // Materials (2)
        bw.Write(2);

        // Material 0: Body (opaque, single-sided, edge enabled, base tex 0, toon tex 1)
        WritePmxString(bw, "体", encoding);
        WritePmxString(bw, "Body", encoding);
        WriteVec4(bw, new Vector4(0.9f, 0.8f, 0.7f, 1.0f)); // diffuse
        WriteVec3(bw, new Vector3(0.2f, 0.2f, 0.2f)); // specular
        bw.Write(8.0f); // specularPower
        WriteVec3(bw, new Vector3(0.5f, 0.5f, 0.5f)); // ambient
        bw.Write((byte)0x10); // bit 4 = edge enabled
        WriteVec4(bw, new Vector4(0.1f, 0.05f, 0.05f, 1.0f)); // edgeColor
        bw.Write(2.5f); // edgeSize
        bw.Write((sbyte)0); // textureIndex
        bw.Write((sbyte)2); // envIndex (.spa)
        bw.Write((byte)1); // envBlendMode
        bw.Write((byte)0); // toonReference = texture
        bw.Write((sbyte)1); // toonTextureIndex
        WritePmxString(bw, "body memo", encoding);
        bw.Write(3); // surfaceCount

        // Material 1: Hair (alpha blend, double-sided, no edge, missing tex, internal shared toon)
        WritePmxString(bw, "髪", encoding);
        WritePmxString(bw, "Hair", encoding);
        WriteVec4(bw, new Vector4(0.2f, 0.3f, 0.8f, 0.8f)); // diffuse (alpha < 0.999)
        WriteVec3(bw, new Vector3(0.5f, 0.5f, 0.5f)); // specular
        bw.Write(16.0f); // specularPower
        WriteVec3(bw, new Vector3(0.4f, 0.4f, 0.4f)); // ambient
        bw.Write((byte)0x01); // bit 0 = double-sided
        WriteVec4(bw, Vector4.Zero); // edgeColor
        bw.Write(1.0f); // edgeSize
        bw.Write((sbyte)3); // textureIndex (missing.png)
        bw.Write((sbyte)-1); // envIndex
        bw.Write((byte)0); // envBlendMode
        bw.Write((byte)1); // toonReference = shared internal
        bw.Write((byte)2); // shared toon 2
        WritePmxString(bw, "", encoding);
        bw.Write(3); // surfaceCount

        // Bones (3, intentionally out-of-order: child 0 -> parent 2 -> root 1)
        bw.Write(3);

        // Bone 0: "頭" (parent = 2, tail offset)
        WritePmxString(bw, "頭", encoding);
        WritePmxString(bw, "", encoding); // leave English blank to test Japanese "頭" detection
        WriteVec3(bw, new Vector3(0, 20, 2));
        bw.Write((sbyte)2); // parent = Spine
        bw.Write(0); // layer
        bw.Write((ushort)0x0002); // rotatable, tail = vec3
        WriteVec3(bw, new Vector3(0, 2, 0));

        // Bone 1: "Root" (parent = -1, tail bone index = 2)
        WritePmxString(bw, "全ての親", encoding);
        WritePmxString(bw, "Root", encoding);
        WriteVec3(bw, Vector3.Zero);
        bw.Write((sbyte)-1);
        bw.Write(0);
        bw.Write((ushort)0x0001); // indexed tail
        bw.Write((sbyte)2);

        // Bone 2: "Spine" (parent = 1, exercises ALL optional bone flag sections!)
        WritePmxString(bw, "上半身", encoding);
        WritePmxString(bw, "Spine", encoding);
        WriteVec3(bw, new Vector3(0, 10, 0));
        bw.Write((sbyte)1); // parent = Root
        bw.Write(0);
        bw.Write((ushort)(0x0001 | 0x0020 | 0x0100 | 0x0400 | 0x0800 | 0x2000));
        bw.Write((sbyte)0); // tail bone index (0x0001)
        bw.Write((sbyte)1); // inherit parent (0x0100)
        bw.Write(0.5f); // inherit influence
        WriteVec3(bw, Vector3.UnitY); // fixed axis (0x0400)
        WriteVec3(bw, Vector3.UnitX); // local X (0x0800)
        WriteVec3(bw, Vector3.UnitZ); // local Z
        bw.Write(42); // external parent key (0x2000)
        // IK (0x0020)
        bw.Write((sbyte)0); // ikTarget
        bw.Write(10); // loopCount
        bw.Write(0.5f); // limitRadian
        bw.Write(2); // linkCount
        bw.Write((sbyte)1); // link 0 without angle limit
        bw.Write((byte)0);
        bw.Write((sbyte)2); // link 1 with angle limit
        bw.Write((byte)1);
        WriteVec3(bw, new Vector3(-0.5f, 0, 0));
        WriteVec3(bw, new Vector3(0.5f, 0, 0));

        // An extra hair-only target puts the shared Smile at different local indices.
        bw.Write(8);

        // 0: Group morph
        WritePmxString(bw, "グループ", encoding);
        WritePmxString(bw, "Group", encoding);
        bw.Write((byte)4);
        bw.Write((byte)0);
        bw.Write(1);
        bw.Write((sbyte)7);
        bw.Write(1.0f);

        // 1: Bone morph
        WritePmxString(bw, "ボーン", encoding);
        WritePmxString(bw, "BoneMorph", encoding);
        bw.Write((byte)4);
        bw.Write((byte)2);
        bw.Write(1);
        bw.Write((sbyte)0);
        WriteVec3(bw, Vector3.UnitY);
        WriteVec4(bw, new Vector4(0, 0, 0, 1));

        // 2: UV morph
        WritePmxString(bw, "UV", encoding);
        WritePmxString(bw, "UvMorph", encoding);
        bw.Write((byte)4);
        bw.Write((byte)3);
        bw.Write(1);
        bw.Write((ushort)0);
        WriteVec4(bw, new Vector4(0.1f, 0.2f, 0, 0));

        // 3: Material morph
        WritePmxString(bw, "材質", encoding);
        WritePmxString(bw, "MatMorph", encoding);
        bw.Write((byte)4);
        bw.Write((byte)8);
        bw.Write(1);
        bw.Write((sbyte)0);
        bw.Write((byte)0);
        WriteVec4(bw, Vector4.One);
        WriteVec3(bw, Vector3.One);
        bw.Write(1.0f);
        WriteVec3(bw, Vector3.One);
        WriteVec4(bw, Vector4.One);
        bw.Write(1.0f);
        WriteVec4(bw, Vector4.One);
        WriteVec4(bw, Vector4.One);
        WriteVec4(bw, Vector4.One);

        // 4: Flip morph (PMX 2.1)
        WritePmxString(bw, "フリップ", encoding);
        WritePmxString(bw, "FlipMorph", encoding);
        bw.Write((byte)4);
        bw.Write((byte)9);
        bw.Write(1);
        bw.Write((sbyte)7);
        bw.Write(0.5f);

        // 5: Impulse morph (PMX 2.1)
        WritePmxString(bw, "インパルス", encoding);
        WritePmxString(bw, "ImpulseMorph", encoding);
        bw.Write((byte)4);
        bw.Write((byte)10);
        bw.Write(1);
        bw.Write((sbyte)0);
        bw.Write((byte)1);
        WriteVec3(bw, Vector3.UnitX);
        WriteVec3(bw, Vector3.UnitZ);

        // 6: Hair only.
        WritePmxString(bw, "Hair", encoding);
        WritePmxString(bw, "Hair", encoding);
        bw.Write((byte)4);
        bw.Write((byte)1);
        bw.Write(1);
        bw.Write((ushort)3);
        WriteVec3(bw, Vector3.UnitX);

        // 7: Shared by Body and Hair.
        WritePmxString(bw, "笑い", encoding);
        WritePmxString(bw, "Smile", encoding);
        bw.Write((byte)3);
        bw.Write((byte)1);
        bw.Write(2);
        bw.Write((ushort)0); // vertex 0 in Body mesh
        WriteVec3(bw, new Vector3(1, 2, 3)); // delta
        bw.Write((ushort)4);
        WriteVec3(bw, Vector3.UnitY);

        return ms.ToArray();
    }

    private static void WriteVertexHeader(BinaryWriter bw, Vector3 pos, Vector3 nrm, Vector2 uv, Vector4 add0)
    {
        WriteVec3(bw, pos);
        WriteVec3(bw, nrm);
        bw.Write(uv.X);
        bw.Write(uv.Y);
        WriteVec4(bw, add0);
    }

    private static void WriteVec3(BinaryWriter bw, Vector3 v)
    {
        bw.Write(v.X);
        bw.Write(v.Y);
        bw.Write(v.Z);
    }

    private static void WriteVec4(BinaryWriter bw, Vector4 v)
    {
        bw.Write(v.X);
        bw.Write(v.Y);
        bw.Write(v.Z);
        bw.Write(v.W);
    }

    private static void WritePmxString(BinaryWriter bw, string value, byte encoding)
    {
        byte[] bytes = encoding == 0
            ? Encoding.Unicode.GetBytes(value)
            : Encoding.UTF8.GetBytes(value);
        bw.Write(bytes.Length);
        bw.Write(bytes);
    }
}
