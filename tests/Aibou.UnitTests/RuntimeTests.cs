using Aibou.Core.Hosting;
using Aibou.Runtime;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RuntimeTests
{
    private sealed class TestScene(string name, bool blocksBelow) : IGameScene
    {
        public string Name => name;
        public bool BlocksUpdateBelow => blocksBelow;
        public int Updates { get; private set; }
        public int FixedUpdates { get; private set; }
        public bool Entered { get; private set; }
        public bool Exited { get; private set; }

        public void OnEnter(IAibouServiceProvider services) => Entered = true;
        public void OnUpdate(float deltaTime) => Updates++;
        public void OnFixedUpdate(float fixedDeltaTime) => FixedUpdates++;
        public void OnExit() => Exited = true;
    }

    [Fact]
    public void SceneStack_HandlesPushReplaceOverlaySuspendAndResume()
    {
        using var host = AibouHostBuilder.Create()
            .AddRuntime()
            .Build();

        host.Start();
        var scenes = host.Services.GetRequiredService<SceneStack>();
        var clock = host.Services.GetRequiredService<GameClock>();
        var lifecycle = host.Services.GetRequiredService<IAppLifecycle>();

        AppLifecycleState lastObserved = AppLifecycleState.Running;
        lifecycle.StateChanged += (_, next) => lastObserved = next;

        var title = new TestScene("Title", blocksBelow: true);
        var gameplay = new TestScene("Gameplay", blocksBelow: true);
        var hud = new TestScene("HudOverlay", blocksBelow: false);
        var pause = new TestScene("PauseOverlay", blocksBelow: true);

        scenes.Push(title);
        host.Tick(1.0 / 60.0);
        Assert.True(title.Entered);
        Assert.Equal(1, title.Updates);

        scenes.Replace(gameplay);
        host.Tick(1.0 / 60.0);
        Assert.True(title.Exited);
        Assert.True(gameplay.Entered);

        // Non-blocking HUD overlay allows gameplay below to keep ticking
        scenes.Push(hud);
        host.RunFrames(2, 1.0 / 60.0);
        Assert.Equal(3, gameplay.Updates);
        Assert.Equal(2, hud.Updates);

        // Blocking pause overlay halts both HUD and gameplay below
        scenes.Push(pause);
        host.RunFrames(2, 1.0 / 60.0);
        Assert.Equal(3, gameplay.Updates);
        Assert.Equal(2, pause.Updates);

        // Suspended lifecycle halts everything
        lifecycle.TransitionTo(AppLifecycleState.Suspended);
        Assert.Equal(AppLifecycleState.Suspended, lastObserved);
        host.RunFrames(2, 1.0 / 60.0);
        Assert.Equal(2, pause.Updates);

        lifecycle.TransitionTo(AppLifecycleState.Running);
        scenes.Pop();
        host.Tick(1.0 / 60.0);
        Assert.True(pause.Exited);
        Assert.Equal(4, gameplay.Updates);
        Assert.InRange(clock.FixedInterpolationAlpha, 0f, 1f);
        Assert.True(clock.SmoothedFps > 0f);
    }
}
