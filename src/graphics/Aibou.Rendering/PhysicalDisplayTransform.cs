namespace Aibou.Rendering;

/// <summary>Selects the tone curve used for physically imaged output.</summary>
public enum PhysicalDisplayTransform : uint
{
    /// <summary>Use the ACES fitted display curve.</summary>
    Aces = 0,
    /// <summary>Use the AgX display curve.</summary>
    AgX = 1,
    /// <summary>Use the simple Reinhard display curve.</summary>
    Reinhard = 2,
    /// <summary>Clamp linear values to the display range.</summary>
    Linear = 3
}
