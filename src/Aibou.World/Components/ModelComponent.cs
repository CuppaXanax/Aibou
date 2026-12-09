using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.World.Components;

/// <summary>
/// Binds an AibouModel (all primitives + materials) to RenderScene and automatically syncs
/// the owning Actor's contiguous TransformNode world matrix every frame with zero allocations.
/// </summary>
public sealed class ModelComponent : IEntityBehavior
{
    private uint[] _renderInstanceIds = [];
    private AssetHandle<AibouModel> _modelHandle;
    private float _lodBias = 1.0f;

    public Entity Entity { get; set; }
    public AssetHandle<AibouModel> ModelHandle => _modelHandle;
    public int PrimitiveCount => _renderInstanceIds.Length;

    public void SetModel(AssetHandle<AibouModel> modelHandle, float lodBias = 1.0f)
    {
        _modelHandle = modelHandle;
        _lodBias = lodBias;

        var world = Entity.World;
        var content = world.Services.GetRequiredService<IContentManager>();
        var renderer = world.Services.GetRequiredService<RendererSubsystem>();
        if (!content.TryGetModel(modelHandle, out var model) || model is null) return;

        var animator = Entity.GetBehavior<AnimatorComponent>();
        DeformationHandle def = animator is not null ? animator.DeformationHandle : DeformationHandle.None;
        Matrix4x4 worldMatrix = Entity.WorldMatrix;

        if (model.Primitives.Length > 0)
        {
            _renderInstanceIds = new uint[model.Primitives.Length];
            for (int i = 0; i < model.Primitives.Length; i++)
            {
                var p = model.Primitives[i];
                _renderInstanceIds[i] = renderer.Scene.AddInstance(p.Mesh, p.Material, worldMatrix, def, _lodBias);
            }
        }
        else if (model.Meshes.Length > 0 && model.Materials.Length > 0)
        {
            _renderInstanceIds = [renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], worldMatrix, def, _lodBias)];
        }
    }

    public void OnSyncToEngine()
    {
        if (_renderInstanceIds.Length == 0) return;
        var renderer = Entity.World.Renderer;
        if (renderer is null) return;

        Matrix4x4 worldMatrix = Entity.WorldMatrix;
        for (int i = 0; i < _renderInstanceIds.Length; i++)
        {
            renderer.Scene.UpdateTransform(_renderInstanceIds[i], worldMatrix);
        }
    }
}
