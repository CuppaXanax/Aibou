namespace Aibou.Content;

/// <summary>Defines how the content cache responds when its tracked budget is exceeded.</summary>
public enum ContentCacheBudgetPolicy
{
    /// <summary>Track usage without taking action when the budget is exceeded.</summary>
    Observe,
    /// <summary>Track usage and emit a warning when the budget is exceeded.</summary>
    Warn,
    /// <summary>Evict unpinned least-recently-used assets before admitting new content.</summary>
    Evict,
    /// <summary>Reject content that cannot fit without exceeding the budget.</summary>
    Reject
}
