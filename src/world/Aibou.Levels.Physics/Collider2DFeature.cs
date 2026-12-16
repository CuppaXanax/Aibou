using System.Numerics;
using Aibou.Physics;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Hydrates <see cref="LevelEntityDesc.Collider2D"/> definitions into entity-owned 2D rigid bodies.
/// </summary>
public sealed class Collider2DFeature : IStreamingLevelFeature
{
    /// <inheritdoc />
    public int Order => 210;

    /// <inheritdoc />
    public bool Handles(LevelEntityDesc desc) => desc.Collider2D is not null;

    /// <inheritdoc />
    public ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
    {
        Prepare(desc)(entity);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<Action<Entity>> PrepareAsync(LevelEntityDesc desc, Aibou.Content.IContentManager? content, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Prepare(desc));

    private static Action<Entity> Prepare(LevelEntityDesc desc)
    {
        LevelCollider2DDesc? collider = desc.Collider2D;
        if (collider is null)
        {
            return static _ => { };
        }

        string kind = collider.Kind?.Trim() ?? "box";
        ColliderShape2D shape = ParseShape2D(kind, collider.Extents);
        BodyMotionType motion = Collider3DFeature.ParseMotionType(collider.Motion);

        var bodyDesc = new RigidBody2DDesc(
            Shape: shape,
            MotionType: motion,
            Position: Vector2.Zero,
            AngleRadians: 0f,
            Density: collider.Density > 0f ? collider.Density : 1.0f,
            Friction: collider.Friction,
            Restitution: collider.Restitution,
            IsSensor: collider.Sensor,
            Layer: collider.Layer,
            GravityScale: collider.GravityScale,
            FixedRotation: collider.FixedRotation,
            IsBullet: collider.Bullet,
            UserData: 0);

        return entity => entity.AddRigidBody2D(in bodyDesc);
    }

    private static ColliderShape2D ParseShape2D(string kind, Vector2 extents)
    {
        if (string.Equals(kind, "circle", StringComparison.OrdinalIgnoreCase))
        {
            return ColliderShape2D.Circle(extents.X > 0f ? extents.X : 0.5f);
        }

        if (string.Equals(kind, "capsule", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents.X > 0f ? extents.X : 0.35f;
            float halfHeight = extents.Y > 0f ? extents.Y : 0.5f;
            return ColliderShape2D.Capsule(halfHeight, radius);
        }

        Vector2 halfExtents = new(
            extents.X > 0f ? extents.X : 0.5f,
            extents.Y > 0f ? extents.Y : 0.5f);
        return ColliderShape2D.Box(halfExtents);
    }
}
