using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.ComponentModel;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.Serialization;

/// <summary>
/// Reads and writes versioned binary runtime mesh assets (<c>.aiboubin</c>) for offline asset cooking and fast runtime loading.
/// </summary>
public static class AibouBinaryCodec
{
    private const uint Magic = 0x55424941; // "AIBU"
    private const byte GeneratedComponentAssetType = 127;
    /// <summary>The constant current schema version value.</summary>
    public const ushort CurrentSchemaVersion = 1;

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
        if (version != CurrentSchemaVersion)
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
    /// Writes a named-parameter material asset in schema version one.
    /// </summary>
    /// <param name="stream">Destination binary stream.</param>
    /// <param name="material">Material to serialize.</param>
    public static void WriteMaterial(Stream stream, AibouMaterial material)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(CurrentSchemaVersion);
        writer.Write((byte)3);
        writer.Write(material.Name);
        writer.Write((int)material.ShadingModel);
        writer.Write(material.ShaderTemplate is not null);
        if (material.ShaderTemplate is not null)
        {
            writer.Write(material.ShaderTemplate);
        }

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
    /// Reads a named-parameter material asset in schema version one.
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
        if (version != CurrentSchemaVersion)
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
        if (version != CurrentSchemaVersion)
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
        if (version != CurrentSchemaVersion)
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

        int vCount = br.ReadInt32();
        var vertices = new AibouVertex[vCount];
        br.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));

        int iCount = br.ReadInt32();
        var indices = new uint[iCount];
        br.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));

        int lodCount = br.ReadInt32();
        var lods = new MeshLod[lodCount];
        for (int i = 0; i < lodCount; i++)
        {
            int lodIndex = br.ReadInt32();
            float sse = br.ReadSingle();
            uint offset = br.ReadUInt32();
            uint count = br.ReadUInt32();
            int mCount = br.ReadInt32();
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

        return new AibouMesh
        {
            HeadBoneIndex = headBoneIndex,
            Name = name,
            Vertices = vertices,
            Indices = indices,
            Lods = lods,
            Bounds = new BoundingBox(min, max)
        };
    }
}
