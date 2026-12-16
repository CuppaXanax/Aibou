using Aibou.Core.Hosting;

namespace Aibou.Runtime;

/// <summary>
/// Defines a scoped application mode or screen (such as a title screen, active gameplay mode, or pause overlay) managed by <see cref="SceneStack"/>.
/// </summary>
public interface IGameScene
{
    /// <summary>Gets the scene's stable name for diagnostics and tooling.</summary>
    string Name { get; }
    /// <summary>Gets the blocks update below.</summary>
    bool BlocksUpdateBelow => true;
    /// <summary>Notifies the scene that it has become the active scene.</summary>
    void OnEnter(IAibouServiceProvider services) { }
    /// <summary>Updates the scene during the current variable-rate frame.</summary>
    void OnUpdate(float deltaTime) { }
    /// <summary>Updates the scene for one fixed simulation step.</summary>
    void OnFixedUpdate(float fixedDeltaTime) { }
    /// <summary>Notifies the scene that it is no longer active.</summary>
    void OnExit() { }
}
