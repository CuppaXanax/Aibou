namespace Aibou.Platform;

/// <summary>Announcement priority for an accessibility live region.</summary>
public enum PlatformAccessibilityPoliteness
{
    /// <summary>Do not announce automatically.</summary>
    Off = 0,
    /// <summary>Announce when convenient.</summary>
    Polite = 1,
    /// <summary>Announce immediately.</summary>
    Assertive = 2
}
