using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Aibou.Content.Assets;

namespace Aibou.Modeling;

/// <summary>Local authoring cache for generated geometry. Include all dependencies in each part's revision.</summary>
public sealed class PartCache(string directory, bool preview = false)
{
    /// <summary>Number of misses rebuilt during this session.</summary>
    public int Built { get; private set; }
    /// <summary>Number of hits loaded during this session.</summary>
    public int Reused { get; private set; }
    /// <summary>Reduces tessellation in preview mode.</summary>
    public int Steps(int count) => preview ? Math.Max(3, count / 2) : count;
    /// <summary>Increases sampling pitch in preview mode.</summary>
    public double Cell(double size) => preview ? size * 2 : size;

    /// <summary>Returns a new, mutable mesh. The cache stores vertex/index streams, not imported morph targets.</summary>
    public AibouMesh Part(string name, string revision, Func<AibouMesh> build, bool refresh = false)
    {
        Directory.CreateDirectory(directory);
        string key = $"2:{preview}:{name}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        byte[] stamp = SHA256.HashData(Encoding.UTF8.GetBytes($"{typeof(Forms).Module.ModuleVersionId}:{revision}"));
        string path = Path.Combine(directory, hash + ".mesh");
        if (!refresh && File.Exists(path))
        {
            using BinaryReader input = new(File.OpenRead(path));
            if (input.BaseStream.Length >= stamp.Length + 8 && input.ReadBytes(stamp.Length).AsSpan().SequenceEqual(stamp))
            {
                int nv = input.ReadInt32();
                int ni = input.ReadInt32();
                long bytes = input.BaseStream.Length - input.BaseStream.Position;
                if (nv >= 0 && ni >= 0 && bytes == (long)nv * Marshal.SizeOf<AibouVertex>() + 4L * ni)
                {
                    AibouVertex[] vertices = new AibouVertex[nv];
                    uint[] indices = new uint[ni];
                    input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));
                    input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));
                    Reused++;
                    return Forms.Mesh(name, vertices, indices);
                }
            }
        }
        AibouMesh mesh = build();
        string staging = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (BinaryWriter output = new(File.Create(staging)))
            {
                output.Write(stamp);
                output.Write(mesh.Vertices.Length);
                output.Write(mesh.Indices.Length);
                output.Write(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));
                output.Write(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));
            }
            File.Move(staging, path, true);
        }
        finally
        {
            File.Delete(staging);
        }
        Built++;
        return Forms.Mesh(name, mesh.Vertices, mesh.Indices);
    }
}
