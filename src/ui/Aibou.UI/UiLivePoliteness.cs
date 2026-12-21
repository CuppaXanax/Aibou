namespace Aibou.UI;

/// <summary>Specifies the announcement priority for a live region.</summary>
public enum UiLivePoliteness
{
    /// <summary>Do not announce updates automatically.</summary>
    Off = 0,

    /// <summary>Announce updates when the user is idle.</summary>
    Polite = 1,

    /// <summary>Announce updates as soon as possible.</summary>
    Assertive = 2
}
