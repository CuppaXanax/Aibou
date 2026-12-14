namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Contract for a self-contained, platform-neutral showcase scene hosted by <see cref="ShowcaseRunner"/> on both D3D12 and WebGPU.
/// </summary>
public interface IShowcaseScene
{
    string Id { get; }
    string DisplayName { get; }
    int ActiveEntityCount { get; }

    void Enter(ShowcaseContext ctx);
    void Update(ShowcaseContext ctx, float dt);
    void TriggerPrimaryAction(ShowcaseContext ctx);
    void Exit(ShowcaseContext ctx);
}
