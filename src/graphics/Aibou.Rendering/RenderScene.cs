using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>
/// Stores active renderable mesh instances, camera state, and scene lighting in fixed-capacity storage decoupled from any gameplay object model.
/// </summary>
public sealed class RenderScene
{
    public const int MaxInstances = 512;
    private readonly RenderInstance[] _instances = new RenderInstance[MaxInstances];
    private uint _nextId = 1;
    private int _activeCount;

    public CameraState Camera = CameraState.CreateDefault();
    public DirectionalLight SunLight = DirectionalLight.CreateDefault();
    public int ActiveInstanceCount => _activeCount;

    public uint AddInstance(
        AssetHandle<AibouMesh> mesh,
        AssetHandle<AibouMaterial> material,
        in Matrix4x4 worldMatrix,
        DeformationHandle deformation = default,
        float lodBias = 1.0f)
    {
        for (int i = 0; i < MaxInstances; i++)
        {
            if (!_instances[i].Active)
            {
                uint id = _nextId++;
                _instances[i] = new RenderInstance
                {
                    Id = id,
                    Active = true,
                    Mesh = mesh,
                    Material = material,
                    WorldMatrix = worldMatrix,
                    PreviousWorldMatrix = worldMatrix,
                    Deformation = deformation,
                    LodBias = lodBias,
                    LastSelectedLod = 0
                };
                _activeCount++;
                return id;
            }
        }
        throw new InvalidOperationException("RenderScene instance capacity exhausted.");
    }

    public bool RemoveInstance(uint instanceId)
    {
        for (int i = 0; i < MaxInstances; i++)
        {
            if (_instances[i].Active && _instances[i].Id == instanceId)
            {
                _instances[i] = default;
                _activeCount--;
                return true;
            }
        }
        return false;
    }

    public bool UpdateTransform(uint instanceId, in Matrix4x4 newWorldMatrix)
    {
        for (int i = 0; i < MaxInstances; i++)
        {
            if (_instances[i].Active && _instances[i].Id == instanceId)
            {
                _instances[i].PreviousWorldMatrix = _instances[i].WorldMatrix;
                _instances[i].WorldMatrix = newWorldMatrix;
                return true;
            }
        }
        return false;
    }

    public bool TryGetInstance(uint instanceId, out RenderInstance instance)
    {
        for (int i = 0; i < MaxInstances; i++)
        {
            if (_instances[i].Active && _instances[i].Id == instanceId)
            {
                instance = _instances[i];
                return true;
            }
        }
        instance = default;
        return false;
    }

    public Span<RenderInstance> GetInstancesSpan() => _instances.AsSpan();

    public static int SelectLod(AibouMesh mesh, in Matrix4x4 worldMatrix, in CameraState camera, float lodBias)
    {
        if (mesh.Lods.Length <= 1) return 0;

        var sphere = mesh.Bounds.ToBoundingSphere().Transform(worldMatrix);
        float dist = System.Math.Max(0.25f, Vector3.Distance(camera.Position, sphere.Center));
        float projectedPixels = (sphere.Radius / (dist * MathF.Tan(camera.FovYRadians * 0.5f))) * (camera.ViewportHeight * 0.5f);
        float effectiveError = (180.0f / System.Math.Max(1.0f, projectedPixels)) * lodBias;

        int chosen = 0;
        for (int i = 0; i < mesh.Lods.Length; i++)
        {
            if (effectiveError >= mesh.Lods[i].MaxScreenSpaceError)
            {
                chosen = i;
            }
        }
        return chosen;
    }
}
