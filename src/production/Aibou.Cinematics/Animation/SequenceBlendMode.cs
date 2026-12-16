namespace Aibou.Cinematics.Animation;

/// <summary>Specifies how a sequence clip combines with the captured property baseline.</summary>
public enum SequenceBlendMode
{
    /// <summary>Interpolates from the current accumulated value to the clip value by weight.</summary>
    Override,
    /// <summary>Adds the weighted difference between the clip value and the captured baseline.</summary>
    Additive
}
