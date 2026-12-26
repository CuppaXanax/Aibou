using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Vfx;

/// <summary>
/// Manages and steps a collection of <see cref="ParticleEmitter"/> and <see cref="RibbonTrail"/> instances
/// with zero steady-state managed allocations.
/// </summary>
public sealed class VfxSystem : IWorldOriginShiftListener
{
    private readonly List<ParticleEmitter> _emitters = [];
    private readonly List<VfxEffectInstance> _effects = [];
    private readonly List<RibbonTrail> _ribbons = [];

    /// <summary>Gets the number of registered particle emitters.</summary>
    public int EmitterCount
    {
        get
        {
            int count = _emitters.Count;
            foreach (var effect in _effects)
            {
                count += effect.Emitters.Length;
            }

            return count;
        }
    }

    /// <summary>Gets the number of registered ribbon trails.</summary>
    public int RibbonCount => _ribbons.Count;

    /// <summary>Gets the total number of currently active particles across all registered emitters.</summary>
    public int TotalActiveParticles
    {
        get
        {
            int total = 0;
            for (int i = 0; i < _emitters.Count; i++)
            {
                total += _emitters[i].ActiveCount;
            }

            foreach (var effect in _effects)
            {
                foreach (var emitter in effect.Emitters)
                {
                    total += emitter.ActiveCount;
                }
            }

            return total;
        }
    }

    /// <summary>Creates and registers an independent instance of a compiled effect.</summary>
    public VfxEffectInstance AddEffect(VfxEffect effect, uint seed = 0x12345678u)
    {
        var instance = new VfxEffectInstance(effect, seed);
        _effects.Add(instance);
        return instance;
    }

    /// <summary>Unregisters an effect without clearing its particles.</summary>
    public bool RemoveEffect(VfxEffectInstance instance) => _effects.Remove(instance);

    /// <summary>
    /// Creates, registers, and returns a new <see cref="ParticleEmitter"/> from <paramref name="descriptor"/>.
    /// </summary>
    /// <param name="descriptor">Emitter configuration descriptor.</param>
    /// <param name="seed">Deterministic PRNG seed for the emitter.</param>
    /// <returns>The created and registered <see cref="ParticleEmitter"/>.</returns>
    public ParticleEmitter AddEmitter(VfxEmitterDescriptor descriptor, uint seed = 0x12345678u)
    {
        ParticleEmitter emitter = new(descriptor, seed);
        _emitters.Add(emitter);
        return emitter;
    }

    /// <summary>Registers an existing <see cref="ParticleEmitter"/> with this system.</summary>
    /// <param name="emitter">Emitter instance to register.</param>
    public void AddEmitter(ParticleEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        emitter.EnsureStandalone();
        _emitters.Add(emitter);
    }

    /// <summary>
    /// Creates, registers, and returns a new <see cref="RibbonTrail"/>.
    /// </summary>
    /// <param name="capacity">Maximum number of trail anchor points.</param>
    /// <param name="lifetimeSeconds">Anchor point lifetime in seconds.</param>
    /// <param name="baseWidth">Base ribbon width in world units.</param>
    /// <returns>The created and registered <see cref="RibbonTrail"/>.</returns>
    public RibbonTrail AddRibbon(int capacity = 64, float lifetimeSeconds = 1f, float baseWidth = 0.25f)
    {
        RibbonTrail ribbon = new(capacity, lifetimeSeconds, baseWidth);
        _ribbons.Add(ribbon);
        return ribbon;
    }

    /// <summary>Registers an existing <see cref="RibbonTrail"/> with this system.</summary>
    /// <param name="ribbon">Ribbon instance to register.</param>
    public void AddRibbon(RibbonTrail ribbon)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        _ribbons.Add(ribbon);
    }

    /// <summary>
    /// Advances all registered emitters and ribbon trails by <paramref name="deltaTime"/> seconds with zero steady-state allocations.
    /// </summary>
    /// <param name="deltaTime">Simulation time step in seconds.</param>
    /// <param name="onEvent">Optional particle event callback forwarded to each emitter.</param>
    public void Step(float deltaTime, Action<VfxParticleEvent>? onEvent = null)
    {
        for (int i = 0; i < _emitters.Count; i++)
        {
            _emitters[i].Step(deltaTime, onEvent);
        }

        foreach (var effect in _effects)
        {
            effect.Step(deltaTime, onEvent);
        }

        for (int i = 0; i < _ribbons.Count; i++)
        {
            _ribbons[i].Update(deltaTime);
        }
    }

    /// <summary>Applies a world-origin shift to all registered world-space particle emitters.</summary>
    /// <param name="localShiftDelta">Translation to apply to local world-space positions.</param>
    /// <param name="newOrigin">Updated global world origin.</param>
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        for (int i = 0; i < _emitters.Count; i++)
        {
            _emitters[i].OnOriginShifted(localShiftDelta, in newOrigin);
        }

        foreach (var effect in _effects)
        {
            effect.OnOriginShifted(localShiftDelta, in newOrigin);
        }
    }

    /// <summary>Removes all registered emitters and ribbon trails from this system.</summary>
    public void Clear()
    {
        _emitters.Clear();
        _effects.Clear();
        _ribbons.Clear();
    }
}
