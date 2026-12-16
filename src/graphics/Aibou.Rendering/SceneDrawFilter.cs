namespace Aibou.Rendering;

/// <summary>
/// Declarative filter controlling which scene instances and pass modes are emitted by <see cref="ISceneDrawList.DrawView"/>.
/// </summary>
/// <param name="ViewBit">Bitmask identifying the active render view (defaults to view 0 = <c>1u</c>).</param>
/// <param name="ShadowOnly">When <see langword="true"/>, emits depth-only shadow caster pipelines.</param>
/// <param name="DepthPrePass">When <see langword="true"/>, emits depth pre-pass pipelines.</param>
/// <param name="HairShadowOnly">When <see langword="true"/>, includes only hair-shadow-casting materials.</param>
/// <param name="ExcludeHairDepth">When <see langword="true"/>, skips hair materials during depth passes.</param>
/// <param name="HairOnly">When <see langword="true"/>, includes only hair materials.</param>
public readonly record struct SceneDrawFilter(
    uint ViewBit = 1u,
    bool ShadowOnly = false,
    bool DepthPrePass = false,
    bool HairShadowOnly = false,
    bool ExcludeHairDepth = false,
    bool HairOnly = false)
{
    /// <summary>Initializes a new <see cref="SceneDrawFilter"/> targeting opaque forward draws for view 0.</summary>
    public SceneDrawFilter()
        : this(1u, ShadowOnly: false, DepthPrePass: false, HairShadowOnly: false, ExcludeHairDepth: false, HairOnly: false)
    {
    }

    /// <summary>Gets the default opaque forward draw filter for view 0.</summary>
    public static SceneDrawFilter Opaque => new();

    /// <summary>Gets the default depth pre-pass filter for view 0.</summary>
    public static SceneDrawFilter DepthOnly => new(ViewBit: 1u, DepthPrePass: true);

    /// <summary>Gets the default shadow-caster draw filter.</summary>
    public static SceneDrawFilter ShadowCaster => new(ViewBit: uint.MaxValue, ShadowOnly: true);
}
