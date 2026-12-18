using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

/// <summary>Deterministic renderer settings and capability tiers used to cook a shader archive.</summary>
public sealed class ShaderVariantArchiveMetadata
{
    private readonly IReadOnlyDictionary<string, string> _rendererOptions;
    private readonly IReadOnlyList<ShaderVariantCapabilityTier> _tiers;

    /// <summary>Gets the content-relative shader configuration path used to cook the archive.</summary>
    public string ConfigurationPath { get; }

    /// <summary>Gets the canonical, ordinally sorted shader-relevant renderer settings.</summary>
    public IReadOnlyDictionary<string, string> RendererOptions => _rendererOptions;

    /// <summary>Gets the capability tiers included in the archive, sorted by name.</summary>
    public IReadOnlyList<ShaderVariantCapabilityTier> Tiers => _tiers;

    /// <summary>Gets the SHA-256 fingerprint of the canonical renderer settings and capability tiers.</summary>
    public string Fingerprint { get; }

    /// <summary>Creates archive metadata from logical, machine-independent renderer settings and tiers.</summary>
    public ShaderVariantArchiveMetadata(
        string configurationPath,
        IReadOnlyDictionary<string, string> rendererOptions,
        IEnumerable<ShaderVariantCapabilityTier> tiers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationPath);
        ArgumentNullException.ThrowIfNull(rendererOptions);
        ArgumentNullException.ThrowIfNull(tiers);

        ConfigurationPath = NormalizeConfigurationPath(configurationPath);
        SortedDictionary<string, string> sortedOptions = new(StringComparer.Ordinal);
        foreach ((string name, string value) in rendererOptions)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(value);
            sortedOptions.Add(name, value);
        }
        _rendererOptions = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(sortedOptions);

        ShaderVariantCapabilityTier[] sortedTiers = tiers.OrderBy(static tier => tier.Name, StringComparer.Ordinal).ToArray();
        HashSet<string> tierNames = new(StringComparer.Ordinal);
        foreach (ShaderVariantCapabilityTier tier in sortedTiers)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tier.Name);
            if (!tierNames.Add(tier.Name))
            {
                throw new ArgumentException($"Duplicate shader capability tier '{tier.Name}'.", nameof(tiers));
            }
        }
        _tiers = Array.AsReadOnly(sortedTiers);
        Fingerprint = ComputeFingerprint(sortedOptions, sortedTiers);
    }

    internal static ShaderVariantArchiveMetadata Empty { get; } = new(
        "Shaders.aiboushaders",
        new Dictionary<string, string>(StringComparer.Ordinal),
        []);

    internal static string ComputeFingerprint(
        IReadOnlyDictionary<string, string> rendererOptions,
        IReadOnlyList<ShaderVariantCapabilityTier> tiers)
    {
        using MemoryStream data = new();
        using (BinaryWriter writer = new(data, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(rendererOptions.Count);
            foreach ((string name, string value) in rendererOptions.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                writer.Write(name);
                writer.Write(value);
            }
            writer.Write(tiers.Count);
            foreach (ShaderVariantCapabilityTier tier in tiers.OrderBy(static tier => tier.Name, StringComparer.Ordinal))
            {
                writer.Write(tier.Name);
                writer.Write(tier.MeshShaders);
                writer.Write(tier.RayTracing);
                writer.Write(tier.ShaderModel66);
            }
        }
        return Convert.ToHexString(SHA256.HashData(data.ToArray()));
    }

    private static string NormalizeConfigurationPath(string path)
    {
        string normalized = path.Replace('\\', '/');
        bool hasDrivePrefix = normalized.Length >= 2 &&
            char.IsLetter(normalized[0]) &&
            normalized[1] == ':';
        if ((normalized.Length > 0 && normalized[0] == '/') ||
            hasDrivePrefix ||
            normalized.Split('/').Any(static part => part is ".." or "."))
        {
            throw new ArgumentException("Shader configuration path must be relative to the content root.", nameof(path));
        }
        return normalized;
    }
}
