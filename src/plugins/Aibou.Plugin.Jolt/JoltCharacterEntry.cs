using Aibou.Physics;
using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Owns a <see cref="CharacterVirtual"/> instance together with its Jolt shapes and inner-body handle mapping.
/// </summary>
internal sealed class JoltCharacterEntry(
    CharacterVirtual character,
    Shape standingShape,
    Shape innerBodyShape,
    float stepHeight,
    ObjectLayer objectLayer,
    PhysicsBodyHandle innerBodyHandle,
    uint innerBodyId) : IDisposable
{
    public CharacterVirtual Character { get; } = character;
    public Shape StandingShape { get; } = standingShape;
    public Shape InnerBodyShape { get; } = innerBodyShape;
    public float StepHeight { get; } = stepHeight;
    public ObjectLayer ObjectLayer { get; } = objectLayer;
    public PhysicsBodyHandle InnerBodyHandle { get; } = innerBodyHandle;
    public uint InnerBodyId { get; } = innerBodyId;

    public void Dispose()
    {
        Character.Dispose();
        StandingShape.Dispose();
        InnerBodyShape.Dispose();
    }
}
