namespace Aibou.Content.Importers;

/// <summary>Reports lossy skin influence reduction performed while importing one mesh.</summary>
public readonly record struct SkinInfluenceReductionDiagnostic(
    string MeshName,
    int ReducedVertexCount,
    float MaximumDiscardedWeight,
    float TotalDiscardedWeight);
