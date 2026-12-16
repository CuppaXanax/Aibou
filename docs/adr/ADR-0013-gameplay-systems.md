# ADR-0013: Gameplay systems, from playable demos to a standard library

> Aibou should make the simple thing simple, the expensive thing visible,
> the dangerous thing explicit, and the sophisticated thing possible.

## Status

**Proposed.** This is a design speclet, not a shipping API, package plan or
prerequisite for building games. The C# below illustrates how we want gameplay
to read. **Build the demos first. Extract the standard library over time.**

## Context

The engine is responsible for the complexity of execution. The game developer
is responsible for expressing intent. Building a systems-programming-grade
engine should not make systems programming a requirement for making a game.

Gameplay should feel like idiomatic C#. Composition should feel like ASP.NET
Core. A Unity developer should recognize the authoring workflow, and an Unreal
developer should recognize the gameplay roles. Simulation should still offer
the performance characteristics of a purpose-built data-oriented engine.

We already have a starting point. The [jam game](../../templates/Jam/Game.cs)
expresses loading, updating and drawing separately from its [frame loop](../../templates/Jam/GameLoop.cs).
Where a game needs a world, [Actor](../../src/world/Aibou.World/Actor.cs)
forwards transform and component operations to its entity rather than keeping
a second copy. Preserve both choices.

## Proposed decision

### Work top down from games

1. **Make a mechanic playable in a demo.** Keep its rules, tuning and first
   implementation in the game. Start with ordinary C# and existing public APIs.
2. **Try the idea in a different game.** Compare what repeats and what changes.
   A platformer and a top-down adventure might share input binding and possession
   lifetimes without sharing a movement model. Extract the former, not a universal
   character controller with switches for both.
3. **Promote the smallest useful contract.** Move proven mechanics or plumbing
   into an opt-in library, migrate the demos to consume its public surface, and
   keep them playable as examples. Document ownership, timing, costs and failure
   modes. Keep game-specific policy replaceable.
4. **Automate proven patterns.** Generate repetitive bindings once the manual
   path is understood. Use analyzers for mistakes visible in source, runtime
   tests for lifecycle and behavior, and measurements for performance claims.

If an abstraction makes the next demo harder to write, revise it or leave it
local. A playable game is progress even when it produces no new framework API.

### One engine, three programming models

| Model | Typical use | Developer works with |
| --- | --- | --- |
| Gameplay | Players, doors, quests, UI | Actors, behaviors, events, coroutines, ordinary C# |
| Simulation | Crowds, combat, networking | Components, queries, systems, jobs |
| Engine | Runtime and backend implementation | Spans, native memory, explicit ownership, SIMD |

These are choices within one game, not separate runtimes or a migration path
every team must follow. A developer should be able to ship an entire game in
the first model. A simulation should not need a managed actor per entity.

Keep [ADR-0007's hybrid world](ADR-0007-hybrid-world-model.md) and
[ADR-0009's opt-in layers](ADR-0009-layered-opt-in-composition.md). Gameplay
can build on the world, runtime, physics, content, networking and rendering
services. Those services must not depend on gameplay. A small game can still
choose a plain update loop without a world.

### What authoring should feel like

```csharp
public sealed partial class Player : Character
{
    [Editable, Range(1, 20)]
    public float MoveSpeed { get; set; } = 6f;

    [Editable]
    public float JumpHeight { get; set; } = 2f;

    [Asset]
    public AudioClip JumpSound { get; set; } = default!;

    [Input("Move")]
    private void Move(Vector2 direction)
    {
        Movement.Move(direction * MoveSpeed);
    }

    [Input("Jump", Trigger.Pressed)]
    private void Jump()
    {
        if (!Movement.IsGrounded)
        {
            return;
        }

        Movement.Jump(JumpHeight);
        Audio.Play(JumpSound);
    }
}
```

The author decides when jumping is allowed and what it sounds like. They
should not have to register entities, select allocators, poll devices, resolve
services, wire up a physics world or implement serialization to do that.

A rotating pickup should not need its own actor subclass:

```csharp
public sealed partial class Spin : Behavior
{
    [Editable]
    public float DegreesPerSecond { get; set; } = 90f;

    public override void Update(float deltaTime)
    {
        Transform.RotateY(DegreesPerSecond * deltaTime);
    }
}
```

### Inheritance for identity. Composition for capabilities. Systems for scale.

| Concept | Responsibility |
| --- | --- |
| `Actor` | Identity, lifecycle, composition and access to the entity's transform |
| `Pawn : Actor` | Something a controller can possess |
| `Character : Pawn` | A pawn with a ready-to-use movement capability |
| `Controller : Actor` | Decides what a pawn should do; `PlayerController` and `AIController` supply different intent |
| `CameraActor`, `Trigger` | Specialized actors for viewpoints and spatial interactions |
| `Behavior` | Reusable managed logic such as movement, animation, audio or interaction |
| Component | Data-oriented state |
| System | Batched processing of that state |
| Prefab | Reusable authored composition |
| `GameMode` | Rules and session policy |
| `GameState` | Shared state of the current game |
| `PlayerState` | Per-player state that can outlive the possessed pawn |

These roles are a vocabulary, not a required object graph. A controller can
switch pawns without moving player identity into the pawn. A door can use
animation without inheriting from a character. An actor and a system operating
on the same entity must see the same authoritative state, not transforms that
need synchronizing between two worlds.

### Generate the plumbing, not the gameplay

```csharp
public sealed partial class Door : Actor
{
    [Editable]
    public float OpenDuration { get; set; } = 0.5f;

    [SaveGame]
    public bool IsOpen { get; private set; }

    [OnEvent<Interact>]
    private void Toggle()
    {
        IsOpen = !IsOpen;
        Animator.Play(IsOpen ? "Open" : "Close", OpenDuration);
    }
}
```

The door owns the rule. The framework should know how to construct, inspect,
schedule, persist and retire it. Prefer Roslyn-generated, NativeAOT-compatible
bindings and actionable diagnostics over per-frame reflection.

| Author writes | Aibou generates or manages |
| --- | --- |
| `[Editable]`, `[Range]` | Inspector metadata, typed accessors and validation |
| `[Asset]` | Typed references, dependency and cooking manifests, loading and lifetime |
| `[Input]` | Action binding, trigger validation and detachment on loss of control |
| `[Replicated]` | Bindings, codecs and change tracking for supported component types |
| `[SaveGame]` | Serialization metadata and persistence bindings for selected state |
| `[RequireComponent<T>]` | Composition requirements and missing-dependency diagnostics |
| `override Update()` | Registration in the declared frame phase |
| `override FixedUpdate()` | Scheduling on the existing fixed-step clock |
| `[OnEvent<T>]` | Typed subscription, dispatch and cleanup |
| `[Inject]` | Construction-time dependency binding, not service lookup in each tick |

Validate what is known at build time, such as handler signatures. Validate
authored references during cooking and actual service availability at startup.
An asset reference should not change because a loose development file became
a packed resource or a browser download.

Follow [ADR-0012](ADR-0012-framework-contracts.md): register once, make phase
and lifetime explicit, and unwind partial startup. Despawning a door must end
its subscriptions. Reloading its material must not recreate the door or reset
`IsOpen`. Diagnostics should point to the author's declaration, not generated
code.

Generators cannot turn arbitrary managed C# into deterministic, parallel,
allocation-free simulation while preserving its semantics. They can bind a
query, check declared access and flag unsupported patterns. They cannot infer
that a callback has no side effects or decide a game's replication policy.

### Optimize the expensive subsystem, not the entire programming model

Start with a hundred fireflies:

```csharp
public sealed partial class Firefly : Actor
{
    public Vector3 Velocity { get; set; }

    public override void Update(float deltaTime)
    {
        Position += Velocity * deltaTime;
    }
}
```

If profiling a scene with 100,000 fireflies shows that individual callbacks
are expensive, move just their movement into a query over world data:

```csharp
public partial struct FireflyMovement : ISystem
{
    public void Execute(ref Position position, in Velocity velocity, float deltaTime)
    {
        position.Value += velocity.Value * deltaTime;
    }
}
```

Bind `Position` to the authoritative transform, declare velocity read-only,
and schedule the system **instead of** the actor callback in the equivalent
phase. Compare motion for the same time steps and measure the result. The
counts illustrate a design pressure, not benchmark results or a cutoff.

The player remains a `Character`. Doors remain actors. Inventory still uses
ordinary collections, and UI still uses events.

### Compose a game like an ASP.NET Core application

```csharp
var builder = GameApplication.CreateBuilder(args);

builder
    .AddGameplay()
    .AddPhysics3D()
    .AddAudio()
    .AddInput()
    .AddRendering(options =>
    {
        options.ClearColor = Color.CornflowerBlue;
    });

using var game = builder.Build();
game.MapScene<MainMenu>("menu");
game.MapScene<Forest>("forest");
game.Run("menu");
```

```csharp
public sealed class Forest : GameScene
{
    public override void OnEnter()
    {
        Spawn<Player>(new Vector3(0, 1, 0));
        Spawn<Sun>();
        Spawn<FollowCamera>();
    }
}
```

F5. CornflowerBlue. You're making a game. Scene mapping should compose the
existing runtime and scene lifetimes, not introduce another host or clock.
The example opts into 3D physics; a 2D game should not pay for it.

### Candidate library boundaries

Start with `Aibou.Gameplay` as a conceptual home. Group responsibilities
under it only as the demos need them:

- **Object model:** `Actors`, `Behaviors`, `Characters`, `Controllers`.
- **Player experience:** `Input`, `Cameras`, `Interaction`, `Abilities`, `Animation`.
- **State exchange:** `Persistence`, `Networking`.
- **Build tooling:** `Generators`, `Analyzers`.

These are not fourteen NuGet packages. Split assemblies when dependencies,
deployment costs or independent consumption justify the boundary, not because
a namespace appears here.

## Consequences

Early demos may duplicate small pieces of code. That is preferable to freezing
the first game's rules into the engine. Generated bindings also add tooling
and debugging costs; keep their behavior inspectable and the underlying APIs
usable directly.

Judge each extraction by what gets easier in a real game, what remains
replaceable, and what an application that opts out still pays. The desired
answer to the last question is **nothing**.
