namespace Aibou.Networking;

/// <summary>
/// Describes a STUN or TURN ICE server endpoint used for WebRTC peer-to-peer NAT traversal.
/// </summary>
/// <param name="Url">The STUN or TURN URI (for example, <c>stun:stun.example.org:3478</c> or <c>turns:turn.example.org:5349</c>).</param>
/// <param name="Username">Optional TURN authentication username.</param>
/// <param name="Credential">Optional TURN authentication credential or time-limited token.</param>
public readonly record struct IceServerConfig(
    string Url,
    string? Username = null,
    string? Credential = null);
