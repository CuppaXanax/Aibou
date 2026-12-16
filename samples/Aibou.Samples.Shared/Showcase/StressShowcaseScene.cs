using Aibou.Benchmarks.Core;
using Aibou.Rendering;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Hosts the backend-agnostic <see cref="StressScene"/> benchmark suite inside <see cref="ShowcaseRunner"/>
/// across Windows D3D12 (<c>ReferenceApp</c>) and Browser WebGPU/WASM (<c>WebDemo</c>).
/// Press Space / primary action to cycle between the 7 benchmark scenes.
/// </summary>
public sealed class StressShowcaseScene : IShowcaseScene
{
    private int _variantIndex;
    private StressScene? _active;

    public string Id => "stress-suite";
    public string DisplayName => $"Benchmark Suite ({StressScene.SceneNames[_variantIndex]}) [Space: Cycle]";
    public int ActiveEntityCount => _active?.CharacterCount ?? 0;

    public void Enter(ShowcaseContext ctx)
    {
        LoadVariant(ctx, _variantIndex);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
        {
            _active?.Update(dt);
        }
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        _variantIndex = (_variantIndex + 1) % StressScene.SceneNames.Length;
        LoadVariant(ctx, _variantIndex);
    }

    public void Exit(ShowcaseContext ctx)
    {
        _active?.Dispose();
        _active = null;
    }

    private void LoadVariant(ShowcaseContext ctx, int index)
    {
        _active?.Dispose();
        _active = null;
        if (ctx.Animation is null)
        {
            return;
        }

        string name = StressScene.SceneNames[index];
        _active = new StressScene(name, ctx.Renderer.Scene, ctx.Content, ctx.Animation);
        ctx.Target = ctx.Renderer.Scene.Camera.Target;
        var offset = ctx.Renderer.Scene.Camera.Position - ctx.Target;
        ctx.Distance = MathF.Max(2f, offset.Length());
        ctx.Yaw = MathF.Atan2(offset.X, offset.Z);
        ctx.Pitch = MathF.Asin(Math.Clamp(offset.Y / ctx.Distance, -0.95f, 0.95f));
    }
}
