using Aibou.Rendering.Materials;

namespace Aibou.Rendering.PostProcess;

/// <summary>A material and its blend weight within a programmable post-process stage.</summary>
public readonly struct PostProcessMaterialEntry
{
    /// <summary>Initializes an active post-process material entry.</summary>
    public PostProcessMaterialEntry(MaterialInstance material, PostProcessStage stage,
        bool enabled = true, float weight = 1f)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)stage, (int)PostProcessStage.AfterTonemapping);
        Material = material;
        Stage = stage;
        Enabled = enabled;
        Weight = weight;
    }

    /// <summary>Gets the post-process material.</summary>
    public MaterialInstance Material { get; }
    /// <summary>Gets the execution stage.</summary>
    public PostProcessStage Stage { get; }
    /// <summary>Gets whether this entry is active.</summary>
    public bool Enabled { get; }
    /// <summary>Gets the blend weight.</summary>
    public float Weight { get; }

    internal PostProcessMaterialEntry WithWeight(float weight) =>
        new(Material, Stage, Enabled, weight);
}
