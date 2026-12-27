using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI;

/// <summary>Captures shader variants or resolves them strictly from a versioned, backend-specific package.</summary>
public sealed class ShaderVariantArchive : IShaderCompiler
{
    private const uint Magic = 0x31534841; // AHS1
    private const uint BundleMagic = 0x31424841; // AHB1
    private readonly string _format;
    private readonly IShaderCompiler? _compiler;
    private readonly ShaderVariantArchiveMetadata _metadata;
    private readonly SortedDictionary<string, string> _manifest = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sourceHashes = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    private ShaderVariantArchive(string format, IShaderCompiler? compiler, ShaderVariantArchiveMetadata metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(metadata);
        _format = format;
        _compiler = compiler;
        _metadata = metadata;
    }

    /// <summary>Gets the backend format identifier stored in the archive.</summary>
    public string Format => _format;

    /// <summary>Gets the canonical cook settings and tiers stored in this archive.</summary>
    public ShaderVariantArchiveMetadata Metadata => _metadata;

    /// <summary>Gets whether this archive was opened from cooked bytes and resolves without a compiler.</summary>
    public bool IsPackaged => _compiler is null;

    /// <summary>Records all requested variants, including hits in the underlying compiler's development cache.</summary>
    public static ShaderVariantArchive Capture(
        string format,
        IShaderCompiler compiler,
        ShaderVariantArchiveMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        return new(format, compiler, metadata ?? ShaderVariantArchiveMetadata.Empty);
    }

    /// <summary>Gets the sorted shader identities recorded in this archive.</summary>
    public IReadOnlyList<string> VariantIdentities => Array.AsReadOnly(_manifest.Keys.ToArray());

    /// <summary>Fails when runtime shader settings or capabilities differ from those recorded at cook time.</summary>
    public void VerifyRuntimeConfiguration(
        IReadOnlyDictionary<string, string> rendererOptions,
        ShaderVariantCapabilityTier runtimeTier)
    {
        ArgumentNullException.ThrowIfNull(rendererOptions);
        List<string> differences = [];
        SortedSet<string> optionNames = new(_metadata.RendererOptions.Keys, StringComparer.Ordinal);
        optionNames.UnionWith(rendererOptions.Keys);
        foreach (string name in optionNames)
        {
            bool cooked = _metadata.RendererOptions.TryGetValue(name, out string? cookedValue);
            bool runtime = rendererOptions.TryGetValue(name, out string? runtimeValue);
            if (cooked != runtime || !string.Equals(cookedValue, runtimeValue, StringComparison.Ordinal))
            {
                differences.Add(
                    $"  - {name}: cooked={(cooked ? cookedValue : "<missing>")}, runtime={(runtime ? runtimeValue : "<missing>")}");
            }
        }

        if (differences.Count != 0)
        {
            throw new InvalidOperationException(
                $"Shader archive configuration drift detected; runtime RendererOptions differ from the cooked settings in '{GetConfigurationDisplayPath()}':" +
                $"{Environment.NewLine}{string.Join(Environment.NewLine, differences)}" +
                $"{Environment.NewLine}Align the game's RendererOptions with this content asset, then recook and republish.");
        }

        if (!_metadata.Tiers.Any(tier =>
                (!runtimeTier.MeshShaders || tier.MeshShaders) &&
                (!runtimeTier.RayTracing || tier.RayTracing) &&
                (!runtimeTier.ShaderModel66 || tier.ShaderModel66)))
        {
            throw new InvalidOperationException(
                $"Shader archive capability coverage failed for runtime tier '{runtimeTier.Name}' " +
                $"(meshShaders={runtimeTier.MeshShaders}, rayTracing={runtimeTier.RayTracing}, shaderModel66={runtimeTier.ShaderModel66}); " +
                $"add a covering tier to '{GetConfigurationDisplayPath()}', then recook and republish.");
        }
    }

    /// <summary>Resolves a keyed request by program identity, or an unkeyed request by its compiler inputs.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ProgramKey is { } programKey)
        {
            programKey = BindProgramKeyToArchive(programKey);
            if (!string.Equals(programKey.TargetProfile, request.TargetProfile, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "The shader program key target profile must match the compile request target profile.",
                    nameof(request));
            }
            return Resolve(programKey, request.Stage, request.EntryPoint, request.Defines, () => request);
        }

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
        if (IsPackaged && _sourceHashes.TryGetValue(key, out string? hash))
        {
            return new(_blobs[hash], hash, FromCache: true);
        }
        return Resolve($"source:{request.Name}:{key}", () => request);
    }

    /// <summary>
    /// Resolves a program key before preparing source, allowing packaged lookup without source access or hashing.
    /// </summary>
    public ShaderCompileResult Resolve(
        ShaderProgramKey programKey,
        ShaderStage stage,
        string entryPoint,
        IReadOnlyDictionary<string, string>? defines,
        Func<ShaderCompileRequest> prepare)
    {
        ArgumentNullException.ThrowIfNull(programKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPoint);
        ArgumentNullException.ThrowIfNull(prepare);
        programKey = BindProgramKeyToArchive(programKey);

        string identity = programKey.GetStageIdentity(stage, entryPoint, defines);
        return Resolve(identity, () =>
        {
            ShaderCompileRequest request = prepare();
            if (request.ProgramKey is not { } preparedKey ||
                !string.Equals(BindProgramKeyToArchive(preparedKey).Identity, programKey.Identity, StringComparison.Ordinal) ||
                request.Stage != stage ||
                !string.Equals(request.EntryPoint, entryPoint, StringComparison.Ordinal) ||
                !string.Equals(request.TargetProfile, programKey.TargetProfile, StringComparison.Ordinal) ||
                !string.Equals(
                    BindProgramKeyToArchive(preparedKey).GetStageIdentity(request.Stage, request.EntryPoint, request.Defines),
                    identity,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The prepared shader compile request does not match its program key, stage, entry point, profile, or defines.");
            }
            return request;
        });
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
            throw new InvalidOperationException(
                $"Shader coverage failed: 1 {_format} variant(s) requested by the renderer are absent from the cooked archive:" +
                $"{Environment.NewLine}  - {variant}" +
                $"{Environment.NewLine}Include the active material and runtime profile switch, pass, and required capability tier in Content\\Shaders.aiboushaders, then recook and republish.");
        }

        var result = _compiler.Compile(prepare());
        hash = Convert.ToHexString(SHA256.HashData(result.Bytecode));
        _blobs.TryAdd(hash, result.Bytecode);
        _manifest.Add(variant, hash);
        return new(_blobs[hash], hash, result.FromCache);
    }

    private ShaderProgramKey BindProgramKeyToArchive(ShaderProgramKey programKey)
    {
        if (string.Equals(programKey.Target, "HLSL", StringComparison.Ordinal) &&
            (_format.Equals("dxil", StringComparison.OrdinalIgnoreCase) || _format.Equals("spirv", StringComparison.OrdinalIgnoreCase)))
        {
            return programKey.BindToTarget(_format);
        }
        if (!string.Equals(programKey.Target, _format, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Shader program key target '{programKey.Target}' does not match archive format '{_format}'.",
                nameof(programKey));
        }
        return programKey;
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
        writer.Write(_metadata.ConfigurationPath);
        writer.Write(_metadata.RendererOptions.Count);
        foreach ((string name, string value) in _metadata.RendererOptions.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            writer.Write(name);
            writer.Write(value);
        }
        writer.Write(_metadata.Tiers.Count);
        foreach (ShaderVariantCapabilityTier tier in _metadata.Tiers)
        {
            writer.Write(tier.Name);
            writer.Write(tier.MeshShaders);
            writer.Write(tier.RayTracing);
            writer.Write(tier.ShaderModel66);
        }
        writer.Write(_metadata.Fingerprint);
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

    /// <summary>Packages verified backend archives in format order. Single-format packages retain their AHS1 representation.</summary>
    public static byte[] Bundle(IReadOnlyDictionary<string, byte[]> archives)
    {
        ArgumentNullException.ThrowIfNull(archives);
        if (archives.Count == 0)
        {
            throw new ArgumentException("At least one shader archive is required.", nameof(archives));
        }

        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        writer.Write(BundleMagic);
        writer.Write(archives.Count);
        foreach ((string format, byte[] archive) in archives.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(format);
            ArgumentNullException.ThrowIfNull(archive);
            _ = OpenArchive(format, archive, 0, archive.Length, allowBundle: false);
            if (archives.Count == 1)
            {
                return archive;
            }
            writer.Write(format);
            writer.Write(archive.Length);
            writer.Write(archive);
        }
        writer.Write(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
        return data.ToArray();
    }

    /// <summary>Opens the requested format from a verified archive or bundle without compiler fallback.</summary>
    public static ShaderVariantArchive Open(string format, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(data);
        return OpenArchive(format, data, 0, data.Length, allowBundle: true);
    }

    private static ShaderVariantArchive OpenArchive(string format, byte[] data, int offset, int sizeInBytes, bool allowBundle)
    {
        int length = sizeInBytes - SHA256.HashSizeInBytes;
        if (length < 4 || !data.AsSpan(offset + length, SHA256.HashSizeInBytes).SequenceEqual(SHA256.HashData(data.AsSpan(offset, length))))
        {
            throw new InvalidDataException("Invalid shader archive checksum.");
        }

        using var stream = new MemoryStream(data, offset, length, writable: false);
        using var reader = new BinaryReader(stream);
        uint magic = reader.ReadUInt32();
        if (allowBundle && magic == BundleMagic)
        {
            return OpenBundle(format, data, reader);
        }
        if (magic != Magic || reader.ReadString() != format)
        {
            throw new InvalidDataException($"Expected an AHS1 {format} archive.");
        }

        string configurationPath = reader.ReadString();
        int optionCount = ReadCount(reader, stream, "renderer option");
        Dictionary<string, string> rendererOptions = new(StringComparer.Ordinal);
        for (int i = 0; i < optionCount; i++)
        {
            if (!rendererOptions.TryAdd(reader.ReadString(), reader.ReadString()))
            {
                throw new InvalidDataException("Duplicate shader archive renderer option.");
            }
        }
        int tierCount = ReadCount(reader, stream, "capability tier");
        ShaderVariantCapabilityTier[] tiers = new ShaderVariantCapabilityTier[tierCount];
        for (int i = 0; i < tierCount; i++)
        {
            tiers[i] = new ShaderVariantCapabilityTier(
                reader.ReadString(),
                reader.ReadBoolean(),
                reader.ReadBoolean(),
                reader.ReadBoolean());
        }
        string fingerprint = reader.ReadString();
        ShaderVariantArchiveMetadata metadata;
        try
        {
            metadata = new ShaderVariantArchiveMetadata(configurationPath, rendererOptions, tiers);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Invalid shader archive configuration metadata.", exception);
        }
        if (!string.Equals(metadata.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Invalid shader archive configuration fingerprint.");
        }

        var archive = new ShaderVariantArchive(format, null, metadata);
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
            if (name.StartsWith("source:", StringComparison.Ordinal))
            {
                int start = name.LastIndexOf(':', StringComparison.Ordinal) + 1;
                if (name.Length - start == SHA256.HashSizeInBytes * 2)
                {
                    archive._sourceHashes.TryAdd(name[start..], hash);
                }
            }
        }
        if (entries <= 0 || stream.Position != length)
        {
            throw new InvalidDataException("Invalid shader manifest.");
        }

        return archive;
    }

    private static ShaderVariantArchive OpenBundle(string format, byte[] data, BinaryReader reader)
    {
        Stream stream = reader.BaseStream;
        int count = ReadCount(reader, stream, "backend");
        int offset = 0;
        int length = 0;
        string? previous = null;
        for (int i = 0; i < count; i++)
        {
            string name = reader.ReadString();
            int size = reader.ReadInt32();
            if (string.IsNullOrWhiteSpace(name) || string.CompareOrdinal(previous, name) >= 0 ||
                size <= 0 || size > stream.Length - stream.Position)
            {
                throw new InvalidDataException("Invalid shader backend directory.");
            }
            if (name == format)
            {
                offset = (int)stream.Position;
                length = size;
            }
            previous = name;
            stream.Position += size;
        }
        if (stream.Position != stream.Length)
        {
            throw new InvalidDataException("Invalid shader bundle length.");
        }
        if (length == 0)
        {
            throw new InvalidDataException($"The package contains no '{format}' shader archive. Check AibouGraphicsBackends and republish.");
        }
        return OpenArchive(format, data, offset, length, allowBundle: false);
    }

    private string GetConfigurationDisplayPath() =>
        "Content\\" + _metadata.ConfigurationPath.Replace('/', '\\');

    private static int ReadCount(BinaryReader reader, Stream stream, string name)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > stream.Length - stream.Position)
        {
            throw new InvalidDataException($"Invalid shader archive {name} count.");
        }
        return count;
    }
}
