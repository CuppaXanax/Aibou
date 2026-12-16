using Aibou.Core.Hosting;
using Aibou.Core.Time;

namespace Aibou.Runtime;

/// <summary>
/// Manages a stack of <see cref="IGameScene"/> lifetime scopes with deferred transitions and fixed-timestep updates.
/// Supports overlay scenes (such as pause menus or HUDs) that selectively block updates to scenes below them.
/// </summary>
public sealed class SceneStack : IEngineSubsystem
{
    private readonly GameClock _clock;
    private readonly SimulationClock _simClock;
    private readonly IAppLifecycle _lifecycle;
    private readonly List<IGameScene> _stack = [];
    private readonly List<(bool IsPop, IGameScene? Scene)> _pendingOps = [];
    private readonly Action<float> _fixedStepCallback;
    private IAibouServiceProvider _services = null!;

    /// <summary>Gets the stable identifier used to register and diagnose this subsystem.</summary>
    public string Name => "Aibou.Runtime.SceneStack";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -40;
    /// <summary>Gets the number of active scenes, including overlays.</summary>
    public int Count => _stack.Count;
    /// <summary>Gets the active scene.</summary>
    public IGameScene? ActiveScene => _stack.Count > 0 ? _stack[^1] : null;

    /// <summary>Initializes a new instance of <see cref="SceneStack"/>.</summary>
    public SceneStack(GameClock clock, IAppLifecycle lifecycle)
    {
        _clock = clock;
        _simClock = clock.SimulationClock;
        _lifecycle = lifecycle;
        _fixedStepCallback = ExecuteFixedUpdate;
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    public void Initialize(IAibouServiceProvider services)
    {
        _services = services;
        _simClock.AddFixedStepCallback(_fixedStepCallback, order: ExecutionOrder);
        FlushPendingTransitions();
    }

    /// <summary>Queues the scene to enter at the next transition flush.</summary>
    public void Push(IGameScene scene) => _pendingOps.Add((false, scene));
    /// <summary>Queues removal of the top scene for the next transition flush.</summary>
    public void Pop() => _pendingOps.Add((true, null));

    /// <summary>Queues the current scene's exit and the replacement scene's entry for the next transition flush.</summary>
    public void Replace(IGameScene scene)
    {
        if (_stack.Count > 0)
        {
            _pendingOps.Add((true, null));
        }

        _pendingOps.Add((false, scene));
    }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        FlushPendingTransitions();
        _clock.Advance(context.DeltaTimeSeconds, context.FrameIndex);

        if (_lifecycle.State == AppLifecycleState.Suspended || _stack.Count == 0)
        {
            return;
        }

        float dt = _clock.DeltaTime;

        // Only drive fixed steps if no higher-level simulation owner (such as World) claimed the driver role.
        if (!_simClock.HasFixedStepDriver)
        {
            while (_simClock.TryConsumeFixedStep())
            {
            }
        }

        int lowestUpdateIdx = FindLowestActiveUpdateIndex();

        // Variable-timestep updates
        for (int i = lowestUpdateIdx; i < _stack.Count; i++)
        {
            _stack[i].OnUpdate(dt);
        }

        FlushPendingTransitions();
    }

    private void ExecuteFixedUpdate(float fixedDt)
    {
        if (_lifecycle.State == AppLifecycleState.Suspended || _stack.Count == 0)
        {
            return;
        }

        int lowestUpdateIdx = FindLowestActiveUpdateIndex();
        for (int i = lowestUpdateIdx; i < _stack.Count; i++)
        {
            _stack[i].OnFixedUpdate(fixedDt);
        }
    }

    private int FindLowestActiveUpdateIndex()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            if (_stack[i].BlocksUpdateBelow)
            {
                return i;
            }
        }
        return 0;
    }

    private void FlushPendingTransitions()
    {
        if (_pendingOps.Count == 0 || _services is null)
        {
            return;
        }

        for (int i = 0; i < _pendingOps.Count; i++)
        {
            var (isPop, scene) = _pendingOps[i];
            if (isPop)
            {
                if (_stack.Count > 0)
                {
                    var top = _stack[^1];
                    _stack.RemoveAt(_stack.Count - 1);
                    top.OnExit();
                }
            }
            else if (scene is not null)
            {
                _stack.Add(scene);
                scene.OnEnter(_services);
            }
        }
        _pendingOps.Clear();
    }

    /// <summary>Releases subsystem resources after the host stops ticking it.</summary>
    public void Shutdown()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            _stack[i].OnExit();
        }
        _stack.Clear();
        _pendingOps.Clear();
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => Shutdown();
}
