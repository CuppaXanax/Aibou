# WebRTC DataChannels and listen-server migration

Wave G adds a real browser WebRTC implementation and a native libdatachannel transport. Both implement `INetTransport`; browser code uses the browser's `RTCPeerConnection`, while desktop/Linux uses the native `datachannel` library. Neither path requires UDP sockets in the browser. The native library is loaded dynamically and is intentionally not bundled; deploy the matching trusted libdatachannel binary beside the application (or in the platform library path).

## Signaling and ICE

`WebSocketSignalingClient` speaks a small JSON rendezvous protocol over `wss://`:

- Client sends `{"kind":"join","sessionId":"…","authToken":"…"}` and waits for `{"kind":"joined","peerId":"…"}`.
- Client sends `{"kind":"turn-credential-request","sessionId":"…"}` and receives a `turn-credential` message with `username`, `password`, `expiresAtUtc` (round-trip ISO-8601), and `relayUrl`.
- SDP and trickled ICE are `signal` messages with `senderPeerId`, `targetPeerId`, numeric `messageKind`, `payload`, and optional `metadata` (the SDP media ID for ICE candidates).
- The signaling service must authorize room membership, validate senders/targets, bound message sizes, and issue short-lived TURN credentials. The engine includes the client protocol, not a hosted signaling/TURN service.

Use the credential issuer at runtime; do not check TURN usernames, passwords, session tokens, or service endpoints into source control. `ws://` is accepted only for loopback development.

On the desktop/Linux listen server, create a responder transport and a peer connection when signaling reports a joining client:

```csharp
using var signaling = new WebSocketSignalingClient();
await signaling.ConnectAsync(signalingUri, sessionId, authToken, cancellationToken);
TurnCredential turn = await signaling.RequestTurnCredentialAsync(cancellationToken);
var ice = new[] { turn.ToIceServerConfig() };
using var transport = new LibDataChannelNetTransport(isServer: true);
NetConnectionId peer = transport.CreatePeerConnection(ice, relayOnly: true, initiateOffer: false);
// On the remote browser's Offer, apply it; the native peer emits the Answer and trickled ICE.
transport.SetRemoteDescription(peer, "offer", offerSdp);
```

The browser is the offerer: create `BrowserWebRtcNetTransport` with the same ICE configuration and `relayOnly: true`, then call `CreateOffer()`. Pump `TryDequeueLocalSignal` on both peers and send each offer/answer/candidate with the local signaling peer ID and remote peer ID. Apply incoming SDP with `SetRemoteDescription`; apply incoming ICE with `AddIceCandidate` and its metadata as `sdpMid`. Use the same `NetChannelKind` on both sides: unreliable snapshots, reliable ordered events/blobs, and control. The desktop/server answers; it must not also initiate an offer for that connection.

The browser implementation establishes one peer connection per transport instance. The native transport supports multiple peer connections per instance, one per signaling peer. Star topology remains host-authoritative; do not form a full mesh.

## Migration snapshots

Create one `HostMigrationCoordinator` for the host and one for the designated backup. On the host, call `TrySendSnapshot` no less often than the configured `snapshotInterval`; it writes the provider's migration blob as bounded reliable-ordered chunks (up to the configured size cap). On the backup, pass each received reliable DataChannel payload to `TryAcceptSnapshot`, then always release the `PacketBuffer` through the normal transport-event ownership contract.

When the host is lost, the backup calls `TryPromoteAsync` with the live peer IDs, the locally recorded host-loss time (not the later detection/promotion time), active signaling session, and a callback that starts the promoted listen server, re-signals it through the rendezvous service, and reconnects clients. Snapshot freshness uses the backup's local receipt time, so host/backup clock skew does not affect eligibility. Promotion is refused without a fresh snapshot, if this peer is not the ordinal-lowest live peer, or when receipt-to-host-loss age exceeds one snapshot interval. The callback and migration announcement share a three-second deadline. As ADR-0010 §8.5 requires, server-only state loss can be up to one snapshot interval; migration is a best-effort hook, not a guarantee of zero loss.

## Verification

Local test gates:

```powershell
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj --filter "FullyQualifiedName~WebSocketSignalingClientTests|FullyQualifiedName~HostMigrationCoordinatorTests"
dotnet build src\net\Aibou.Networking.Web\Aibou.Networking.Web.csproj
dotnet build src\plugins\Aibou.Plugin.LibDataChannel\Aibou.Plugin.LibDataChannel.csproj
dotnet publish tests\Aibou.Production.Browser -c Release -o artifacts\rtc-browser
python -m http.server 18765 --bind 127.0.0.1 --directory artifacts\rtc-browser\wwwroot
```

Open `http://127.0.0.1:18765/?webrtc` in Edge or Chrome. The probe connects two browser peers, sends on all three channels in both directions as soon as each peer reports connected, and checks disconnect handling. The page clears `Loading` on success and displays an error on failure.

The unit harness exercises signaling, multi-fragment transfer, election, restore, and reconnect callbacks. Neither local check substitutes for the [open relay and live failover tests](roadmap.md#wave-g-open-multiplayer-verification). The relay test requires a signaling endpoint, short-lived TURN credentials, and a Linux server with a matching libdatachannel binary.
