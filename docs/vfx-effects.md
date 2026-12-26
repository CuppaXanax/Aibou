# Authoring CPU particle effects

Build once, then instantiate once per source. This example turns falling sparks
into smaller embers at their actual bounce locations. The game can change the
wind on one instance without rebuilding the effect or touching other instances.

```csharp
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Vfx;

var fade = new FloatCurve();
fade.AddKey(0, 1);
fade.AddKey(1, 0);

var builder = new VfxEffectBuilder()
    .FixedStep(1f / 60, maxSteps: 8)
    .Budget(maxSpawns: 128, maxEvents: 64);
var wind = builder.Parameter(Vector3.Zero);
var intensity = builder.Parameter(40f);
var heat = builder.Parameter(new Vector4(1, 0.4f, 0.1f, 1));

VfxEffect sparks = builder
    .Emitter("jet", e => e.Capacity(256).Rate(intensity).Burst(12)
        .Shape(VfxEmitterShape.Cone, Vector3.One, coneAngle: 0.4f)
        .Speed(2, 4).Lifetime(1.2f, 1.8f).Size(0.04f, 0.09f, fade)
        .Spawn((ref VfxParticle p, in VfxModuleContext c) => p.Color = c.Get(heat))
        .Accelerate(new Vector3(0, -10, 0)).Accelerate(wind).Drag(0.3f)
        .Floor(0, restitution: 0.25f)
        .On(VfxParticleEventKind.Collision, "ember", count: 3, inheritVelocity: 0.5f))
    .Emitter("ember", e => e.Capacity(512).Speed(0.1f, 0.5f)
        .Lifetime(0.2f, 0.6f).Size(0.02f, 0.05f, fade)
        .Color(new Vector4(1, 0.2f, 0.05f, 1))
        .Spawn(static (ref VfxParticle p, in VfxModuleContext c) =>
        {
            p.Velocity.Y = MathF.Abs(p.Velocity.Y);
            p.AngularVelocity = 8 * c.NextFloat();
        })
        .Update(static (ref VfxParticle p, in VfxModuleContext c) =>
            p.Color.W = 1 - p.NormalizedAge))
    .Build();

var system = new VfxSystem();
var fountain = system.AddEffect(sparks, seed: 42);
fountain.GetEmitter("jet").Position = Vector3.UnitY;

// Each frame, before reading emitter.ActiveParticles for rendering:
fountain.Set(wind, new Vector3(0.8f, 0, 0));
system.Step(1f / 60);
```

## Execution contract

- New stacks are world-space, with zero gravity and no automatic emission
  unless given a rate or burst. By default bursts repeat on the descriptor's
  five-second cycle. Use `.Duration(1)` for one second of non-looping emission.
  Turning off `IsPlaying` stops incoming spawns but existing particles still age.
- `Build()` snapshots curves, bursts and module order. Parameters are typed
  handles, not names. Keep handles from the same builder; each instance has
  independent unmanaged values. Delegates are shared, so avoid captured mutable
  state. Only construction allocates in the runtime; custom code and observers
  are responsible for their own allocations and deterministic behavior.
- Each tick visits emitters in declaration order. Existing particles age,
  expire, sample size/color curves, then run update modules (including forces)
  in order **before** motion and floor response. Set `Alive = 0` during update
  to trigger death immediately. New particles run spawn modules after shape,
  size, color and inherited velocity initialization; clearing `Alive` here
  cancels the spawn without events but consumes its reserved budget.
- Spawn, collision and death routes queue requests in order. After every
  emitter has stepped, the queue drains breadth-first, including newly routed
  events. `c.Source` exposes the triggering event only during routed spawn.
  Each route consumes a slot for the whole tick, so cycles cannot recurse or
  run forever. Normal emission gets first access to the shared spawn budget.
  Requests beyond the event budget and particles beyond spawn/pool limits
  are discarded, not delayed; see `DroppedEvents` and `DroppedSpawns`.
- Step **either** the system **or** a standalone `new VfxEffectInstance(sparks)`,
  not both. Excess whole steps above `maxSteps` are discarded; fractional time
  carries forward. `Reset()` rewinds time, pools and seeds, not live parameters
  or transforms. For replay, supply the same inputs at the same ticks.
  Do not modify registration, pools or descriptors from callbacks.
- This stack runs C# on the CPU; it does not translate delegates to shaders.
  `Emitters` exposes ordinary `ParticleEmitter` pools for consumers. Use
  `system.RemoveEffect(fountain)` to unregister one instance.
