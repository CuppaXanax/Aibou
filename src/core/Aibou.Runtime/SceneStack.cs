using Aibou.Core.Hosting;

namespace Aibou.Runtime;

/// <summary>
/// Manages a stack of <see cref="IGameScene"/> lifetime scopes with deferred transitions and fixed-timestep updates.
/// Supports overlay scenes (such as pause menus or HUDs) that selectively block updates to scenes below them.
/// </summary>
public sealed class SceneStack : IEngineSubsystem
{
    private readonly GameClock _clock;
    private readonly IAppLifecycle _lifecycle;
    private readonly List<IGameScene> _stack = [];
    private readonly List<(bool IsPop, IGameScene? Scene)> _pendingOps = [];
    private IAibouServiceProvider _services = null!;
    private float _fixedAccumulator;

    public string Name => "Aibou.Runtime.SceneStack";
    public int ExecutionOrder => -40;
    public int Count => _stack.Count;
    public IGameScene? ActiveScene => _stack.Count > 0 ? _stack[^1] : null;

    public SceneStack(GameClock clock, IAppLifecycle lifecycle)
    {
        _clock = clock;
        _lifecycle = lifecycle;
    }

    public void Initialize(IAibouServiceProvider services)
    {
        _services = services;
        FlushPendingTransitions();
    }

    public void Push(IGameScene scene) => _pendingOps.Add((false, scene));
    public void Pop() => _pendingOps.Add((true, null));

    public void Replace(IGameScene scene)
    {
        if (_stack.Count > 0) _pendingOps.Add((true, null));
        _pendingOps.Add((false, scene));
    }

    public void Tick(FrameContext context)
    {
        FlushPendingTransitions();
        _clock.Advance(context.DeltaTimeSeconds, context.FrameIndex);

        if (_lifecycle.State == AppLifecycleState.Suspended || _stack.Count == 0)
            return;

        float dt = _clock.DeltaTime;
        int lowestUpdateIdx = FindLowestActiveUpdateIndex();

        // Fixed-timestep simulation ticks
        float fixedDt = _clock.FixedDeltaTime;
        if (dt > 0f && fixedDt > 0f)
        {
            _fixedAccumulator = System.Math.Min(_fixedAccumulator + dt, fixedDt * 4f);
            while (_fixedAccumulator >= fixedDt)
            {
                for (int i = lowestUpdateIdx; i < _stack.Count; i++)
                {
                    _stack[i].OnFixedUpdate(fixedDt);
                }
                _fixedAccumulator -= fixedDt;
            }
            _clock.FixedInterpolationAlpha = _fixedAccumulator / fixedDt;
        }

        // Variable-timestep updates
        for (int i = lowestUpdateIdx; i < _stack.Count; i++)
        {
            _stack[i].OnUpdate(dt);
        }

        FlushPendingTransitions();
    }

    private int FindLowestActiveUpdateIndex()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            if (_stack[i].BlocksUpdateBelow)
                return i;
        }
        return 0;
    }

    private void FlushPendingTransitions()
    {
        if (_pendingOps.Count == 0 || _services is null) return;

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

    public void Shutdown()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            _stack[i].OnExit();
        }
        _stack.Clear();
        _pendingOps.Clear();
    }

    public void Dispose() => Shutdown();
}
