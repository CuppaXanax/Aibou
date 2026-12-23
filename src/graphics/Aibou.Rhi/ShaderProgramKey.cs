using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

/// <summary>Identifies a shader program and its complete versioned compilation contract.</summary>
public sealed class ShaderProgramKey : IEquatable<ShaderProgramKey>
{
    /// <summary>Gets the program's stable semantic identity, independent of diagnostic names and paths.</summary>
    public string ProgramIdentity { get; }

    /// <summary>Gets the canonical serialization of the normalized finite program choices.</summary>
    public string NormalizedChoices { get; }

    /// <summary>Gets the normalized archive backend target identifier.</summary>
    public string Target { get; }

    /// <summary>Gets the effective compiler target profile.</summary>
    public string TargetProfile { get; }

    /// <summary>Gets the deterministic fingerprint of the logical resource layout.</summary>
    public string LayoutFingerprint { get; }

    /// <summary>Gets the version of the shader contract schema used by this program.</summary>
    public int SchemaVersion { get; }

    /// <summary>Gets the deterministic fingerprint of reachable shader dependencies.</summary>
    public string DependencyFingerprint { get; }

    /// <summary>Gets the stable versioned identity of this program key.</summary>
    public string Identity { get; }

    /// <summary>
    /// Creates a shader program key from semantic identity and canonical contract fingerprints.
    /// Fingerprints and normalized choices must be deterministic and independent of checkout paths.
    /// </summary>
    public ShaderProgramKey(
        string programIdentity,
        string normalizedChoices,
        string target,
        string targetProfile,
        string layoutFingerprint,
        int schemaVersion,
        string dependencyFingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programIdentity);
        ArgumentNullException.ThrowIfNull(normalizedChoices);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetProfile);
        ArgumentException.ThrowIfNullOrWhiteSpace(layoutFingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(dependencyFingerprint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);

        ProgramIdentity = programIdentity;
        NormalizedChoices = normalizedChoices;
        Target = target.Trim().ToUpperInvariant();
        TargetProfile = targetProfile.Trim();
        LayoutFingerprint = layoutFingerprint;
        SchemaVersion = schemaVersion;
        DependencyFingerprint = dependencyFingerprint;
        Identity = ComputeIdentity();
    }

    internal ShaderProgramKey BindToTarget(string target) =>
        string.Equals(Target, target, StringComparison.Ordinal)
            ? this
            : new ShaderProgramKey(
                ProgramIdentity,
                NormalizedChoices,
                target,
                TargetProfile,
                LayoutFingerprint,
                SchemaVersion,
                DependencyFingerprint);

    internal string GetStageIdentity(
        ShaderStage stage,
        string entryPoint,
        IReadOnlyDictionary<string, string>? defines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPoint);
        using MemoryStream data = new();
        using (BinaryWriter writer = new(data, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Identity);
            writer.Write((byte)stage);
            writer.Write(entryPoint);
            writer.Write(defines?.Count ?? 0);
            if (defines is not null)
            {
                foreach ((string name, string value) in defines.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.Write(name);
                    writer.Write(value ?? string.Empty);
                }
            }
        }
        return $"program:v1:{Convert.ToHexString(SHA256.HashData(data.ToArray()))}";
    }

    /// <inheritdoc />
    public bool Equals(ShaderProgramKey? other) =>
        other is not null && string.Equals(Identity, other.Identity, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShaderProgramKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Identity);

    private string ComputeIdentity()
    {
        using MemoryStream data = new();
        using (BinaryWriter writer = new(data, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(1);
            writer.Write(ProgramIdentity);
            writer.Write(NormalizedChoices);
            writer.Write(Target);
            writer.Write(TargetProfile);
            writer.Write(LayoutFingerprint);
            writer.Write(SchemaVersion);
            writer.Write(DependencyFingerprint);
        }
        return $"program:v1:{Convert.ToHexString(SHA256.HashData(data.ToArray()))}";
    }
}
