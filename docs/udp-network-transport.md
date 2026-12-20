# UDP transport security and network validation

`UdpNetTransport` uses a dual-mode IPv6 UDP socket, so a single server endpoint accepts IPv6 and IPv4 clients. IPv4 endpoints are represented as IPv4-mapped IPv6 addresses internally; the remote address and port together identify each peer. `LocalPort` is the port shared by both address families.

## Secure configuration

Production UDP endpoints require the same externally provisioned 32-byte pre-shared key:

```csharp
byte[] sessionKey = LoadSessionKeyFromYourSecretStore();
var server = UdpNetTransport.CreateServer(
    IPAddress.IPv6Any,
    port: 9000,
    new UdpNetTransportOptions { EncryptionKey = sessionKey });
var client = UdpNetTransport.CreateClient(
    IPAddress.IPv6Loopback,
    9000,
    new UdpNetTransportOptions { EncryptionKey = sessionKey });
```

Substitute the configured server address for `IPAddress.IPv6Loopback` in a deployed client.

Missing or incorrectly sized keys fail at construction. The legacy factory overloads without `UdpNetTransportOptions` now fail with a message directing callers to a keyed options overload rather than silently creating a plaintext transport. The existing ChaCha20-Poly1305 AEAD packet path protects data, heartbeat and disconnect packets; HKDF derives directional session keys from fresh handshake salts, and authenticated counters reject replayed packets. The connect token is not a substitute for an encryption key.

Plaintext is available only as an explicit loopback-only test option:

```csharp
new UdpNetTransportOptions { AllowInsecureForLocalTesting = true }
```

This option is rejected for wildcard or non-loopback endpoints. Do not enable it for production or expose plaintext UDP to another machine. The application remains responsible for securely provisioning, rotating and revoking the shared key.

## CI adverse-network soak

`UdpAdverseNetworkSoakTests` runs real encrypted transports through a deterministic in-process UDP proxy bound only to `127.0.0.1`. It applies repeatable packet drops, 0–14 ms varying delays (including reordering), drains both directions, disconnects a client and verifies a fresh client can reconnect. The test uses fixed impairment rules, a finite packet count and bounded deadlines; it is included in the unit-test CI gate.

This verifies protocol behavior against a controlled local impairment pattern, not Internet/WAN performance or resilience. It does not model real RTT distributions, congestion control, bandwidth caps, MTU/path changes, NAT/firewall behavior, route asymmetry, sustained outages, packet corruption, or carrier-grade loss. UDP data is not made reliable by the transport; applications must choose their own delivery/retransmission policy for each channel and validate on representative networks before deployment.
