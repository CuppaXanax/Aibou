# `Aibou.Networking`: architecture spec

I read the Aibou sources you listed (plus `EntityId.cs`, the analyzers, and the build props), the UE5 Iris runtime (`Engine/Source/Runtime/Net/Iris`) and the `MultiServerReplication` plugin headers. No UE code is copied here; only the design lessons are used.

---

## 0. Corrections and blockers found in the code

These findings change the design. Fix the first four before Wave 1 or you'll build on sand.

| # | Finding (file evidence) | Impact | Severity | Required fix |
|---|---|---|---|---|
| B1 | **The simulation clock silently drops ticks.** `SimulationClock` uses a `float` accumulator, caps it at `FixedDeltaTime * 4`, clamps frame time to `MaxDeltaTime = 0.1`, and also applies `TimeScale` and `IsPaused`. | After a frame hitch, the server loses ticks for good and its tick number drifts from wall time. Lockstep desyncs. The client's predicted tick drifts away from the server's tick. | **Blocking** | Make the network tick authoritative. Add an integer-driven tick driver (see §3) that steps the world exactly once per `NetTick`. Netcode must never derive ticks from `float` time accumulation. |
| B2 | **The world can't step a single fixed tick from outside.** `EntityWorld.Tick` bundles signals, variable-dt PrePhysics, actor `OnTick`, the fixed loop, transform propagation and despawn. `RunWaves` is private. | Reconciliation can't replay N ticks, and lockstep can't step one command frame. | **Blocking** | Add a small public World API: `StepFixed(float dt)` and `EndOfFrame()` (§3). The existing `TryClaimFixedStepDriver` hook already lets an external driver own fixed stepping, so this is a small change. |
| B3 | **Component writes can't be dirty-tracked.** `ComponentTable<T>.GetRef` and `Values` (`Span<T>`) hand out raw mutable references. | Write-barrier dirty bits are impossible without breaking every system. | **Blocking for the design** | Use the Iris `ObjectPoller` model: each send tick, poll, quantize and compare against the last quantized state, and set the change mask from the diff (§7.1). Don't promise intrusive dirty bits. |
| B4 | **`EntityId` must never go on the wire.** It is 24-bit slot + 8-bit generation, slots come from a LIFO free list, and the generation wraps to 1 after 255. | Slot numbers differ per host, and stale references alias after wraparound (ABA). | **Blocking** | Add a separate server-allocated `NetEntityId`, mapped to local `EntityId` with flat arrays (§6.2). |
| N1 | **`FixedRingQueue<T>` isn't lock-free.** It uses `lock (_gate)`. | It's fine for low-rate queues. The brief's "lock-free packet ring" claim is false today. | Non-blocking | Add `SpscRing` (single producer, single consumer, cache-line-padded head and tail) to `Aibou.Core.Memory` for packet slots. Keep `FixedRingQueue` for everything else. |
| N2 | **`browser-wasm` has no threads.** The WebDemo csproj doesn't set `WasmEnableThreads`, there's no UDP in the browser, and `AesGcm`/`ChaCha20Poly1305` throw `PlatformNotSupported` there. | The I/O-thread model and the UDP crypto design can't be the only code path. | Non-blocking (design constraint) | Every transport exposes a `Poll()` pump. The threaded I/O pump is an optional decorator on desktop only. Browser security comes from DTLS (WebRTC) or TLS (WSS). |
| N3 | **Lockstep across Windows and WASM isn't deterministic with `float`.** CoreCLR (RyuJIT, FMA contraction) and Mono-WASM `Math.*` differ. Jolt/Box2D are not cross-platform deterministic. `Dictionary` iteration order exists in the world (for example `_names`). | Cross-platform RTS desyncs. | Non-blocking for Waves 1–3, **blocking for the cross-platform lockstep claim** | Lockstep gameplay must use fixed-point (`Fix64`) plus deterministic ordering. Make cross-platform lockstep an explicit exit gate, not an assumption. |
| N4 | **Your layering notes are slightly off.** `AibouHost` and `AibouHostBuilder` are in **`Aibou.Core.Hosting`**, not `Aibou.Runtime` (Runtime holds `GameClock`/`SceneStack`). `SignalBus` is in **`Aibou.World`**. `TreatWarningsAsErrors`/`latest-all`/PublicApiAnalyzers are set in `src/Directory.Build.props` (the root props has `false`). **`AIBOU001` is the vendor-name leak rule** (bans `Win32`, `Emscripten`, …; exempt suffixes `.Windows`, `.Web`, `.D3D12`, `.WebGpu`, `Aibou.Plugin.*`). **`AIBOU002` is one top-level type per file.** | Assembly naming. | Non-blocking | Browser transport code goes in `Aibou.Networking.Web` (exempt suffix, so Emscripten and JS interop names are allowed). Native WebRTC goes in `Aibou.Plugin.LibDataChannel`. Keep `Win32` socket hacks such as `SIO_UDP_CONNRESET` out of `Aibou.Networking.Udp`, or isolate them in `.Windows`. |
| N5 | **Dual-host in one process looks safe on statics.** I found no mutable statics in `Aibou.Core` or `Aibou.World`, and each builder creates its own `SimulationClock`. **However, two `AddJobScheduler()` calls create two worker pools.** | CPU oversubscription in listen-server mode. | Non-blocking | `DualHostRunner` injects one shared `JobScheduler` instance into both hosts, with explicit ownership so it isn't disposed twice. |

---

## 1. Design principles

1. **Server-authoritative, tick-indexed, integer time.** `NetTick` is a `uint` that wraps and is compared with serial-number arithmetic (RFC 1982). On the wire it's sent as a 16-bit delta from the packet's base tick.
2. **Replicated state is a pure function of polled, quantized component data.** There is no reflection, no write barriers and no `Actor` replication. Actors are managed, uncopyable and not rollback-safe, so they are client-cosmetic or server-only.
3. **Rollback, replay, lockstep and lag-comp code only touch the `FixedPhysics` phase.** Anything in variable-dt `PrePhysics`/`OnTick` is cosmetic by definition. Document this, and add an analyzer later.
4. **The in-process transport still serializes.** "Zero-copy" means buffer *ownership hand-off*, not skipping the bitstream. Otherwise single-player never exercises the wire path, and the first real UDP session finds the bugs.
5. **One replication pipeline for everything.** Clients, spectators, replays, gateways and neighbouring shards are all just `NetConnection`s with different filters. This is the core Multi-Server lesson (§8.6).
6. **0 B steady state** for the network tick on the sim thread and on I/O threads. Allocation happens only on connect, scope growth past high-water marks, and schema registration.

---

## 2. Assembly and layering plan

```
src/networking/                                   (new category "networking")
  Aibou.Networking            -> Abstractions, Core, World
  Aibou.Networking.Udp        -> Core, Networking                 (System.Net.Sockets; desktop + Linux server)
  Aibou.Networking.WebSocket  -> Core, Networking                 (ClientWebSocket; browser and desktop fallback)
  Aibou.Networking.Web        -> Core, Networking                 (browser-wasm WebRTC DataChannel via JS interop; AIBOU001-exempt)
  Aibou.Networking.Lockstep   -> Core, Networking                 (command frames, desync checksums)
  Aibou.Networking.Sharding   -> Core, Networking                 (authority leases, handoff, gateway routing)
src/plugins/
  Aibou.Plugin.LibDataChannel -> Core, Networking, (native libdatachannel)   (desktop/server WebRTC peer)
tools/
  Aibou.Networking.Generator  (Roslyn incremental source generator, like Aibou.Shaders.Generator)
```

Changes to `AssemblyLayeringGuardrailTests` (the exact allow-list will fail until these are added):

```csharp
["Aibou.Networking"]           = ["Aibou.Abstractions", "Aibou.Core", "Aibou.World", "Aibou.Networking.Generator"],
["Aibou.Networking.Udp"]       = ["Aibou.Core", "Aibou.Networking"],
["Aibou.Networking.WebSocket"] = ["Aibou.Core", "Aibou.Networking"],
["Aibou.Networking.Web"]       = ["Aibou.Core", "Aibou.Networking"],
["Aibou.Networking.Lockstep"]  = ["Aibou.Core", "Aibou.Networking"],
["Aibou.Networking.Sharding"]  = ["Aibou.Core", "Aibou.Networking"],
["Aibou.Plugin.LibDataChannel"]= ["Aibou.Core", "Aibou.Networking"],
```

New transitive invariants:
- The `Aibou.World` and `Aibou.Runtime` closures must not contain `Aibou.Networking*`.
- The `Aibou.Networking*` closure must not contain Rendering, Rhi, Physics, Platform, Audio, Levels or Animation. Physics state is replicated through components. Lag compensation uses its own hitbox history, not the physics engine.
- No `Aibou.Networking*` assembly may reference `Aibou.Plugin.*`.

Upstream additions (allowed because they're lower layers and don't break the invariants):
- **`Aibou.Core.Memory`:** `SpscRing<T>` and `PacketBufferPool` (fixed 1,500 B pinned slabs from `UnmanagedPool`).
- **`Aibou.Core.Math`:** `Fix64`, `FixVector2`, `FixVector3`. Deterministic, table-based trig, no `Math.*`.
- **`Aibou.World`:** the tick-driver API in §3. Nothing network-specific goes into World.

---

## 3. Tick and threading model (fixes B1 and B2)

### Changes to `EntityWorld` (public API, roughly 40 LOC)

```csharp
public void BeginFrame(FrameContext ctx);     // waves rebuild + signal pump (variable dt)
public void StepFixed(float fixedDt);         // actors OnFixedTick + FixedPhysics waves ONLY
public void EndFrame(float dt);               // PostPhysics, PropagateSpatial, RenderSync, FlushPendingDespawns
// Tick(ctx) becomes BeginFrame + (if IsFixedStepDriver(this): loop StepFixed) + EndFrame — no behavior change.
```

### `NetTickDriver : IEngineSubsystem` (in `Aibou.Networking`)

- `ExecutionOrder = -30`, so it initializes before `EntityWorld` (-20) and wins `TryClaimFixedStepDriver`. The world then skips its own fixed loop automatically through the existing `IsFixedStepDriver` check.
- It keeps a **`double` wall-time accumulator against an integer tick target**. There is no 4-step cap. Instead there is a configurable `MaxCatchUpTicksPerFrame` (server: 8 per frame with a logged "behind" metric; client: time dilation, below).
- Per tick:
  1. Drain the receive queue.
  2. Apply inputs for tick T.
  3. `world.StepFixed(dt)`.
  4. Lag-comp record.
  5. Replication poll.
  6. Per-connection write.
  7. Hand off to the send queue.
  8. `T++`.
- Client **time dilation** (Overwatch model): the server reports the input-buffer depth it sees for that client. The client scales its tick rate by ±2–5% to keep that depth at about 1.5 ticks plus jitter. This replaces hard resyncs.

### Threading

| Thread | Desktop / Linux server | browser-wasm |
|---|---|---|
| I/O receive | 1 per socket (blocking `ReceiveFrom` into pooled slab), push `PacketRef` to per-endpoint `SpscRing` | — (transport `Poll()` on main thread) |
| Sim | the one deterministic thread; owns world, all connection state | main thread |
| Replication write | `JobScheduler.DispatchParallelFor(connections)`. The world is read-only after poll, and each connection writes its own slab. **This is the main scaling lever for 1,000 clients.** | inline |
| I/O send | 1, drains send `SpscRing` | — |

`INetTransport` is single-threaded by contract (`Poll`, `Send`). `ThreadedTransportPump` is an opt-in decorator for desktop. This gives one code path and two execution policies.

---

## 4. Wire protocol

**MTU budget: 1,200 B** payload. This is safe for the IPv6 minimum MTU (1,280), WebRTC SCTP and TURN overhead. There is no IP fragmentation. Large blobs use a fragmented reliable stream (Iris `ChunkedDataStream` / NetBlob lesson).

```
PacketHeader (bit-packed, ~13 B typical)
  u32  ProtocolHash         // generator-computed schema hash XOR session salt (first packet / handshake only, else 0 bits)
  u16  Sequence
  u16  Ack                  // latest received remote sequence
  u32  AckBits              // previous 32 (redundant acks; Fiedler model)
  u16  ServerTickLow        // + client: last processed input tick; server: snapshot tick
  u8   StreamMask           // which streams follow
Streams (in priority order, each length-prefixed in bits):
  0 Control      reliable-ordered   (connect, time sync, disconnect, scope ack)
  1 Input        unreliable, redundant last N=4..8 commands (client→server)
  2 Replication  unreliable, delta vs acked baseline; self-healing
  3 Events/RPC   reliable-ordered OR unreliable, per message
  4 Blob         reliable fragmented (join snapshot, map data, migration)
```

- **Reliability is per stream, layered on packet acks.** Each sent packet keeps a `SentPacketRecord` in a per-connection ring of 256, pointing at a slice of a per-connection `SentReplicationRecord` arena (object index, baseline tick, change mask). On ack, the baselines are promoted. On loss, nothing is resent: the next write merges the lost change mask into the current dirty mask (Iris semantics). Old data is never retransmitted.
- **Connection security (UDP):** netcode.io-style **connect tokens** are issued over HTTPS by the matchmaker and signed with a server key. Use a stateless challenge cookie before allocating per-connection state, and never reply with more bytes than the request before the challenge passes (blocks amplification). Payload AEAD uses `AesGcm` on desktop and server. Browsers get DTLS (WebRTC) or TLS (WSS) from the platform.

### `NetBitWriter` / `NetBitReader`

`ref struct` types over a `Span<byte>`, with a 64-bit scratch register and little-endian flush.

```csharp
public ref struct NetBitWriter {
  public NetBitWriter(Span<byte> buffer);
  public void WriteBits(ulong value, int bits);            // 1..64
  public void WriteBool(bool v);
  public void WriteVarUInt(uint v);                        // 7-bit groups (byte-aligned-free variant)
  public void WriteQuantized(float v, float min, float max, int bits);
  public void WriteSmallestThree(in Quaternion q, int bitsPerComponent = 10); // 2+3*10 = 32 bits
  public bool Overflowed { get; }                          // sticky; never throws in hot path
  public int BitPosition { get; }
  public Mark Mark(); public void Rewind(Mark m);          // for budget-aware "try write object, rollback if over budget"
  public int Flush();
}
```

`NetBitReader` mirrors it and sets a sticky `IsCorrupt` flag. **Malformed input never throws.** A corrupt packet is dropped and counted.

---

## 5. Component model (source-generated, AOT-safe)

```csharp
[NetComponent(Priority = 1.0f, Predicted = false)]
public partial struct NetTransform            // lives in game code or Aibou.Networking.Components
{
    [NetQuantizePosition(CellRelative = true, Resolution = 1f/1024f)] public Vector3 Position; // ~20 bits/axis cell-relative
    [NetQuantizeRotation(BitsPerComponent = 10)]                     public Quaternion Rotation; // smallest-three, 32 bits
    [NetQuantize(Min = -50, Max = 50, Bits = 14)]                    public Vector3 Velocity;
}
```

The generator emits a static-abstract implementation:

```csharp
public interface INetComponent<TSelf, TQuantized>
    where TSelf : unmanaged where TQuantized : unmanaged, IEquatable<TQuantized>
{
    static abstract void Quantize(in TSelf value, out TQuantized q);
    static abstract void Dequantize(in TQuantized q, out TSelf value);
    static abstract ulong ChangeMask(in TQuantized current, in TQuantized baseline); // per-field bits
    static abstract void WriteDelta(ref NetBitWriter w, in TQuantized cur, in TQuantized baseline, ulong mask);
    static abstract void ReadDelta(ref NetBitReader r, ref TQuantized q, in TQuantized baseline);
    static abstract int FieldCount { get; }
}
```

- A generated `NetSchemaRegistry` assigns stable component type IDs (sorted by fully qualified name) and a **`ProtocolHash`** checked at handshake.
- Replication reads and writes the `ComponentTable<T>` that already exists: networking calls `world.Table<NetTransform>()`.
- **Rule:** replicated components must be blittable `unmanaged` structs. Entity references inside them use `NetEntityRef` (which wraps `NetEntityId`), never `EntityId`. The generator emits a diagnostic if a field is `EntityId`.

---

## 6. Core contracts

### 6.1 Transport

```csharp
public interface INetTransport : IDisposable {
    NetTransportCaps Caps { get; }                 // Unreliable, ReliableOrdered(native), MaxPayload, Encrypted, Threaded
    void Poll(NetEventSink sink);                  // connect/disconnect/data events; sink receives PacketRef (pooled)
    bool TrySend(NetPeerHandle peer, ReadOnlySpan<byte> payload);   // copies into transport slab; never blocks
    NetPeerHandle Connect(in NetAddress address, ReadOnlySpan<byte> connectToken);
    void Listen(in NetAddress bind);
    void Disconnect(NetPeerHandle peer, NetDisconnectReason reason);
}
public readonly struct PacketRef { /* slab index + length; Release() returns to PacketBufferPool */ }
```

Implementations:
- `InProcessNetTransport`: paired `SpscRing<PacketRef>`, slab ownership transfer, optional `NetConditioner` that adds latency, jitter, loss, duplication and reordering with a deterministic seed.
- `UdpNetTransport`.
- `WebSocketNetTransport`: reliable only. Mark it `Caps.Unreliable = false`. Replication still works but suffers head-of-line blocking, so it's a fallback, not the competitive path.
- `WebRtcNetTransport`: the `.Web` and `Plugin.LibDataChannel` builds. Use one unordered/maxRetransmits=0 channel and one ordered/reliable channel.

**Signaling and ICE are out of band.** An `ISignalingClient` (HTTPS/WSS to a rendezvous service) exchanges SDP and candidates. STUN/TURN URLs and short-lived TURN credentials come from the matchmaker. Use coturn on Azure VMs/AKS, or a managed TURN provider.

**Opinion: don't put a managed WebRTC stack on the server.** Its allocation profile won't meet the 0 B target.

### 6.2 Identity

```csharp
public readonly struct NetEntityId { public readonly uint Value; } // 0 = none. 22-bit index on wire (VarUInt), no generation.
```

- **No generation is needed** because the server **never reuses a `NetEntityId` index until every connection that had it in scope has acked its destruction.** This is the Iris model, and it saves 8+ bits per reference.
- Sharded worlds use a 10-bit shard prefix plus a 22-bit index, or ranges leased from the shard directory. **IDs never change on handoff.**
- `NetEntityMap`: flat `EntityId[] byNet` and `NetEntityId[] bySlot`, sized to `maxEntities`. No `Dictionary`.

### 6.3 Replication

```csharp
public sealed class ReplicationSystem {                      // one per server/shard
    public NetEntityId Replicate(EntityId e, in ReplicationParams p); // owner, filter group, priority, prediction mode
    public void StopReplicating(EntityId e, EndReplicationMode mode); // Destroy | TearOff
    public void Poll(NetTick tick);                          // quantize + diff all replicated objects
    public void WriteConnection(NetConnection c, ref NetBitWriter w, int bitBudget); // parallel-safe per connection
}
public interface INetObjectFilter     { void Filter(NetConnection c, ReadOnlySpan<int> candidates, Span<bool> relevant); }
public interface INetObjectPrioritizer{ void Prioritize(NetConnection c, ReadOnlySpan<int> objs, Span<float> priority); }
public sealed class SpatialInterestGrid : INetObjectFilter, INetObjectPrioritizer { /* §7.3 */ }
public sealed class SnapshotBuffer<TQuantized> where TQuantized : unmanaged { /* tick-indexed ring, client-side */ }
public sealed class NetInputBuffer<TInput>  where TInput : unmanaged, INetInput<TInput> { /* §8.1 */ }
public sealed class PredictionController { /* §8.1 */ }
public sealed class InterpolationController { /* §8.2 */ }
public sealed class LagCompensator { /* §8.3 */ }
public sealed class DualHostRunner : IDisposable { /* §8.4 */ }
```

---

## 7. Replication pipeline (Iris-inspired)

Order per send tick: **Poll → Filter (scope) → Prioritize → Serialize under budget → Record.**

### 7.1 Poll: SoA, no reflection (fixes B3)

Each component type has one `ReplicatedTypeStore<TQuantized>`:
- `TQuantized[] current` (indexed by internal object index).
- `ulong[] dirtyMask`.
- `ushort[] lastChangedTick`.
- A **shared baseline ring of K=2–4 per object** (Iris `MaxBaselineCount = 2`).

Poll walks `ComponentTable<T>.Entities`/`Values` densely, quantizes, and compares to `current`. On a difference it ORs the field mask into `dirtyMask` and updates `current`. This costs about one tight loop per type and parallelizes per type through `JobScheduler`.

Optional optimization (Wave 4): a `PollFrequency` per object class, so static props poll every 30 ticks.

**Lesson: baselines are shared per object, not stored per connection.** A Quake 3 style per-connection snapshot history costs conns × entities × size: 1,000 × 10,000 × 64 B = 640 MB. Iris-style storage is 10,000 × 4 × 64 B = 2.5 MB shared, plus per connection only `(objectIdx → ackedBaselineSlot, ackedTick)` for **in-scope** objects. Use a sparse set capped at about 1,024.

If a connection's acked baseline has been evicted, it falls back to the **default-state baseline** (spawn values), not a full uncompressed send.

### 7.2 Spawn and despawn state machine (per connection, per object)

```
Invalid → WaitOnCreateAck → Created → (PendingDestroy → WaitOnDestroyAck) → Invalid
```

The create header and full state are re-sent in every write until acked, then deltas follow. Destroy is reliable until acked, and only then is the `NetEntityId` index releasable.

### 7.3 Spatial interest and priority

- **Grid:** uniform 2D hash (XZ). Cell size is configurable (default 64 m for shooters, 128–256 m for MMOs). Objects store `cellIndex`, and the grid is updated only when an object changes cell. This is O(moved). Store it as flat arrays: `cellHead[]`, `next[]`. The grid wraps the hash at 2^16 buckets, so it needs no world bounds.
- **Per connection:** the view gathers the cells within `ViewRadius`. **Hysteresis:** an object stays relevant for `FrameCountBeforeCulling = 4` writes after leaving range (Iris grid filter). This stops spawn/despawn thrash at cell borders.
- **Other filters compose:** `AlwaysRelevant`, `OwnerOnly`, `TeamMask`, `ParentRelevancy` (attachments follow their parent), and custom game filters.
- **Priority accumulator:** `acc[obj] += basePriority × distanceFalloff × fovBoost × ownerBoost` every tick the object is dirty and unsent. It resets to 0 on send. Starvation is therefore impossible.
- **Selection:** use a partial selection (`nth_element`-style, allocation-free) over the scope list into a per-connection scratch `Span<int>`. Serialize in priority order using `Mark()`/`Rewind()` until `bitBudget` is exhausted.
- **Budget:** `bitBudget = connection.RateBitsPerSec / sendRateHz − headerBits`. The rate adapts: AIMD on loss and RTT trend, with a floor and ceiling per connection class.
- **`ObjectCountLimiter`** (Iris `NetObjectCountLimiter`): a hard cap on objects per packet. This protects clients from CPU spikes on dense crowds.

---

## 8. Gameplay modes

### 8.1 Competitive FPS: input, prediction, reconciliation

- **`INetInput<T>`:** an unmanaged struct holding buttons as a bitfield, quantized view angles (16 bits each) and a 16-bit move vector. The client sends the **last N inputs redundantly** in every packet; the server de-duplicates by tick.
- **Server `NetInputBuffer`:** a per-connection ring of 64. The server never waits for input. If an input is missing it **repeats the last one** and counts a miss. The buffer depth is reported back to drive time dilation (§3).
- **Client prediction:** only entities with an `Autonomous` role, and only components marked `[NetComponent(Predicted = true)]`.
  - `PredictionController` keeps a tick ring of predicted quantized component state and sent inputs (64 ticks ≈ 1 s @ 64 Hz).
  - On receiving a snapshot for tick T that acks input tick `Tᵢ`, it compares the server's quantized predicted components with the local ring at `Tᵢ`.
  - If they match bit for bit after quantization, nothing happens. This is the common case and costs zero.
  - If they differ: write the server state into the tables, then **replay `Tᵢ+1 … now` with `world.StepFixed`**. During replay `NetSimulationContext.IsResimulating = true`, so systems must suppress side effects (audio, VFX, spawning, `SignalBus` emits that leave the predicted set).
  - Visual error is smoothed with an exponentially decaying render offset (about 100 ms). The simulation state is never smoothed.
- **Character controller first.** Rigid-body prediction is deferred until the physics plugin exposes save/restore. Jolt has state recorder support; Box2D's equivalent is unclear. **Don't promise predicted physics props in Wave 2.**
- **Predicted spawns** (projectiles) use a client-local provisional ID. They are matched by `(ownerConnection, inputTick, spawnOrdinal)` when the authoritative object arrives, and destroyed if unmatched after about one RTT.

### 8.2 Entity interpolation (remote proxies)

- `SnapshotBuffer<TQuantized>` holds 32 ticks per type for in-scope `Simulated` proxies.
- Render time = `serverTickEstimate − interpDelay`, where `interpDelay = 2 × sendInterval + jitterP95` and adapts slowly.
- Position uses Hermite interpolation (positions plus quantized velocity). Rotation uses slerp.
- Extrapolation is capped at 250 ms, then the proxy freezes. It runs in the `RenderSync` phase and writes to *render* transforms only.

### 8.3 Lag compensation

- `LagCompensator` records, after each server tick, **`HitboxFrame`s for players only**: capsules or OBBs per bone group, flat SoA, in a ring of 64 ticks (power of two).
- **Rewind is a query, not a world mutation.** `Raycast(in Ray, NetTick renderTick, float renderAlpha, Span<HitResult>)` tests against interpolated historical hitboxes. **Never move physics bodies back and forth** (the CS/Source way). That corrupts Jolt's broadphase and is unsafe with parallel waves.
- The client's view tick comes from its input command (`InputTick − interpDelayTicks` plus the alpha it sends). The server clamps the rewind to `MaxUnlag = 200 ms`, which caps peeker's advantage and cheat abuse. Hit confirmation is server-side only.

### 8.4 Dual host, listen server and dedicated server: the same gameplay code

```csharp
var (server, client) = DualHostRunner.Create(
    configureShared: b => b.AddWorld().AddGameplay(),     // identical gameplay registration
    configureServer: b => b.AddNetServer(o => o.Listen(InProcess | Udp)),
    configureClient: b => b.AddNetClient(o => o.Connect(InProcess)),
    sharedJobs: new JobScheduler());                      // fixes N5
runner.Tick(dt);   // server.Tick then client.Tick on one thread (browser); or server on dedicated thread (desktop)
```

- Each side is a full `AibouHost`, with its own `EntityWorld`, clock and service provider. The client host has rendering; the server host doesn't.
- The dedicated server is the same `configureShared` plus the server section, in a console `Main` (Linux/Windows, NativeAOT). This is guarded by a test that builds the server host with **no** Rendering/Platform assemblies loaded.
- **Pure single-player** can use the in-process dual host (always-online parity, recommended) or skip networking entirely (lowest cost). Make that a documented choice.

### 8.5 Casual co-op: listen server, P2P hooks and host migration

- Topology stays **star, host-authoritative**, even "P2P". The host is just a listen server reached over WebRTC. Avoid a full mesh: O(n²) connections and no authority.
- `IHostMigrationPolicy` hooks:
  1. The host periodically streams a **migration blob** (server-only state such as AI and inventories) to a designated backup peer over the Blob stream.
  2. On host loss, peers elect the backup by a deterministic rule (lowest `PeerId` with a live session).
  3. The backup promotes its client world plus the blob into a server world and re-signals through the rendezvous service.
- **Be honest in the docs:** migration loses up to one blob interval of server-only state. Many shipped co-op games simply end the session. Ship the hooks, not a guarantee.

### 8.6 RTS: deterministic lockstep (`Aibou.Networking.Lockstep`)

- The same `INetTransport` and the same `INetInput` stream are used. Commands are scheduled at `turn + InputDelayTurns` (turn = 4–6 ticks, delay ≈ 150–250 ms, adaptive).
- **Server relay is the default.** It avoids NAT problems, gives one clock authority, and adds lightweight anti-cheat. Pure P2P is an option.
- No replication pipeline and no snapshots. Desync detection: every K turns, each peer sends an `XxHash64` over a canonical, ordered walk of `[Deterministic]` components. On mismatch, dump both states for diffing.
- Join-in-progress and rejoin use a **full save blob** (the same serializer as the async layer) plus the command log since that save.
- **Hard requirements:**
  - Gameplay in `Fix64`.
  - No `JobScheduler` parallelism inside lockstep systems unless proven order-independent.
  - No `Dictionary` iteration.
  - No float physics plugins.
- Exit gate: a 1-hour, 8-player, 10,000-unit replay with an identical checksum on **win-x64 CoreCLR, NativeAOT, and browser-wasm**.

### 8.7 Async games: kept out of the real-time layer

- Async play **does not use `INetTransport`.** It reuses only the generated serializers (`NetBitWriter` plus a full-state or command-log encoding) to produce versioned turn payloads that carry the `ProtocolHash`.
- Transport is `HttpClient`, which uses fetch in the browser, against a REST service (Azure Container Apps/Functions). Storage uses optimistic concurrency (Cosmos DB ETag or Table Storage). Notifications use Azure Web PubSub/SignalR.
- Turn validation reuses the **lockstep simulation** server-side: replay the submitted commands on the last state and reject a submission if the resulting hash doesn't match.
- So async = lockstep sim + HTTP persistence, with zero changes to the real-time path.

### 8.8 MMO scale: shards, proxies and authority handoff (`Aibou.Networking.Sharding`)

Lessons from `MultiServerReplication`:
1. A **proxy/gateway looks like a normal server to clients and a normal client to game servers.**
2. Each client has **one primary server** (owns its pawn and receives its inputs and RPCs) and **non-primary servers** that only replicate relevant state.
3. The proxy merges the replicated state into one view.

Adapted design:
- **Spatial shards** start with a static grid partition (dynamic splitting later). Each shard is authoritative for entities whose authority point is inside its region.
- **Border band** width ≥ the maximum interaction radius (weapon range, aggro radius).
- **Server-to-server replication is the normal pipeline.** A neighbouring shard is a `NetConnection` whose filter is "my border band". The receiving shard holds **read-only proxies** (`Role = RemoteAuthority`) of those entities. Cross-shard interactions (damage on a proxy) go as **reliable requests to the authority** and are never applied locally.
- **`AuthorityTransfer` protocol (3-phase, fenced):**
  1. `Prepare(netId, epoch+1, tickT)`: the source freezes the entity at the end of tick T and sends its full state, input-buffer tail and pending reliable events.
  2. `Accept`: the target instantiates the entity as authoritative at `T+1` and acks.
  3. `Commit`: the source demotes to proxy. The **shard directory** updates `netId → (shard, epoch)`. The gateway re-routes the client's inputs to the new primary.
  - Every authoritative message carries the **authority epoch (fencing token)**, and receivers drop stale epochs. This prevents split-brain double authority when a `Commit` is lost.
  - On timeout, abort back to the source (it never stopped being able to resume until `Commit`).
- **Gateway:** terminates the client transport and sends **one connection per client** upstream to its primary shard, with non-primary shards subscribed by interest.
  - The gateway is **soft-state, not truly stateless.** UDP sessions, the reliability window and crypto keys are per gateway. It *is* reconstructible: the session token plus the shard directory let a client reconnect to any gateway and resume after a full-state resend.
  - Don't sell "stateless UDP gateway"; it doesn't exist.
- **Azure deployment:**
  - Dedicated servers on **PlayFab Multiplayer Servers** or **AKS** node pools with public IPs and **Azure Load Balancer (UDP)**.
  - Use **Container Apps for HTTP services only** (matchmaker, token issuer, signaling, async turns). Its ingress is HTTP/TCP, not UDP.
  - The shard directory lives in Redis (hot) or Cosmos DB (durable). Authority leases use a TTL and are renewed by the shard heartbeat.

---

## 9. Phased roadmap

### Wave 1: Foundations and dual host (prerequisite fixes B1–B4)

- **Scope:**
  - World `BeginFrame`/`StepFixed`/`EndFrame`, plus `NetTickDriver`.
  - `SpscRing` and `PacketBufferPool`.
  - `NetBitWriter`/`NetBitReader`.
  - Generator v1: quantize, delta, change mask, `ProtocolHash`.
  - `InProcessNetTransport` with `NetConditioner`.
  - Packet header, acks and Control stream.
  - Full-state plus delta replication with no interest management (everything relevant).
  - `NetEntityMap`.
  - `DualHostRunner`.
  - Layering entries and guardrails.
- **Exit tests:**
  - Bit round-trip property tests: random widths 1–64, quantization error ≤ ½ LSB, smallest-three reconstruction error < 0.001 rad.
  - Fuzzing: 1M random packets cause **no exceptions and no allocations**.
  - Dual host: a 1,000-entity scene converges **bit-exactly** (quantized) under 20% loss, 100 ms ± 30 ms jitter and reordering.
  - Dropped-tick test: a 500 ms hitch on the server leaves `NetTick` equal to wall-ticks.
  - The dedicated-server host loads no Rendering/Platform assembly.
  - 0 B allocated over 10,000 ticks (`GC.GetAllocatedBytesForCurrentThread` on the sim thread, and `GC.GetTotalAllocatedBytes(true)` across all threads).
  - The same tests pass on browser-wasm (single-threaded pump).

### Wave 2: Competitive FPS

- **Scope:**
  - `NetInputBuffer` with redundancy, time dilation and time sync (NTP-style RTT/offset filter).
  - `PredictionController` for the character controller, with replay through `StepFixed`.
  - `InterpolationController`.
  - `LagCompensator` as a query-based rewind.
  - UDP transport with connect tokens and AEAD.
- **Exit tests:**
  - At 0% loss and a fixed 80 ms RTT, there are **0 reconciliation replays** over 10 minutes of scripted bot input (determinism of predicted set).
  - At 5% loss, 150 ms RTT and 30 ms jitter: p99 visual correction < 5 cm, and the input miss rate < 1% after dilation settles.
  - Lag-comp golden test: a shooter at 120 ms RTT hits a strafing target exactly as rendered client-side. Hits beyond `MaxUnlag` are rejected.

### Wave 3: Browser, co-op and lockstep

- **Scope:**
  - `WebSocketNetTransport`.
  - `Aibou.Networking.Web` (WebRTC DataChannel through JS interop) and `Aibou.Plugin.LibDataChannel` (server/desktop).
  - `ISignalingClient` and TURN credential flow.
  - Host-migration hooks and the migration blob.
  - `Aibou.Networking.Lockstep`, `Fix64`, and the async serializer helpers.
- **Exit tests:**
  - A browser client plays against a Linux dedicated server over WebRTC with TURN forced (relay-only ICE policy).
  - Host-migration test: kill the host and the backup resumes within 3 s with ≤ 1 blob interval of state loss.
  - Lockstep cross-platform checksum gate (§8.6).
  - Async turn replay verification rejects a tampered submission.

### Wave 4: MMO scale and sharding

- **Scope:**
  - `SpatialInterestGrid` with hysteresis, the priority accumulator, budget-aware serialization and `ObjectCountLimiter`.
  - Parallel per-connection writes.
  - Shared K-baseline store.
  - Poll frequency classes.
  - `ThreadedTransportPump`.
  - Sharding: S2S replication, `AuthorityTransfer` with epochs, gateway and shard directory.
- **Exit tests:**
  - Ping-pong an entity across a border 1,000 times under 10% S2S loss: never 0 or 2 authorities (an invariant checker samples every tick), and no duplicate `NetEntityId`.
  - A client crossing 3 shards sees no despawn/respawn flicker (hysteresis plus stable IDs).
  - A gateway crash triggers resume on another gateway within 2 s.

### Stress benchmarks (BenchmarkDotNet + soak harness; all with `MemoryDiagnoser`, target **0 B**)

| ID | Benchmark | Target (8-core desktop, Release, NativeAOT where noted) |
|---|---|---|
| S1 | `NetBitWriter` mixed-width write + read | ≥ 1.5 Gbit/s each way |
| S2 | Poll + quantize + diff, 10,000 entities × 3 replicated components, 30% dirty | ≤ 0.6 ms single-thread, ≤ 0.15 ms parallel |
| S3 | Grid update, 10,000 movers, 64 m cells | ≤ 0.25 ms |
| **S4** | **1,000 connections × 10,000 entities**, 30 Hz send, 64 kbit/s per client budget (~267 B/packet), ~150–300 relevant per client, bot movement | **≤ 10 ms per send tick on 8 cores; mean bytes/s per client ≤ budget (±3%); p99 staleness of top-priority (nearby) objects ≤ 2 send intervals; 0 B/tick** |
| S5 | Same as S4, egress totals | Report total egress (≈ 64 Mbit/s target) and compression ratio vs a naive full-state send (expect ≥ 10×) |
| S6 | Reconciliation replay, 16 ticks, local character | ≤ 0.3 ms |
| S7 | Lag-comp raycast, 64 players, 200 ms rewind | ≤ 15 µs per shot |
| S8 | `InProcessNetTransport` 1,200 B packets | ≥ 2M packets/s, 0 B |
| S9 | UDP loopback soak, 1,000 simulated clients (headless bot process), 1 h | 0 B steady state, no Gen2 GCs, server tick p99 ≤ 50% of tick budget |
| S10 | Lockstep 8 × 10,000 units, 1 h | Identical checksums on win-x64 JIT, NativeAOT and browser-wasm |

The soak harness must run the `NetConditioner` profiles (LAN, cable 50 ms, mobile 150 ms/3% loss/40 ms jitter, terrible 300 ms/10%). It fails the build on regression > 10% against stored baselines in `BenchmarkDotNet.Artifacts`.

---

## 10. Risks and non-goals

- **Out of scope:**
  - Replicating `Actor` (managed class) state.
  - Predicted rigid-body physics before Wave 4.
  - Cross-platform float determinism.
  - A "stateless" UDP gateway.
  - Full-mesh P2P.
- **Biggest schedule risk:** native WebRTC on server/desktop (libdatachannel packaging for win-x64 and linux-x64 under NativeAOT). Mitigation: WebSocket as the browser fallback from day one. It's worse under loss, but it ships.
- **Biggest correctness risk:** gameplay code accidentally mutating predicted or replicated state outside `FixedPhysics`. Mitigation:
  - A debug-only checksum of the predicted set before and after variable-dt phases.
  - A later analyzer (AIBOU003): no writes to `[NetComponent]` tables from `PrePhysics`, `PostPhysics` or `RenderSync` systems, enforced via `SystemAccessDescriptor`, which already exists.

---

# Spec addendum: networked rigid bodies and active ragdolls

To ground this section I read `Aibou.Physics` (`IPhysicsWorld3D`, `Physics3DSyncSystem`, `RigidBody3DData`, `SwingTwistConstraint3DDesc`, `Character3DInterpolationSystem`), `SystemWavePlanner`, and the Jolt plugin. The current physics layer has several gaps that make the requested features impossible as-is. Those come first, then the design.

---

## 0b. New findings that block networked physics

| # | Finding (evidence) | Impact | Severity | Fix |
|---|---|---|---|---|
| **P1** | **Simulation and render transforms are the same storage.** `Character3DInterpolationSystem` (PostPhysics) writes interpolated positions into `world.Transforms`, and declares only `Read<CharacterController3DData>`, so its access descriptor is wrong. `Physics3DSyncSystem` drives kinematic bodies *from* `Transforms` on the next tick. | Smoothly decaying the visual error requires an offset that is *visible but never simulated*. Today any visual offset leaks back into physics through `MoveKinematic`, and polling `Transforms` would replicate render-interpolated values. | **Blocking** | Add a render-only channel: a `RenderPoseOffset` component (position and rotation offset) that `Aibou.World.Rendering` applies when building draw/skinning transforms. Simulation never reads it. Replication always reads **physics state**, never `TransformStorage`. Also fix `Character3DInterpolationSystem`'s access descriptor, or move it to the render channel. |
| **P2** | **Velocities aren't stored in the ECS.** `RigidBody3DData` is just `{Body, MotionType}`. Velocity exists only inside Jolt, and only *awake* dynamic bodies are synced back. | Poll-based replication (§7.1) can't see linear or angular velocity, or whether a body is asleep. | **Blocking** | Bridge assembly `Aibou.Networking.Physics`, which on the server copies body state into a `NetBodyState` component (§8.9.2). |
| **P3** | **`IPhysicsWorld3D` has no batch state access, no sleep control and no joint motors.** State is read and written one P/Invoke per field (Get/Set position, rotation, linear and angular velocity). There's no way to put a body to sleep. `SwingTwistConstraint3DDesc` has limits but no motor or target. | 4–8 interop calls per body per tick, which blows the CPU budget at about 500 bodies. You can't reproduce at-rest state on clients. **Active ragdolls can't be built at all** without joint drives. | **Blocking for ragdolls** | Add the physics API in §8.9.1. |
| **P4** | **`Step` advances the whole world, and there's no save/restore.** | Per-body rollback and re-simulation (the CSP model in §8.1) is **impossible for physics bodies.** Re-simulating the whole world N ticks for each correction costs about N × the server step. | **Design constraint** | Use state synchronization with visual smoothing for physics (§8.9.3), not rollback. Full-world rollback (Rocket League style) is an opt-in capability for small body counts only (§8.9.6). |
| **P5** | **The tick driver bypasses the clock's interpolation alpha.** Once `NetTickDriver` owns fixed stepping (§3), `SimulationClock.FixedInterpolationAlpha` is no longer updated, and the existing interpolation systems read it. | Render interpolation breaks on both client and server. | Non-blocking (but bites in Wave 1) | Add `SimulationClock.SetExternalInterpolationAlpha(float)` (or `PublishFixedStep(stepIndex, alpha)`). `NetTickDriver` calls it every frame. |
| **P6** | **Within a phase, order is registration order.** `SystemWavePlanner` keeps systems in the order they were added and only splits waves on access conflicts. | The client-side apply system must run *before* `Physics3DSyncSystem.Step`, and the server-side capture system *after* it. Getting this wrong introduces one tick of latency that is hard to see. | Non-blocking | The bridge registers its systems through one `AddNetworkedPhysics()` extension that inserts them around the sync system in the right order. Add a test that asserts the wave order. |

---

## 8.9 Networked physics and active ragdolls

### 8.9.1 Physics API additions (`Aibou.Physics`, backend-agnostic, AOT-safe)

```csharp
public struct BodyState { public Vector3 Position; public Quaternion Rotation; public Vector3 LinearVelocity; public Vector3 AngularVelocity; public bool Awake; }

public interface IPhysicsWorld3D {
    // batched, zero-alloc, one interop call per batch
    void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states);
    void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states); // Awake=false => deactivate
    void DeactivateBody(PhysicsBodyHandle handle);

    // joint drives for active ragdolls
    void SetJointDrive(PhysicsConstraintHandle joint, in JointDrive drive);   // target orientation in constraint space + stiffness/damping/maxTorque
    void SetJointDrives(ReadOnlySpan<PhysicsConstraintHandle> joints, ReadOnlySpan<JointDrive> drives);
}
public struct JointDrive { public Quaternion TargetLocal; public float Stiffness, Damping, MaxTorque; public JointDriveMode Mode; } // Off | Position | Velocity

public interface IPhysicsWorldSnapshot { int SaveState(Span<byte> dst, PhysicsStateFilter f); void RestoreState(ReadOnlySpan<byte> src); } // OPTIONAL capability (§8.9.6)
```

The Jolt backend maps `SetJointDrive` onto swing-twist constraint motors (target orientation in constraint space, with swing/twist motor state set to Position). `IPhysicsWorldSnapshot` maps onto Jolt's state recorder.

⚠️ **Verify first** that the `JoltPhysicsSharp` binding exposes swing-twist motor settings, the target-orientation API and `SaveState`. If it doesn't, the fallback for drives is a PD controller that calls `AddAngularImpulse` per limb per tick. That works with today's API, but it's less stable at low tick rates and with stiff drives.

Box2D needs the same 2D subset: batched state, sleep, and revolute motors.

### 8.9.2 Layering

```
Aibou.Networking.Physics  -> Aibou.Core, Aibou.World, Aibou.Physics, Aibou.Networking
```

Add it to `AllowedDependencies`. Its closure must not contain `Aibou.Plugin.*`, so the backend is selected only through `IPhysicsWorld3D`. `Aibou.Networking` itself stays physics-free, which matches §2.

Components (all `[NetComponent]`, generated serializers):

```csharp
[NetComponent(Priority = 1.0f)] public partial struct NetBodyState {      // server writes after Step, from ReadBodyStates
  [NetQuantizePosition(CellRelative = true, Resolution = 1f/512f)] public Vector3 Position;    // ~2 mm
  [NetQuantizeRotation(BitsPerComponent = 10)]                     public Quaternion Rotation; // 32 b smallest-three
  [NetQuantize(Min = -64, Max = 64, Bits = 12)]                    public Vector3 LinearVelocity;  // ~3 cm/s
  [NetQuantize(Min = -32, Max = 32, Bits = 11)]                    public Vector3 AngularVelocity; // ~3 °/s
  [NetBool]                                                        public bool AtRest;
}
```

**Quantize on the server too.** After capture, the server writes the quantized state back into its own bodies (Glenn Fiedler's approach). Server and client then extrapolate from *identical* inputs, which removes systematic drift and cuts correction jitter by about an order of magnitude. Only replicated bodies are snapped this way, and the threshold is below 2 mm, so gameplay doesn't change. Make it a per-class toggle, default **on** for co-op props and **off** for precision stacking puzzles until profiled.

### 8.9.3 Authority models (choose per body class, not per game)

| Model | Who simulates | Client feel | Cheat resistance | Use for |
|---|---|---|---|---|
| **A. Server-auth + interpolation** | Server only. Client bodies are kinematic, driven from `SnapshotBuffer`. | Correct but delayed by RTT/2 + interpolation delay (~100–150 ms). | High | Far or background props, competitive modes, ragdolls of remote players at mid/far tier |
| **B. Server-auth + client state-sync (default for co-op)** | Both run Jolt. The client keeps its local bodies dynamic and, on each snapshot, **hard-sets the physics state** (extrapolated to client time `T + RTT/2` by stepping only that body's velocity, not the world). The visual error goes into `RenderPoseOffset`. | Immediate local interaction (push a ball and it moves now), with occasional smooth corrections | Medium-high | Props near the local player, vehicles, remote ragdolls at near tier |
| **C. Distributed (owner) authority** | The interacting client becomes temporary authority for a body (or its own ragdoll). It sends `NetBodyState` upstream, the server validates and relays. Authority returns to the server when the body is at rest or after a timeout. | Best feel, with zero-latency carry and throw | Low (trusted co-op only) | Held or carried items, *Peak*-style climbing, your own active ragdoll in friends-only lobbies |

Authority for model C uses the **same epoch-fenced `AuthorityTransfer`** as sharding (§8.8): `Request → Grant(epoch) → Release`. The server rejects any upstream state with a stale epoch. When two clients contest a body, the server stays authoritative, falls back to model B, and returns `Deny`. Validation runs on the server per update:
- Maximum speed and acceleration per class.
- Teleport distance less than speed × Δt plus slack.
- Position inside the world bounds.

On violation, authority is revoked and the client is snapped back.

Mixing models across interacting bodies needs one rule. **A body pushed by a client-authoritative body is still server-authoritative.** The server sees the authoritative body's state and the contact. The client's local push (model B) is a prediction, and the server corrects it if they disagree. This avoids the "everyone owns everything" chaos.

### 8.9.4 Smooth visual error decay (no hard snaps)

On the client, per replicated body, when a correction arrives:

```
oldVisual   = physicsPose + renderOffset            // what the player currently sees
apply server state (WriteBodyStates batch)          // physics is now correct immediately
renderOffset = oldVisual - newPhysicsPose           // position delta, rotation delta (q_old * inverse(q_new))
each render frame: renderOffset *= exp(-dt / tau)   // tau_pos ≈ 0.10 s; tau_rot ≈ 0.08 s
```

- **Adaptive tau:** shorter for small errors (< 5 cm: 0.05 s), longer for large ones (> 50 cm: 0.2 s). This avoids both rubber-banding and swimming.
- **Teleport threshold:** above 2 m or 90°, or on a server teleport flag, set `renderOffset = 0` and snap.
- **Never smooth velocity.** Physics always runs on the true state. The offset lives only in `RenderPoseOffset`, which is why fixing P1 is a prerequisite.
- **Depenetration guard:** a hard set can place a body inside another, and Jolt then resolves it violently. The bridge clamps each corrected body's depenetration velocity (through a backend setting or a post-step velocity clamp for N ticks after a correction) and prefers corrections when the body isn't in contact.

### 8.9.5 Active ragdolls: compressed replication

Representation: one ragdoll is one entity with a `NetRagdoll` component plus up to 16 limb bodies connected by swing-twist joints with drives. Limbs are **not** separate replicated entities, which saves 16× the entity headers and scope bookkeeping.

```csharp
[NetComponent(Priority = 2.0f)] public unsafe partial struct NetRagdoll {
  public NetBodyState Root;                                  // pelvis: full state (~150 b with deltas typically 40–90 b)
  [NetFixedArray(16)] public NetLimbRotation Limbs;          // local rot vs parent, smallest-three 2+3×9 = 29 b each
  [NetFixedArray(16)] public NetLimbAngVel   LimbAngVel;     // optional, near tier only: 3×7 b
  public ushort LimbChangeMask;                              // generated per-limb dirty bits
  [NetQuantize(0, 1, 6)] public float MuscleStrength;        // global drive multiplier (knock-out = 0)
  [NetEnum] public RagdollMode Mode;                         // Animated | Active | Limp | Grabbing | GetUp (3 b)
  public NetEntityRef GrabTargetL, GrabTargetR;              // + 2×(limb idx 4 b + local anchor 3×8 b)
  public ushort AnimTargetId; [NetQuantize(0,1,8)] public float AnimTime; // pose-intent driver
}
```

**Bandwidth tiers**, assigned by the prioritizer per connection with hysteresis:

| Tier | Contents | Bits per update (typical / worst) | Client behaviour |
|---|---|---|---|
| **Near** (< 15 m, or the owner, or interacting) | Root full state, changed limbs (29 b each), limb angular velocity, mode/strength/grabs | ~250 / ~900 b (≈ 30–110 B) | Model B: hard-set root, and set limbs through `WriteBodyStates` with derived world poses, plus visual decay |
| **Mid** (15–40 m) | **Root + impulse/intent:** root state, mode, strength, anim target and time, plus reliable `RagdollImpulse` events (limb idx, impulse 3×10 b) on hits | ~90 / 150 b (≈ 12–19 B) | Client runs its own active ragdoll locally, driven by the same anim target, pins the root to the server root with a soft spring, and applies the replicated impulses. The limb pose is plausible, not exact. |
| **Far** (> 40 m) | Root position and rotation only, at a lower rate (priority accumulator) | ~60 b | Kinematic animated mesh, no ragdoll simulation (saves client CPU) |

The limb change mask plus delta-against-baseline (§7.1) means a ragdoll standing in an idle pose costs **only the root's changes**. A ragdoll lying at rest costs **0 bits** after the `AtRest` ack.

Budget check (*Fall Guys* scale): 60 players, 30 Hz send, about 8 near / 20 mid / 32 far.
- Near: 8 × 60 B = 480 B.
- Mid: 20 × 16 B = 320 B.
- Far: 32 × 8 B ≈ 256 B, but rate-limited to about 1/3, so roughly 85 B.

That is about **0.9 KB per packet**. It fits in the 1,200 B MTU, but **not** a 64 kbit/s budget (267 B per packet). Co-op physics needs a **192–256 kbit/s** class budget per client (still trivial for broadband), or 20 Hz near and 10 Hz mid. Make it a named connection-class preset, `CoopPhysics`, and don't reuse the MMO default.

**Your own ragdoll (local player):**
- **Trusted co-op:** model C. The client simulates its own active ragdoll with zero latency and sends `NetRagdoll` at the near tier. The server validates the root and relays to others.
- **Competitive or untrusted:** server-authoritative. The client sends inputs; the server drives the ragdoll and replicates it. Locally, the client predicts only the **root controller** (a capsule or character-controller proxy through §8.1 prediction, which is rollbackable because it isn't a Jolt rigid body). Limbs follow through local drives, and divergence goes into the render offset. Expect roughly *Human: Fall Flat*-level latency on fine limb control. Document that honestly.
- Grabbing another player is always **server-arbitrated.** The grab is a reliable request. The server creates the joint between the two ragdolls, and both are temporarily treated as server-authoritative (model C is suspended for the grabbed player) until release.

### 8.9.6 Optional: full physics rollback (Rocket League style)

Only behind `IPhysicsWorldSnapshot`, and only for **small, isolated physics scenes** (fewer than about 64 dynamic bodies). The client snapshots the world every tick into a ring (`SaveState` with a filter that excludes static bodies), restores on mismatch, and re-steps N ticks.

Cost is N × step(scene). Gate it with a benchmark (S13). It requires **same-binary determinism** of the backend, meaning Jolt built with cross-platform determinism if browser clients are in the mix. Treat it as an explicit later experiment, not a Wave 3 promise.

### 8.9.7 Lag compensation interplay

`LagCompensator` hitbox frames record **limb capsules** for near-tier ragdolls, taken from server physics after `Step`. Hits on a ragdoll produce a server-side `AddImpulse` on the limb and a replicated `RagdollImpulse` event, so mid-tier clients see the reaction too.

---

## Roadmap delta

- **Wave 2 (prerequisites):**
  - P1: the render-pose channel.
  - P5: interpolation alpha publishing.
  - P3 partial: batched `Read`/`WriteBodyStates` and `DeactivateBody`.
  - `Aibou.Networking.Physics` with model A for props.
- **Wave 3 (co-op physics):**
  - Model B state sync, visual error decay, at-rest replication and server-side quantization.
  - Model C ownership with epoch fencing and validation.
  - Joint drives (P3) and `NetRagdoll` with the three tiers, plus the `CoopPhysics` connection class.
- **Later / experimental:** `IPhysicsWorldSnapshot` rollback (§8.9.6).

**New exit tests:**
1. **Stack test:** a 10×10 box pyramid collapsed on the server under 5% loss and 150 ms RTT. The client's final rest poses match the server within 1 cm and 2°, and once at rest, bandwidth for the stack goes to **0 B/s**.
2. **Push test:** under model B, the local player pushes a ball at 100 ms RTT. Visible response comes on the next client frame, and the p99 per-frame visual correction is < 3 cm (no visible snapping).
3. **Ownership test:** two clients grab the same crate in the same tick. Exactly one `Grant` is issued, and the stale-epoch state from the loser is rejected (counted in metrics).
4. **Ragdoll tiering:** a ragdoll walking from 5 m to 60 m transitions near → mid → far with no pop larger than the decay threshold, and the per-tier byte costs match the table within ±15%.
5. **Render-channel invariant:** over 10,000 corrected ticks, simulation transforms never contain `RenderPoseOffset` contributions. Check this with a debug checksum of simulation transforms with the offset system on vs off.

**New benchmarks** (0 B steady-state, same harness):

| ID | Benchmark | Target |
|---|---|---|
| S11 | Server capture: `ReadBodyStates` + quantize + diff for 2,000 dynamic bodies (500 awake) | ≤ 0.4 ms, 1 interop call per batch |
| S12 | 60-player co-op: 60 active ragdolls × 16 limbs + 1,500 props, 60 Hz server tick, 30 Hz send | Server tick ≤ 8 ms on 8 cores (Jolt step included). Mean ≤ 200 kbit/s per client. Client apply plus decay ≤ 1 ms. |
| S13 | Optional rollback: 64 bodies, `SaveState` + restore + 8-tick re-step | Report it. Go/no-go threshold ≤ 2 ms. |

**Biggest new risk:** whether the `JoltPhysicsSharp` binding exposes motors, `SaveState` and batched state access. Spike it in the first week of Wave 2. If the binding lacks them, the options are to upstream them or keep a thin native shim in `Aibou.Plugin.Jolt`. The `IPhysicsWorld3D` contract above stays the same either way.
