using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.World.Components;

/// <summary>
/// Binds an <see cref="AibouModel"/> asset handle to an entity for batch synchronization to <see cref="Aibou.Rendering.RenderScene"/> during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct RenderModelData
{
    /// <summary>
    /// The model asset handle to render for this entity.
    /// </summary>
    public AssetHandle<AibouModel> Model;

    /// <summary>
    /// Level-of-detail bias applied when submitting the model instances.
    /// </summary>
    public float LodBias;

    /// <summary>
    /// Creates a new <see cref="RenderModelData"/> component for the specified model handle.
    /// </summary>
    public static RenderModelData Create(AssetHandle<AibouModel> model, float lodBias = 1.0f) => new()
    {
        Model = model,
        LodBias = lodBias
    };
}
