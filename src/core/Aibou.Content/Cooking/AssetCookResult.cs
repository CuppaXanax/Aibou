using Aibou.Content.Importers;

namespace Aibou.Content.Cooking;

/// <summary>
/// Describes the outcome of cooking a single authoring asset through an <see cref="IAssetCooker"/>.
/// </summary>
/// <param name="SourceRelativePath">Forward-slash-normalized source path.</param>
/// <param name="OutputRelativePath">Forward-slash-normalized cooked output path.</param>
/// <param name="SourceBytes">Source byte length.</param>
/// <param name="CookedBytes">Cooked byte length.</param>
/// <param name="UpToDate">Whether cooker-local work was reused.</param>
/// <param name="CookerName">Name of the cooker that produced the output.</param>
/// <param name="AlignmentBytes">Required power-of-two payload alignment, in bytes.</param>
/// <param name="SkinningDiagnostics">Influence reductions performed while importing this model, if applicable.</param>
public readonly record struct AssetCookResult(
    string SourceRelativePath,
    string OutputRelativePath,
    long SourceBytes,
    long CookedBytes,
    bool UpToDate,
    string CookerName,
    int AlignmentBytes = 16,
    IReadOnlyList<SkinInfluenceReductionDiagnostic>? SkinningDiagnostics = null);
