using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

public abstract class ActorComponent
{
    public Actor Owner { get; internal set; } = null!;
    public World World { get; internal set; } = null!;

    public virtual void OnAttach() { }
    public virtual void OnTick(float deltaTime) { }
    public virtual void OnSyncToEngine() { }
    public virtual void OnDetach() { }
}
