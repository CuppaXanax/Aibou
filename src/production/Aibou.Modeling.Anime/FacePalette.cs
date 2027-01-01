using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Packed sRGB colours for the eye and ink layers.</summary>
public sealed record FacePalette(int Ink, int Brow, int Mouth, int Nose, int White, int LidShade,
    int Rim, int IrisTop, int IrisMiddle, int IrisLower, int IrisBottom, int Pupil, int Gleam);
