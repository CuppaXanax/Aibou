namespace Aibou.VFX;

/// <summary>A reusable CPU effect compiled from a <see cref="VFXEffectBuilder"/>.</summary>
public sealed class VFXEffect
{
    internal VFXEffect(object layout, Func<object>[] parameters, EmitterPlan[] plans,
        float step, int maxSteps, int maxSpawns, int maxEvents)
    {
        Layout = layout;
        Parameters = parameters;
        Plans = plans;
        FixedDeltaTime = step;
        MaxSteps = maxSteps;
        MaxSpawns = maxSpawns;
        MaxEvents = maxEvents;
    }

    internal object Layout { get; }
    internal Func<object>[] Parameters { get; }
    internal EmitterPlan[] Plans { get; }
    internal int MaxSteps { get; }
    internal int MaxSpawns { get; }
    internal int MaxEvents { get; }

    /// <summary>Gets the simulation interval in seconds.</summary>
    public float FixedDeltaTime { get; }
}
