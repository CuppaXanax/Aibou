using Aibou.Content.Assets;

namespace Aibou.Content.Importers;

/// <summary>Contains one imported model and diagnostics produced while importing it.</summary>
public sealed record ModelImportResult(
    AibouModelPackage Package,
    IReadOnlyList<SkinInfluenceReductionDiagnostic> SkinningDiagnostics);
