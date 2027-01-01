namespace Aibou.Core.Hosting;

/// <summary>Identifies the way an Aibou application is run.</summary>
public enum AibouRunMode : byte
{
    /// <summary>Runs the application interactively using its real-time loop.</summary>
    Normal = 0,
    /// <summary>Runs a fixed number of frames and verifies registered subsystem checks.</summary>
    Verify = 1,
    /// <summary>Starts paused without a window and advances only when a local client asks.</summary>
    Session = 2
}
