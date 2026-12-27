namespace Aibou.VFX;

/// <summary>
/// Describes a scheduled burst of particles emitted at a specific timestamp with optional repeat cycles.
/// </summary>
/// <param name="Time">Trigger time in seconds relative to the start of the emitter cycle.</param>
/// <param name="Count">Number of particles spawned per burst cycle.</param>
/// <param name="Cycles">Total number of burst cycles to trigger (minimum 1).</param>
/// <param name="Interval">Delay in seconds between consecutive burst cycles.</param>
public readonly record struct VFXBurst(float Time, int Count, int Cycles = 1, float Interval = 0f);
