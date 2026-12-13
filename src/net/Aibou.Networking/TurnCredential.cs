namespace Aibou.Networking;

/// <summary>
/// Represents time-limited TURN relay credentials issued by a signaling or relay service (such as coturn or managed cloud communication relays).
/// </summary>
/// <param name="Username">The ephemeral TURN username.</param>
/// <param name="Password">The ephemeral TURN password or HMAC credential.</param>
/// <param name="ExpiresAtUtc">The UTC expiration timestamp after which the credential must be refreshed.</param>
/// <param name="RelayUrl">The TURN or TURNS relay URI associated with this credential.</param>
public readonly record struct TurnCredential(
    string Username,
    string Password,
    DateTimeOffset ExpiresAtUtc,
    string RelayUrl)
{
    /// <summary>
    /// Determines whether this credential has expired relative to <paramref name="utcNow"/>.
    /// </summary>
    public bool IsExpired(DateTimeOffset utcNow) => utcNow >= ExpiresAtUtc;

    /// <summary>
    /// Converts this credential into an <see cref="IceServerConfig"/> ready for WebRTC peer configuration.
    /// </summary>
    public IceServerConfig ToIceServerConfig() => new(RelayUrl, Username, Password);

    /// <summary>
    /// Returns a string representation with <see cref="Password"/> redacted.
    /// </summary>
    public override string ToString() =>
        $"TurnCredential {{ Username = {Username}, Password = ***, ExpiresAtUtc = {ExpiresAtUtc:O}, RelayUrl = {RelayUrl} }}";
}
