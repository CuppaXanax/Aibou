namespace Aibou.Content.Assets;

/// <summary>Source identity and unmodified license terms, keyed by the source permission names.</summary>
public sealed class AvatarMetadata
{
    /// <summary>Source family: VRM0, VRM1, PMX, or empty for a non-avatar.</summary>
    public string Format { get; init; } = string.Empty;
    /// <summary>Authored display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Authored avatar version or PMX file version.</summary>
    public string Version { get; init; } = string.Empty;
    /// <summary>Authored credits.</summary>
    public string[] Authors { get; init; } = [];
    /// <summary>Copyright notice.</summary>
    public string CopyrightInformation { get; init; } = string.Empty;
    /// <summary>Author contact information.</summary>
    public string ContactInformation { get; init; } = string.Empty;
    /// <summary>Reference texts or PMX comments.</summary>
    public string[] References { get; init; } = [];
    /// <summary>Licenses for incorporated third-party works.</summary>
    public string ThirdPartyLicenses { get; init; } = string.Empty;
    /// <summary>Authored license URL, if present.</summary>
    public string LicenseUrl { get; init; } = string.Empty;
    /// <summary>Original permission names and values, including lowercase boolean literals. Absence is not a grant.</summary>
    public Dictionary<string, string> Permissions { get; init; } = new(StringComparer.Ordinal);
}
