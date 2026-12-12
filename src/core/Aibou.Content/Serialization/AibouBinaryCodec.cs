using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.Serialization;

/// <summary>
/// Reads and writes versioned binary runtime mesh assets (<c>.aiboubin</c>) for offline asset cooking and fast runtime loading.
/// </summary>
public static class AibouBinaryCodec
{
    private const uint Magic = 0x55424941; // "AIBU"
    public const ushort CurrentSchemaVersion = 2;

    public static void WriteMesh(Stream stream, AibouMesh mesh)
    {
        using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write(Magic);
        bw.Write(CurrentSchemaVersion);
        bw.Write((byte)1); // AssetType.Mesh
        bw.Write(mesh.Name);
        bw.Write(mesh.Bounds.Min.X); bw.Write(mesh.Bounds.Min.Y); bw.Write(mesh.Bounds.Min.Z);
        bw.Write(mesh.Bounds.Max.X); bw.Write(mesh.Bounds.Max.Y); bw.Write(mesh.Bounds.Max.Z);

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

    public static AibouMesh ReadMesh(Stream stream)
    {
        using var br = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        uint magic = br.ReadUInt32();
        if (magic != Magic) throw new InvalidDataException("Invalid .aiboubin magic header.");
        ushort version = br.ReadUInt16();
        if (version != 1 && version != CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported .aiboubin schema version {version}.");
        byte type = br.ReadByte();
        if (type != 1) throw new InvalidDataException($"Expected Mesh asset type (1), got {type}.");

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
        int headBoneIndex = version >= 2 ? br.ReadInt32() : -1;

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
