namespace Aibou.Drawing.Software;

/// <summary>A screen-locked hold of a drawing over [Start, End) in sheet frames.</summary>
public readonly record struct PencilExposure(long Start, long End, int CelId);
