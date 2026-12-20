# UDP transport security and network validation

On IPv6-capable hosts `UdpNetTransport` uses a dual-mode socket. Bind to `IPAddress.Any` for both IPv4 and IPv6 clients on `LocalPort`. On IPv4-only hosts the same call opens an IPv4 socket; requesting an IPv6 endpoint fails explicitly. CI also runs the encrypted soak with `DOTNET_SYSTEM_NET_DISABLEIPV6=1`.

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

## Two-host WAN run

Build `tests\Aibou.Benchmarks` in Release on both hosts. Provision the same
fresh, base64-encoded 32-byte test key in `AIBOU_UDP_SOAK_KEY` on each host.
Use a dedicated reachable UDP endpoint, not a running game server. Start the
server first, then the client from a different network. Replace the example
addresses with the actual local bind IP and reachable server IP:

```powershell
dotnet run --project tests\Aibou.Benchmarks -c Release --no-build -- --udp-soak server 0.0.0.0 9000
dotnet run --project tests\Aibou.Benchmarks -c Release --no-build -- --udp-soak client 192.0.2.10 9000
```

The client opens two successive encrypted sessions, sends 1,000 numbered
datagrams per session at 20 ms intervals, and reports unique replies and
p50/p95/p99 round-trip times. Fewer than 900 replies per session fails the
run. The server exits after both sessions disconnect or times out after ten
minutes. This measures the application round trip, including polling delays.

For a remote CI client, configure the `udp-soak` GitHub environment with
`AIBOU_UDP_SOAK_IP` and `AIBOU_UDP_SOAK_PORT` variables and the
`AIBOU_UDP_SOAK_KEY` secret. Start the server and manually dispatch
**Encrypted UDP WAN soak** from `main`. The workflow never runs on pull
requests. A local two-process run alone is not WAN evidence.
