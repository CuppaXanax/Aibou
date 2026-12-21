namespace Aibou.Platform;

/// <summary>A live-region announcement for a native accessibility host.</summary>
/// <param name="Text">The message to announce.</param>
/// <param name="Politeness">The announcement priority.</param>
public readonly record struct AccessibilityAnnouncement(string Text, PlatformAccessibilityPoliteness Politeness);
