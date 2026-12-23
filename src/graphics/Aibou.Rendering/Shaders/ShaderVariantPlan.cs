using System.Collections.ObjectModel;

namespace Aibou.Rendering.Shaders;

/// <summary>A deterministic, normalized, deduplicated shader plan and its explainable counts.</summary>
public sealed class ShaderVariantPlan
{
    private readonly ReadOnlyCollection<PipelineVariantKey> _variants;
    private readonly ReadOnlyCollection<ShaderVariantPlanEntry> _entries;
    private readonly ReadOnlyCollection<ShaderVariantPlanAxisCount> _axisCounts;
    private readonly ReadOnlyCollection<ShaderVariantPlanRejection> _rejections;

    /// <summary>Gets the distinct normalized pipeline variants.</summary>
    public IReadOnlyList<PipelineVariantKey> Variants => _variants;

    /// <summary>Gets each planned pipeline with its linked stage requests.</summary>
    public IReadOnlyList<ShaderVariantPlanEntry> Entries => _entries;

    /// <summary>Gets candidate and rejection counts for quality, material, mesh, pass, and hardware axes.</summary>
    public IReadOnlyList<ShaderVariantPlanAxisCount> AxisCounts => _axisCounts;

    /// <summary>Gets explanations for excluded candidates.</summary>
    public IReadOnlyList<ShaderVariantPlanRejection> Rejections => _rejections;

    /// <summary>Gets the number of Cartesian-product candidates evaluated.</summary>
    public long CandidateCount { get; }

    /// <summary>Gets the number of eligible candidates before deduplication.</summary>
    public long IncludedCandidateCount { get; }

    /// <summary>Gets the number of equivalent normalized keys removed by deduplication.</summary>
    public long DeduplicatedCandidateCount { get; }

    internal ShaderVariantPlan(
        IEnumerable<ShaderVariantPlanEntry> entries,
        IEnumerable<ShaderVariantPlanAxisCount> axisCounts,
        IEnumerable<ShaderVariantPlanRejection> rejections,
        long candidateCount,
        long includedCandidateCount,
        long deduplicatedCandidateCount)
    {
        _entries = Array.AsReadOnly(entries.ToArray());
        _variants = Array.AsReadOnly(_entries.Select(static entry => entry.Key).ToArray());
        _axisCounts = Array.AsReadOnly(axisCounts.ToArray());
        _rejections = Array.AsReadOnly(rejections.ToArray());
        CandidateCount = candidateCount;
        IncludedCandidateCount = includedCandidateCount;
        DeduplicatedCandidateCount = deduplicatedCandidateCount;
    }
}
