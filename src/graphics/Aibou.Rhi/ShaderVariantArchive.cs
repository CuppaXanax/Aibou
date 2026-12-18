using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

/// <summary>Captures shader variants or resolves them strictly from a versioned, backend-specific package.</summary>
public sealed class ShaderVariantArchive : IShaderCompiler
{
    private const uint Magic = 0x31534841; // AHS1
    private readonly string _format;
    private readonly IShaderCompiler? _compiler;
    private readonly SortedDictionary<string, string> _manifest = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _missingVariants = new(StringComparer.Ordinal);
    private readonly bool _verificationMode;

    private ShaderVariantArchive(string format, IShaderCompiler? compiler, bool verificationMode = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        _format = format;
        _compiler = compiler;
        _verificationMode = verificationMode;
    }

    /// <summary>Records all requested variants, including hits in the underlying compiler's development cache.</summary>
    public static ShaderVariantArchive Capture(string format, IShaderCompiler compiler)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        return new(format, compiler);
    }

    /// <summary>Gets whether this archive records missing lookups without using a compiler fallback.</summary>
    public bool IsVerificationMode => _verificationMode;

    /// <summary>Gets the sorted identities requested but absent from this archive.</summary>
    public IReadOnlyList<string> MissingVariants => Array.AsReadOnly(_missingVariants.ToArray());

    /// <summary>Throws one actionable error after a verification run if any requested variants were absent.</summary>
    public void ThrowIfMissingVariants()
    {
        if (_missingVariants.Count == 0)
        {
            return;
        }

        var message = new StringBuilder();
        message.Append("Shader archive verification failed: ")
            .Append(_missingVariants.Count.ToString(CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(_format)
            .AppendLine(" variant(s) are missing:");
        foreach (string variant in _missingVariants)
        {
            message.Append("  - ").AppendLine(variant);
        }
        message.Append("Declare each variant in the cooked ShaderSet (material/pass/capability tier or an explicit extra permutation) and republish.");
        throw new InvalidOperationException(message.ToString());
    }

    /// <summary>Resolves a direct request by its exact source, sorted defines, entry point, stage and profile.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        writer.Write(request.Source);
        writer.Write(request.EntryPoint);
        writer.Write((byte)request.Stage);
        writer.Write(request.TargetProfile);
        if (request.Defines != null)
        {
            foreach (var pair in request.Defines.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value ?? string.Empty);
            }
        }

        string key = Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
        return Resolve($"source:{request.Name}:{key}", () => request);
    }

    /// <summary>Looks up a stable permutation identity before invoking its source preprocessor.</summary>
    public ShaderCompileResult Resolve(string variant, Func<ShaderCompileRequest> prepare)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentNullException.ThrowIfNull(prepare);
        if (_manifest.TryGetValue(variant, out string? hash))
        {
            return new(_blobs[hash], hash, FromCache: true);
        }

        if (_compiler is null)
        {
            if (_verificationMode)
            {
                _missingVariants.Add(variant);
                return new(Array.Empty<byte>(), variant, FromCache: false);
            }
            throw new InvalidOperationException($"Missing packaged {_format} shader '{variant}'. Include it in warmup and republish.");
        }

        var result = _compiler.Compile(prepare());
        hash = Convert.ToHexString(SHA256.HashData(result.Bytecode));
        _blobs.TryAdd(hash, result.Bytecode);
        _manifest.Add(variant, hash);
        return new(_blobs[hash], hash, result.FromCache);
    }

    /// <summary>Writes a canonical manifest and one copy of each distinct bytecode or flattened WGSL module.</summary>
    public byte[] ToArray()
    {
        if (_manifest.Count == 0)
        {
            throw new InvalidOperationException("No shader variants captured.");
        }

        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(_format);
        writer.Write(_blobs.Count);
        foreach (var blob in _blobs.Values)
        {
            writer.Write(blob.Length);
            writer.Write(blob);
        }
        writer.Write(_manifest.Count);
        foreach (var pair in _manifest)
        {
            writer.Write(pair.Key);
            writer.Write(pair.Value);
        }
        writer.Write(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
        return data.ToArray();
    }

    /// <summary>Opens a verified archive with no compiler fallback or filesystem dependency.</summary>
    public static ShaderVariantArchive Open(string format, byte[] data)
        => OpenCore(format, data, verificationMode: false);

    /// <summary>Opens a verified archive and records missing lookups for a later aggregate verification report.</summary>
    public static ShaderVariantArchive OpenForVerification(string format, byte[] data)
        => OpenCore(format, data, verificationMode: true);

    private static ShaderVariantArchive OpenCore(string format, byte[] data, bool verificationMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(data);
        int length = data.Length - SHA256.HashSizeInBytes;
        if (length < 4 || !data.AsSpan(length).SequenceEqual(SHA256.HashData(data.AsSpan(0, length))))
        {
            throw new InvalidDataException("Invalid shader archive checksum.");
        }

        using var stream = new MemoryStream(data, 0, length, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != Magic || reader.ReadString() != format)
        {
            throw new InvalidDataException($"Expected an AHS1 {format} archive.");
        }

        var archive = new ShaderVariantArchive(format, null, verificationMode);
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            int size = reader.ReadInt32();
            if (size <= 0 || size > stream.Length - stream.Position)
            {
                throw new InvalidDataException("Invalid shader module size.");
            }

            byte[] blob = reader.ReadBytes(size);
            archive._blobs.Add(Convert.ToHexString(SHA256.HashData(blob)), blob);
        }
        int entries = reader.ReadInt32();
        for (int i = 0; i < entries; i++)
        {
            string name = reader.ReadString();
            string hash = reader.ReadString();
            if (!archive._blobs.ContainsKey(hash) || !archive._manifest.TryAdd(name, hash))
            {
                throw new InvalidDataException("Invalid shader manifest entry.");
            }
        }
        if (entries <= 0 || stream.Position != length)
        {
            throw new InvalidDataException("Invalid shader manifest.");
        }

        return archive;
    }
}
