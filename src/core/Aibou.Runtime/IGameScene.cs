using Aibou.Core.Hosting;

namespace Aibou.Runtime;

/// <summary>
/// Defines a scoped application mode or screen (such as a title screen, active gameplay mode, or pause overlay) managed by <see cref="SceneStack"/>.
/// </summary>
public interface IGameScene
{
    string Name { get; }
    bool BlocksUpdateBelow => true;
    void OnEnter(IAibouServiceProvider services) { }
    void OnUpdate(float deltaTime) { }
    void OnFixedUpdate(float fixedDeltaTime) { }
    void OnExit() { }
}
