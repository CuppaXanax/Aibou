using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Physics;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Hydrates <see cref="LevelEntityDesc.Collider"/> definitions into entity-owned 3D rigid bodies and triangle-mesh colliders.
/// </summary>
public sealed class Collider3DFeature : ILevelEntityFeature
{
    /// <inheritdoc />
    public int Order => 200;

    /// <inheritdoc />
    public bool Handles(LevelEntityDesc desc) => desc.Collider is not null;

    /// <inheritdoc />
    public async ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
    {
        LevelColliderDesc? collider = desc.Collider;
        if (collider is null) return;

        string kind = collider.Kind?.Trim() ?? "box";
        if (string.Equals(kind, "mesh", StringComparison.OrdinalIgnoreCase))
        {
            if (context.ContentManager is null)
                throw new InvalidOperationException("Mesh colliders require an IContentManager in LevelLoader.");

            string? meshUri = !string.IsNullOrEmpty(collider.Mesh) ? collider.Mesh : desc.Model;
            AssetHandle<AibouModel> meshModelHandle = default;
            if (!string.IsNullOrEmpty(meshUri))
            {
                meshModelHandle = await context.ContentManager.LoadModelAsync(meshUri, cancellationToken).ConfigureAwait(false);
            }

            if (!meshModelHandle.IsValid || !context.ContentManager.TryGetModel(meshModelHandle, out AibouModel? model) || model is null)
                throw new InvalidOperationException($"Mesh collider on entity '{entity.World.GetName(entity.Id)}' has no valid model geometry.");

            ExtractCombinedMeshGeometry(model, context.ContentManager, out Vector3[] vertices, out uint[] indices);
            if (vertices.Length == 0 || indices.Length < 3)
                throw new InvalidOperationException($"Mesh collider on entity '{entity.World.GetName(entity.Id)}' produced empty triangle geometry.");

            entity.AddMeshCollider3D(vertices, indices, collider.Friction, collider.Restitution);
            return;
        }

        ColliderShape3D shape = ParseShape(kind, collider.Extents);
        BodyMotionType motion = ParseMotionType(collider.Motion);

        var bodyDesc = new RigidBody3DDesc(
            Shape: shape,
            MotionType: motion,
            Position: Vector3.Zero,
            Rotation: Quaternion.Identity,
            Restitution: collider.Restitution,
            Friction: collider.Friction,
            IsSensor: collider.Sensor,
            UseCcd: collider.UseCcd,
            Layer: collider.Layer,
            UserData: 0,
            GravityFactor: 1.0f,
            Mass: collider.Mass);

        entity.AddRigidBody3D(in bodyDesc);
    }

    private static ColliderShape3D ParseShape(string kind, Vector3 extents)
    {
        if (string.Equals(kind, "sphere", StringComparison.OrdinalIgnoreCase))
        {
            return ColliderShape3D.Sphere(extents.X > 0f ? extents.X : 0.5f);
        }

        if (string.Equals(kind, "capsule", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents.X > 0f ? extents.X : 0.35f;
            float halfHeight = extents.Y > 0f ? extents.Y : 0.5f;
            return ColliderShape3D.Capsule(radius, halfHeight);
        }

        Vector3 halfExtents = new(
            extents.X > 0f ? extents.X : 0.5f,
            extents.Y > 0f ? extents.Y : 0.5f,
            extents.Z > 0f ? extents.Z : 0.5f);
        return ColliderShape3D.Box(halfExtents);
    }

    internal static BodyMotionType ParseMotionType(string? motion)
    {
        if (string.Equals(motion, "dynamic", StringComparison.OrdinalIgnoreCase))
            return BodyMotionType.Dynamic;
        if (string.Equals(motion, "kinematic", StringComparison.OrdinalIgnoreCase))
            return BodyMotionType.Kinematic;
        return BodyMotionType.Static;
    }

    private static void ExtractCombinedMeshGeometry(
        AibouModel model,
        IContentManager contentManager,
        out Vector3[] vertices,
        out uint[] indices)
    {
        int totalVerts = 0;
        int totalIndices = 0;
        for (int m = 0; m < model.Meshes.Length; m++)
        {
            if (contentManager.TryGetMesh(model.Meshes[m], out AibouMesh? mesh) && mesh is not null)
            {
                totalVerts += mesh.Vertices.Length;
                totalIndices += mesh.Indices.Length;
            }
        }

        vertices = new Vector3[totalVerts];
        indices = new uint[totalIndices];
        int vOffset = 0;
        int iOffset = 0;

        for (int m = 0; m < model.Meshes.Length; m++)
        {
            if (!contentManager.TryGetMesh(model.Meshes[m], out AibouMesh? mesh) || mesh is null)
                continue;

            uint baseVertex = (uint)vOffset;
            for (int v = 0; v < mesh.Vertices.Length; v++)
            {
                vertices[vOffset++] = mesh.Vertices[v].Position;
            }

            for (int idx = 0; idx < mesh.Indices.Length; idx++)
            {
                indices[iOffset++] = mesh.Indices[idx] + baseVertex;
            }
        }
    }
}
