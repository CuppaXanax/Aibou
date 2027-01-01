namespace Aibou.Core.Hosting;

/// <summary>Captures the most recently rendered frame for <c>aibou capture</c>.</summary>
public interface ISessionFrameCapture
{
    /// <summary>Writes the last rendered frame to <paramref name="destination"/> as a PNG. Called on the host thread between frames.</summary>
    SessionFrameInfo WritePng(Stream destination);
}
