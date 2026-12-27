namespace Aibou.Platform;

/// <summary>Describes the operation accepted from a data offer.</summary>
public enum DropEffect
{
    /// <summary>Rejects the offered data.</summary>
    None,
    /// <summary>Copies the offered data.</summary>
    Copy,
    /// <summary>Moves the offered data.</summary>
    Move,
    /// <summary>Creates a link to the offered data.</summary>
    Link
}
