using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.ComponentModel;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Math;

namespace Aibou.Content.Serialization;

/// <summary>
/// Reads and writes versioned binary runtime mesh assets (<c>.aiboubin</c>) for offline asset cooking and fast runtime loading.
/// </summary>
public static partial class AibouBinaryCodec
{
    private const uint Magic = 0x55424941; // "AIBU"
    private const uint SkinInfluenceExtensionMagic = 0x494E464C; // "LFIN"
    private const byte GeneratedComponentAssetType = 127;
    /// <summary>The constant current schema version value.</summary>
    public const ushort CurrentSchemaVersion = 2;
    private const ushort CurrentMaterialSchemaVersion = 4;
    private const ushort MinimumSupportedSchemaVersion = 1;

    /// <summary>Writes a generated component codec as a framed cooked asset.</summary>
    public static void WriteComponent<T>(Stream stream, IComponentCodec<T> codec, in T value)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(codec);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(CurrentSchemaVersion);
        writer.Write(GeneratedComponentAssetType);
        writer.Write(codec.TypeName);
        writer.Write(codec.Version);
        codec.Write(writer, in value);
    }

    /// <summary>Reads and validates a framed cooked component asset with its generated codec.</summary>
    public static T ReadComponent<T>(Stream stream, IComponentCodec<T> codec)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(codec);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Invalid .aiboubin magic header.");
        }

        ushort version = reader.ReadUInt16();
        if (version is < MinimumSupportedSchemaVersion or > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported .aiboubin schema version {version}.");
        }

        if (reader.ReadByte() != GeneratedComponentAssetType)
        {
            throw new InvalidDataException("Expected generated component asset type.");
        }

        string typeName = reader.ReadString();
        if (!string.Equals(typeName, codec.TypeName, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected generated component '{codec.TypeName}', got '{typeName}'.");
        }

        int componentVersion = reader.ReadInt32();
        if (componentVersion != codec.Version)
        {
            throw new InvalidDataException($"Unsupported {typeName} schema version {componentVersion}.");
        }

        return codec.Read(reader);
    }

    /// <summary>
    /// Writes a named-parameter material asset in the current schema version.
    /// </summary>
    /// <param name="stream">Destination binary stream.</param>
    /// <param name="material">Material to serialize.</param>
    public static void WriteMaterial(Stream stream, AibouMaterial material)
    {
        if (material.ShaderSurfaceLayoutVersion < 1)
        {
            throw new InvalidDataException(
                $"Material field 'surface.layoutVersion' must be at least 1, but was {material.ShaderSurfaceLayoutVersion}.");
        }

        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(CurrentMaterialSchemaVersion);
        writer.Write((byte)3);
        writer.Write(material.Name);
        writer.Write((int)material.ShadingModel);
        writer.Write(material.ShaderTemplate is not null);
        if (material.ShaderTemplate is not null)
        {
            writer.Write(material.ShaderTemplate);
        }
        bool hasSurface = material.ShaderSurfaceContractId.HasValue && material.ShaderSurfaceId.HasValue;
        if (material.ShaderSurfaceContractId.HasValue != material.ShaderSurfaceId.HasValue)
        {
            throw new InvalidDataException("Material shader surface contract and surface IDs must be specified together.");
        }
        writer.Write(hasSurface);
        if (hasSurface)
        {
            writer.Write(material.ShaderSurfaceContractId!.Value.ToByteArray());
            writer.Write(material.ShaderSurfaceId!.Value.ToByteArray());
        }
        writer.Write(material.ShaderSurfaceLayoutVersion);

        writer.Write((int)material.BlendMode);
        writer.Write(material.CullMode.HasValue);
        if (material.CullMode.HasValue)
        {
            writer.Write((int)material.CullMode.Value);
        }

        writer.Write(material.DoubleSided);
        writer.Write(material.AlphaCutoff);
        writer.Write(material.FeatureOverrides?.Length ?? 0);
        if (material.FeatureOverrides is not null)
        {
            foreach (string feature in material.FeatureOverrides)
            {
                writer.Write(feature);
            }
        }

        writer.Write(material.Scalars.Count);
        foreach (var (name, value) in material.Scalars)
        {
            writer.Write(name);
            writer.Write(value);
        }
        writer.Write(material.Vectors.Count);
        foreach (var (name, value) in material.Vectors)
        {
            writer.Write(name);
            writer.Write(value.X);
            writer.Write(value.Y);
            writer.Write(value.Z);
            writer.Write(value.W);
        }
        writer.Write(material.Textures.Count);
        foreach (var (name, value) in material.Textures)
        {
            writer.Write(name);
            writer.Write(value.Id);
        }
    }

    /// <summary>
    /// Reads a named-parameter material asset.
    /// </summary>
    /// <param name="stream">Source binary stream.</param>
    /// <returns>The reconstructed material.</returns>
    public static AibouMaterial ReadMaterial(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Invalid .aiboubin magic header.");
        }

        ushort version = reader.ReadUInt16();
        if (version is < MinimumSupportedSchemaVersion or > CurrentMaterialSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported .aiboubin schema version {version}.");
        }

        if (reader.ReadByte() != 3)
        {
            throw new InvalidDataException("Expected Material asset type (3).");
        }

        string name = reader.ReadString();
        var shading = (MaterialShadingModel)reader.ReadInt32();
        string? shader = reader.ReadBoolean() ? reader.ReadString() : null;
        Guid? surfaceContractId = null;
        Guid? surfaceId = null;
        if (version >= 3 && reader.ReadBoolean())
        {
            surfaceContractId = new Guid(ReadExactBytes(reader, 16));
            surfaceId = new Guid(ReadExactBytes(reader, 16));
        }
        int surfaceLayoutVersion = version >= 4 ? reader.ReadInt32() : 1;
        if (surfaceLayoutVersion < 1)
        {
            throw new InvalidDataException(
                $"Material field 'surface.layoutVersion' must be at least 1, but was {surfaceLayoutVersion}.");
        }

        var blend = (MaterialBlendMode)reader.ReadInt32();
        MaterialCullMode? cull = reader.ReadBoolean() ? (MaterialCullMode)reader.ReadInt32() : null;
        bool doubleSided = reader.ReadBoolean();
        float cutoff = reader.ReadSingle();
        int featureCount = ReadParameterCount(reader);
        var features = new string[featureCount];
        for (int i = 0; i < featureCount; i++)
        {
            features[i] = reader.ReadString();
        }

        var material = new AibouMaterial
        {
            Name = name,
            ShadingModel = shading,
            ShaderTemplate = shader,
            ShaderSurfaceContractId = surfaceContractId,
            ShaderSurfaceId = surfaceId,
            ShaderSurfaceLayoutVersion = surfaceLayoutVersion,
            BlendMode = blend,
            CullMode = cull,
            DoubleSided = doubleSided,
            AlphaCutoff = cutoff,
            FeatureOverrides = featureCount > 0 ? features : null
        };
        int scalarCount = ReadParameterCount(reader);
        for (int i = 0; i < scalarCount; i++)
        {
            material.SetScalar(reader.ReadString(), reader.ReadSingle());
        }

        int vectorCount = ReadParameterCount(reader);
        for (int i = 0; i < vectorCount; i++)
        {
            material.SetVector(reader.ReadString(), new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
        }

        int textureCount = ReadParameterCount(reader);
        for (int i = 0; i < textureCount; i++)
        {
            material.SetTexture(reader.ReadString(), new AssetHandle<AibouTexture>(reader.ReadUInt32()));
        }

        return material;
    }

    private static byte[] ReadExactBytes(BinaryReader reader, int count)
    {
        byte[] bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
        {
            throw new EndOfStreamException("Material shader surface identity is truncated.");
        }

        return bytes;
    }

    private static int ReadParameterCount(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > 100_000)
        {
            throw new InvalidDataException("Invalid material parameter count.");
        }

        return count;
    }

    /// <summary>Writes a skeleton including duplicate joint pose bindings.</summary>
    /// <param name="stream">Destination binary stream.</param>
    /// <param name="skeleton">Skeleton to serialize.</param>
    public static void WriteSkeleton(Stream stream, AibouSkeleton skeleton)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(CurrentSchemaVersion);
        writer.Write((byte)2);
        writer.Write(skeleton.Name);
        writer.Write(skeleton.HeadBoneIndex);
        writer.Write(skeleton.Joints.Length);
        foreach (SkeletonJoint joint in skeleton.Joints)
        {
            writer.Write(joint.Name);
            writer.Write(joint.ParentIndex);
            writer.Write(joint.PrimaryJointIndex);
            writer.Write(joint.HumanoidBoneName is not null);
            if (joint.HumanoidBoneName is not null)
            {
                writer.Write(joint.HumanoidBoneName);
            }

            Matrix4x4 inverseBind = joint.InverseBindMatrix;
            writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref inverseBind, 1)));
            Matrix4x4 local = joint.RestLocalTransform.ToMatrix();
            writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref local, 1)));
        }
    }

    /// <summary>Reads a version-one skeleton asset.</summary>
    /// <param name="stream">Source binary stream.</param>
    /// <returns>The reconstructed skeleton.</returns>
    public static AibouSkeleton ReadSkeleton(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Invalid .aiboubin magic header.");
        }

        ushort version = reader.ReadUInt16();
        if (version is < MinimumSupportedSchemaVersion or > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported .aiboubin schema version {version}.");
        }

        if (reader.ReadByte() != 2)
        {
            throw new InvalidDataException("Expected Skeleton asset type (2).");
        }

        string name = reader.ReadString();
        int headBoneIndex = reader.ReadInt32();
        int count = reader.ReadInt32();
        if (count < 0 || count > 100_000)
        {
            throw new InvalidDataException("Invalid skeleton joint count.");
        }

        var joints = new SkeletonJoint[count];
        for (int i = 0; i < count; i++)
        {
            string jointName = reader.ReadString();
            int parent = reader.ReadInt32();
            int primary = reader.ReadInt32();
            string? humanoid = reader.ReadBoolean() ? reader.ReadString() : null;
            Matrix4x4 inverseBind = default;
            Matrix4x4 local = default;
            reader.ReadExactly(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref inverseBind, 1)));
            reader.ReadExactly(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref local, 1)));
            if (!Matrix4x4.Decompose(local, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
            {
                throw new InvalidDataException($"Joint '{jointName}' has a non-decomposable transform.");
            }

            joints[i] = new SkeletonJoint
            {
                Name = jointName,
                ParentIndex = parent,
                PrimaryJointIndex = primary,
                HumanoidBoneName = humanoid,
                InverseBindMatrix = inverseBind,
                RestLocalTransform = new Transform(translation, rotation, scale)
            };
        }
        return new AibouSkeleton { Name = name, HeadBoneIndex = headBoneIndex, Joints = joints };
    }

    /// <summary>Encodes a mesh record into the binary content stream.</summary>
    public static void WriteMesh(Stream stream, AibouMesh mesh)
    {
        mesh.ValidateSkinInfluences();
        using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write(Magic);
        bw.Write(CurrentSchemaVersion);
        bw.Write((byte)1); // AssetType.Mesh
        bw.Write(mesh.Name);
        bw.Write(mesh.Bounds.Min.X);
        bw.Write(mesh.Bounds.Min.Y);
        bw.Write(mesh.Bounds.Min.Z);
        bw.Write(mesh.Bounds.Max.X);
        bw.Write(mesh.Bounds.Max.Y);
        bw.Write(mesh.Bounds.Max.Z);

        bw.Write(mesh.Vertices.Length);
        bw.Write(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));

        bw.Write(mesh.Indices.Length);
        bw.Write(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));

        bw.Write(mesh.Lods.Length);
        foreach (var lod in mesh.Lods)
        {
            bw.Write(lod.LodIndex);
            bw.Write(lod.MaxScreenSpaceError);
            bw.Write(lod.IndexOffset);
            bw.Write(lod.IndexCount);
            bw.Write(lod.Meshlets.Length);
            bw.Write(MemoryMarshal.AsBytes(lod.Meshlets.AsSpan()));
        }
        bw.Write(mesh.HeadBoneIndex);
        bw.Write(mesh.MorphTargets.Length);
        foreach (AibouMorphTarget morph in mesh.MorphTargets)
        {
            bw.Write(morph.Name);
            bw.Write(morph.PositionDeltas.Length);
            bw.Write(MemoryMarshal.AsBytes(morph.PositionDeltas.AsSpan()));
            bw.Write(morph.NormalDeltas.Length);
            bw.Write(MemoryMarshal.AsBytes(morph.NormalDeltas.AsSpan()));
        }
        bw.Write(mesh.SmoothedNormals.Length);
        bw.Write(MemoryMarshal.AsBytes(mesh.SmoothedNormals.AsSpan()));
        bw.Write(SkinInfluenceExtensionMagic);
        bw.Write(mesh.SkinInfluenceRanges.Length);
        bw.Write(MemoryMarshal.AsBytes(mesh.SkinInfluenceRanges.AsSpan()));
        bw.Write(mesh.SkinInfluences.Length);
        bw.Write(MemoryMarshal.AsBytes(mesh.SkinInfluences.AsSpan()));
    }

    /// <summary>Decodes a mesh record from the binary content stream.</summary>
    public static AibouMesh ReadMesh(Stream stream)
    {
        using var br = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        uint magic = br.ReadUInt32();
        if (magic != Magic)
        {
            throw new InvalidDataException("Invalid .aiboubin magic header.");
        }

        ushort version = br.ReadUInt16();
        if (version is < MinimumSupportedSchemaVersion or > CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported .aiboubin schema version {version}.");
        }

        byte type = br.ReadByte();
        if (type != 1)
        {
            throw new InvalidDataException($"Expected Mesh asset type (1), got {type}.");
        }

        string name = br.ReadString();
        var min = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        var max = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        int vCount = ReadArrayCount<AibouVertex>(br, "vertex");
        var vertices = new AibouVertex[vCount];
        br.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));

        int iCount = ReadArrayCount<uint>(br, "index");
        var indices = new uint[iCount];
        br.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));

        int lodCount = ReadParameterCount(br);
        var lods = new MeshLod[lodCount];
        for (int i = 0; i < lodCount; i++)
        {
            int lodIndex = br.ReadInt32();
            float sse = br.ReadSingle();
            uint offset = br.ReadUInt32();
            uint count = br.ReadUInt32();
            int mCount = ReadArrayCount<MeshletCluster>(br, "meshlet");
            var meshlets = new MeshletCluster[mCount];
            if (mCount > 0)
            {
                br.ReadExactly(MemoryMarshal.AsBytes(meshlets.AsSpan()));
            }
            lods[i] = new MeshLod
            {
                LodIndex = lodIndex,
                MaxScreenSpaceError = sse,
                IndexOffset = offset,
                IndexCount = count,
                Meshlets = meshlets
            };
        }
        int headBoneIndex = br.ReadInt32();
        int morphCount = ReadParameterCount(br);
        var morphTargets = new AibouMorphTarget[morphCount];
        for (int i = 0; i < morphCount; i++)
        {
            string morphName = br.ReadString();
            int positionCount = ReadArrayCount<Vector3>(br, "morph position");
            var positions = new Vector3[positionCount];
            br.ReadExactly(MemoryMarshal.AsBytes(positions.AsSpan()));
            int normalCount = ReadArrayCount<Vector3>(br, "morph normal");
            var normals = new Vector3[normalCount];
            br.ReadExactly(MemoryMarshal.AsBytes(normals.AsSpan()));
            morphTargets[i] = new AibouMorphTarget
            {
                Name = morphName,
                PositionDeltas = positions,
                NormalDeltas = normals
            };
        }
        int smoothedNormalCount = ReadArrayCount<Vector3>(br, "smoothed normal");
        var smoothedNormals = new Vector3[smoothedNormalCount];
        br.ReadExactly(MemoryMarshal.AsBytes(smoothedNormals.AsSpan()));
        AibouSkinInfluenceRange[] influenceRanges = [];
        AibouSkinInfluence[] skinInfluences = [];
        int firstExtensionByte = stream.ReadByte();
        if (firstExtensionByte >= 0)
        {
            uint extensionMagic = (uint)firstExtensionByte
                | (uint)br.ReadByte() << 8
                | (uint)br.ReadByte() << 16
                | (uint)br.ReadByte() << 24;
            if (extensionMagic != SkinInfluenceExtensionMagic)
            {
                throw new InvalidDataException("Invalid mesh skin influence extension.");
            }
            int rangeCount = ReadArrayCount<AibouSkinInfluenceRange>(br, "skin influence range");
            influenceRanges = new AibouSkinInfluenceRange[rangeCount];
            br.ReadExactly(MemoryMarshal.AsBytes(influenceRanges.AsSpan()));
            int influenceCount = ReadArrayCount<AibouSkinInfluence>(br, "skin influence");
            skinInfluences = new AibouSkinInfluence[influenceCount];
            br.ReadExactly(MemoryMarshal.AsBytes(skinInfluences.AsSpan()));
            if (rangeCount != 0 && rangeCount != vCount)
            {
                throw new InvalidDataException("Skin influence ranges must be empty or match the vertex count.");
            }
            foreach (AibouSkinInfluenceRange range in influenceRanges)
            {
                if (range.Offset > (uint)influenceCount || range.Count > (uint)influenceCount - range.Offset)
                {
                    throw new InvalidDataException("Skin influence range exceeds the influence array.");
                }
            }
        }
        if (stream.CanSeek && stream.Position != stream.Length)
        {
            throw new InvalidDataException("Cooked mesh contains trailing bytes.");
        }

        var mesh = new AibouMesh
        {
            HeadBoneIndex = headBoneIndex,
            Name = name,
            Vertices = vertices,
            SkinInfluenceRanges = influenceRanges,
            SkinInfluences = skinInfluences,
            Indices = indices,
            Lods = lods,
            MorphTargets = morphTargets,
            SmoothedNormals = smoothedNormals,
            Bounds = new BoundingBox(min, max)
        };
        mesh.ValidateSkinInfluences();
        return mesh;
    }

    /// <summary>Writes an imported model package as one cooked .aiboubin asset.</summary>
    public static void WriteModelPackage(Stream stream, AibouModelPackage package)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(package);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        WriteHeader(writer, 4);
        writer.Write(package.Name);
        writer.Write(package.Meshes.Count);
        foreach (AibouMesh mesh in package.Meshes)
        {
            using var nested = new MemoryStream();
            WriteMesh(nested, mesh);
            writer.Write(checked((int)nested.Length));
            writer.Write(nested.GetBuffer().AsSpan(0, checked((int)nested.Length)));
        }

        writer.Write(package.MeshMaterialIndices.Count);
        foreach (int index in package.MeshMaterialIndices)
        {
            writer.Write(index);
        }

        writer.Write(package.Nodes.Count);
        foreach (ModelNode node in package.Nodes)
        {
            writer.Write(node.Name);
            writer.Write(node.ParentIndex);
            WriteVector3(writer, node.LocalTransform.Position);
            WriteQuaternion(writer, node.LocalTransform.Rotation);
            WriteVector3(writer, node.LocalTransform.Scale);
            writer.Write(node.FirstPrimitive);
            writer.Write(node.PrimitiveCount);
        }

        writer.Write(package.Materials.Count);
        foreach (AibouMaterial material in package.Materials)
        {
            using var nested = new MemoryStream();
            WriteMaterial(nested, material);
            writer.Write(checked((int)nested.Length));
            writer.Write(nested.GetBuffer().AsSpan(0, checked((int)nested.Length)));
        }

        writer.Write(package.MaterialTextureIndices.Count);
        foreach (Dictionary<string, int> textures in package.MaterialTextureIndices)
        {
            KeyValuePair<string, int>[] ordered = textures.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray();
            writer.Write(ordered.Length);
            foreach ((string name, int index) in ordered)
            {
                writer.Write(name);
                writer.Write(index);
            }
        }

        writer.Write(package.Textures.Count);
        foreach (AibouTexture texture in package.Textures)
        {
            writer.Write(texture.Name);
            writer.Write(texture.Width);
            writer.Write(texture.Height);
            writer.Write((byte)texture.Format);
            writer.Write(texture.IsSrgb);
            writer.Write(texture.GenerateMips);
            writer.Write(texture.AlphaCoverageCutoff);
            writer.Write(texture.PreserveAlphaCoverage);
            writer.Write(texture.MipLevels.Length);
            foreach (AibouTextureMip mip in texture.MipLevels)
            {
                writer.Write(mip.Width);
                writer.Write(mip.Height);
                writer.Write(mip.Data.Length);
                writer.Write(mip.Data);
            }

            writer.Write(texture.RgbaPixels.Length);
            writer.Write(texture.RgbaPixels);
        }

        writer.Write(package.Skeleton is not null);
        if (package.Skeleton is not null)
        {
            using var nested = new MemoryStream();
            WriteSkeleton(nested, package.Skeleton);
            writer.Write(checked((int)nested.Length));
            writer.Write(nested.GetBuffer().AsSpan(0, checked((int)nested.Length)));
        }

        writer.Write(package.Animations.Count);
        foreach (AibouAnimationClip animation in package.Animations)
        {
            writer.Write(animation.Name);
            writer.Write(animation.DurationSeconds);
            writer.Write(animation.JointChannels.Length);
            foreach (JointAnimationChannel channel in animation.JointChannels)
            {
                writer.Write(channel.JointIndex);
                WriteSingles(writer, channel.Times);
                WriteVector3Array(writer, channel.Translations);
                WriteQuaternionArray(writer, channel.Rotations);
                WriteVector3Array(writer, channel.Scales);
            }

            writer.Write(animation.MorphChannels.Length);
            foreach (MorphAnimationChannel channel in animation.MorphChannels)
            {
                writer.Write(channel.MorphTargetIndex);
                WriteSingles(writer, channel.Times);
                WriteSingles(writer, channel.Weights);
            }
        }

        WriteAvatar(writer, package.Avatar);
    }

    /// <summary>Reads a cooked model package without invoking a source-format importer.</summary>
    public static AibouModelPackage ReadModelPackage(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        ReadHeader(reader, 4);
        var package = new AibouModelPackage { Name = reader.ReadString() };
        int meshCount = ReadParameterCount(reader);
        for (int i = 0; i < meshCount; i++)
        {
            using MemoryStream nested = ReadNestedStream(reader);
            package.Meshes.Add(ReadMesh(nested));
        }

        int materialIndexCount = ReadParameterCount(reader);
        for (int i = 0; i < materialIndexCount; i++)
        {
            package.MeshMaterialIndices.Add(reader.ReadInt32());
        }

        int nodeCount = ReadParameterCount(reader);
        for (int i = 0; i < nodeCount; i++)
        {
            string name = reader.ReadString();
            int parent = reader.ReadInt32();
            var position = ReadVector3(reader);
            var rotation = ReadQuaternion(reader);
            var scale = ReadVector3(reader);
            package.Nodes.Add(new ModelNode(
                name,
                parent,
                new Transform(position, rotation, scale),
                reader.ReadInt32(),
                reader.ReadInt32()));
        }

        int materialCount = ReadParameterCount(reader);
        for (int i = 0; i < materialCount; i++)
        {
            using MemoryStream nested = ReadNestedStream(reader);
            package.Materials.Add(ReadMaterial(nested));
        }

        int materialTextureCount = ReadParameterCount(reader);
        for (int i = 0; i < materialTextureCount; i++)
        {
            int textureCount = ReadParameterCount(reader);
            var textures = new Dictionary<string, int>(textureCount, StringComparer.OrdinalIgnoreCase);
            for (int textureIndex = 0; textureIndex < textureCount; textureIndex++)
            {
                textures.Add(reader.ReadString(), reader.ReadInt32());
            }

            package.MaterialTextureIndices.Add(textures);
        }

        int textureCountTotal = ReadParameterCount(reader);
        for (int i = 0; i < textureCountTotal; i++)
        {
            string name = reader.ReadString();
            uint width = reader.ReadUInt32();
            uint height = reader.ReadUInt32();
            AibouTextureFormat format = (AibouTextureFormat)reader.ReadByte();
            bool srgb = reader.ReadBoolean();
            bool generateMips = reader.ReadBoolean();
            float cutoff = reader.ReadSingle();
            bool preserveCoverage = reader.ReadBoolean();
            int mipCount = ReadParameterCount(reader);
            var mips = new AibouTextureMip[mipCount];
            for (int mip = 0; mip < mipCount; mip++)
            {
                uint mipWidth = reader.ReadUInt32();
                uint mipHeight = reader.ReadUInt32();
                int length = ReadByteLength(reader);
                mips[mip] = new AibouTextureMip
                {
                    Width = mipWidth,
                    Height = mipHeight,
                    Data = reader.ReadBytes(length)
                };
                if (mips[mip].Data.Length != length)
                {
                    throw new EndOfStreamException("Truncated model texture mip payload.");
                }
            }

            int rgbaLength = ReadByteLength(reader);
            byte[] rgbaPixels = reader.ReadBytes(rgbaLength);
            if (rgbaPixels.Length != rgbaLength)
            {
                throw new EndOfStreamException("Truncated model texture pixel payload.");
            }

            package.Textures.Add(new AibouTexture
            {
                Name = name,
                Width = width,
                Height = height,
                Format = format,
                IsSrgb = srgb,
                GenerateMips = generateMips,
                AlphaCoverageCutoff = cutoff,
                PreserveAlphaCoverage = preserveCoverage,
                MipLevels = mips,
                RgbaPixels = rgbaPixels
            });
        }

        if (reader.ReadBoolean())
        {
            using MemoryStream nested = ReadNestedStream(reader);
            package.Skeleton = ReadSkeleton(nested);
        }

        int animationCount = ReadParameterCount(reader);
        for (int i = 0; i < animationCount; i++)
        {
            string name = reader.ReadString();
            float duration = reader.ReadSingle();
            int jointChannelCount = ReadParameterCount(reader);
            var jointChannels = new JointAnimationChannel[jointChannelCount];
            for (int channelIndex = 0; channelIndex < jointChannelCount; channelIndex++)
            {
                jointChannels[channelIndex] = new JointAnimationChannel
                {
                    JointIndex = reader.ReadInt32(),
                    Times = ReadSingles(reader),
                    Translations = ReadVector3Array(reader),
                    Rotations = ReadQuaternionArray(reader),
                    Scales = ReadVector3Array(reader)
                };
            }

            int morphChannelCount = ReadParameterCount(reader);
            var morphChannels = new MorphAnimationChannel[morphChannelCount];
            for (int channelIndex = 0; channelIndex < morphChannelCount; channelIndex++)
            {
                morphChannels[channelIndex] = new MorphAnimationChannel
                {
                    MorphTargetIndex = reader.ReadInt32(),
                    Times = ReadSingles(reader),
                    Weights = ReadSingles(reader)
                };
            }

            package.Animations.Add(new AibouAnimationClip
            {
                Name = name,
                DurationSeconds = duration,
                JointChannels = jointChannels,
                MorphChannels = morphChannels
            });
        }

        package.Avatar = ReadAvatar(reader);

        if (stream.CanSeek && stream.Position != stream.Length)
        {
            throw new InvalidDataException("Cooked model package contains trailing bytes.");
        }

        return package;
    }

    private static void WriteHeader(BinaryWriter writer, byte assetType)
    {
        writer.Write(Magic);
        writer.Write(CurrentSchemaVersion);
        writer.Write(assetType);
    }

    private static void ReadHeader(BinaryReader reader, byte expectedType)
    {
        uint magic = reader.ReadUInt32();
        ushort version = reader.ReadUInt16();
        byte type = reader.ReadByte();
        if (magic != Magic || version is < MinimumSupportedSchemaVersion or > CurrentSchemaVersion ||
            type != expectedType)
        {
            throw new InvalidDataException("Invalid or unsupported .aiboubin asset header.");
        }
    }

    private static MemoryStream ReadNestedStream(BinaryReader reader)
    {
        int length = ReadByteLength(reader);
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException("Truncated nested cooked asset.");
        }

        return new MemoryStream(bytes, writable: false);
    }

    private static int ReadByteLength(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > 1_000_000_000)
        {
            throw new InvalidDataException("Invalid cooked byte payload length.");
        }

        EnsureRemainingBytes(reader, length, "cooked byte payload");
        return length;
    }

    private static int ReadArrayCount<T>(BinaryReader reader, string label) where T : unmanaged
    {
        int count = reader.ReadInt32();
        long byteLength = (long)count * Unsafe.SizeOf<T>();
        if (count < 0 || byteLength > 1_000_000_000)
        {
            throw new InvalidDataException($"Invalid cooked {label} count.");
        }

        EnsureRemainingBytes(reader, byteLength, label);
        return count;
    }

    private static void EnsureRemainingBytes(BinaryReader reader, long required, string label)
    {
        Stream stream = reader.BaseStream;
        if (stream.CanSeek && required > stream.Length - stream.Position)
        {
            throw new InvalidDataException($"Truncated cooked {label} data.");
        }
    }

    private static void WriteVector3(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void WriteQuaternion(BinaryWriter writer, Quaternion value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
        writer.Write(value.W);
    }

    private static Quaternion ReadQuaternion(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void WriteSingles(BinaryWriter writer, float[] values)
    {
        writer.Write(values.Length);
        foreach (float value in values)
        {
            writer.Write(value);
        }
    }

    private static float[] ReadSingles(BinaryReader reader)
    {
        int count = ReadParameterCount(reader);
        var values = new float[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = reader.ReadSingle();
        }

        return values;
    }

    private static void WriteVector3Array(BinaryWriter writer, Vector3[]? values)
    {
        writer.Write(values is not null);
        if (values is null)
        {
            return;
        }

        writer.Write(values.Length);
        foreach (Vector3 value in values)
        {
            WriteVector3(writer, value);
        }
    }

    private static Vector3[]? ReadVector3Array(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
        {
            return null;
        }

        int count = ReadParameterCount(reader);
        var values = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = ReadVector3(reader);
        }

        return values;
    }

    private static void WriteQuaternionArray(BinaryWriter writer, Quaternion[]? values)
    {
        writer.Write(values is not null);
        if (values is null)
        {
            return;
        }

        writer.Write(values.Length);
        foreach (Quaternion value in values)
        {
            WriteQuaternion(writer, value);
        }
    }

    private static Quaternion[]? ReadQuaternionArray(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
        {
            return null;
        }

        int count = ReadParameterCount(reader);
        var values = new Quaternion[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = ReadQuaternion(reader);
        }

        return values;
    }
}
