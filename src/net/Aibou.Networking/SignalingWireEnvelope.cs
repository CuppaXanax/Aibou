namespace Aibou.Networking;

internal sealed record SignalingWireEnvelope(
    string Kind,
    string? SessionId = null,
    string? AuthToken = null,
    string? PeerId = null,
    string? SenderPeerId = null,
    string? TargetPeerId = null,
    int? MessageKind = null,
    string? Payload = null,
    string? Metadata = null,
    string? Username = null,
    string? Password = null,
    string? ExpiresAtUtc = null,
    string? RelayUrl = null);
