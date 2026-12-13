namespace Aibou.Networking.Physics;

/// <summary>
/// Represents the server's decision for a client's temporary co-op physics authority request.
/// </summary>
public enum AuthorityTransferDecision : byte
{
    /// <summary>Temporary authority was granted with a new monotonically increasing fencing epoch.</summary>
    Granted = 0,

    /// <summary>Authority was denied because another client holds or contested ownership of the body.</summary>
    DeniedContested = 1,

    /// <summary>Authority was denied because the requested <see cref="NetEntityId"/> is invalid.</summary>
    DeniedInvalidEntity = 2,

    /// <summary>Authority was denied because the requesting <see cref="NetConnectionId"/> is invalid.</summary>
    DeniedInvalidRequester = 3
}
