namespace Aibou.Surfaces;

/// <summary>Bitmask of keyboard modifier keys active during a <see cref="SurfaceKeyEvent"/>.</summary>
[Flags]
public enum SurfaceKeyModifiers
{
    /// <summary>No modifier keys held.</summary>
    None = 0,

    /// <summary>Either Shift key is held.</summary>
    Shift = 1 << 0,

    /// <summary>Either Control key is held.</summary>
    Control = 1 << 1,

    /// <summary>Either Alt/Option key is held.</summary>
    Alt = 1 << 2,

    /// <summary>Either Meta/Windows/Command key is held.</summary>
    Meta = 1 << 3,
}
