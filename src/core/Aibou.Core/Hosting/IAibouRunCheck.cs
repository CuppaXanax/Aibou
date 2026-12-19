namespace Aibou.Core.Hosting;

/// <summary>Verifies a subsystem after the final frame of a verify-mode run.</summary>
public interface IAibouRunCheck
{
    /// <summary>Gets the stable name reported for this check.</summary>
    string Name { get; }
    /// <summary>Verifies subsystem state on the host thread.</summary>
    AibouRunCheckResult Verify();
}
