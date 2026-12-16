namespace Aibou.Content;

/// <summary>Priority assigned to content read and decode work.</summary>
public enum ContentLoadPriority
{
    /// <summary>Urgent work required by the active frame.</summary>
    Critical = 0,
    /// <summary>Normal foreground content requests.</summary>
    Normal = 1,
    /// <summary>Speculative or background preloading.</summary>
    Background = 2
}
