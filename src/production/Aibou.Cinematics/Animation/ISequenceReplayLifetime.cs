namespace Aibou.Cinematics.Animation;

/// <summary>Owns the spawned root instance used by a stateful sequence replay session.</summary>
public interface ISequenceReplayLifetime
{
    /// <summary>Spawns the preview instance before its initial state is captured.</summary>
    void Spawn();

    /// <summary>Releases the preview instance after its initial state has been restored.</summary>
    void Despawn();
}
