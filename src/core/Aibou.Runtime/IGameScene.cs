using Aibou.Core.Hosting;

namespace Aibou.Runtime;

/// <summary>
/// Defines a scoped application mode or screen (such as a title screen, active gameplay mode, or pause overlay) managed by <see cref="SceneStack"/>.
/// </summary>
public interface IGameScene
{
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Gets the blocks update below.</summary>
    bool BlocksUpdateBelow => true;
    /// <summary>Performs the on enter operation.</summary>
    void OnEnter(IAibouServiceProvider services) { }
    /// <summary>Performs the on update operation.</summary>
    void OnUpdate(float deltaTime) { }
    /// <summary>Performs the on fixed update operation.</summary>
    void OnFixedUpdate(float fixedDeltaTime) { }
    /// <summary>Performs the on exit operation.</summary>
    void OnExit() { }
}
