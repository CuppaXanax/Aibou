using System.Security.Cryptography;
using System.Text;
using Aibou.Content.Assets;
using Aibou.Content.Serialization;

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

    /// <summary>Returns a mutable mesh, preserving level ranges, meshlets and skinning data.</summary>
    public AibouMesh Part(string name, string revision, Func<AibouMesh> build, bool refresh = false)
    {
        Directory.CreateDirectory(directory);
        string key = $"3:{preview}:{name}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        byte[] stamp = SHA256.HashData(Encoding.UTF8.GetBytes($"{typeof(Forms).Module.ModuleVersionId}:{revision}"));
        string path = Path.Combine(directory, hash + ".mesh");
        if (!refresh && File.Exists(path))
        {
            using BinaryReader input = new(File.OpenRead(path));
            if (input.ReadBytes(stamp.Length).AsSpan().SequenceEqual(stamp) &&
                input.BaseStream.Length >= stamp.Length + 8 && input.ReadInt64() == input.BaseStream.Length)
            {
                AibouMesh cached = AibouBinaryCodec.ReadMesh(input.BaseStream);
                Reused++;
                return cached;
            }
        }
        AibouMesh mesh = build();
        string staging = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (BinaryWriter output = new(File.Create(staging)))
            {
                output.Write(stamp);
                output.Write(0L);
                AibouBinaryCodec.WriteMesh(output.BaseStream, mesh);
                output.BaseStream.Position = stamp.Length;
                output.Write(output.BaseStream.Length);
            }
            File.Move(staging, path, true);
        }
        finally
        {
            File.Delete(staging);
        }
        Built++;
        return mesh;
    }
}
