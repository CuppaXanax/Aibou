using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

/// <summary>Maps a named sequence binding to one named typed animation timeline track.</summary>
public sealed class SequenceTrackBinding
{
    /// <summary>Creates a timeline-track mapping and its blend configuration.</summary>
    public SequenceTrackBinding(
        string binding,
        string trackName,
        SequenceTrackValueType valueType,
        SequenceBlendMode blendMode = SequenceBlendMode.Override,
        float weight = 1f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(trackName);
        if (!Enum.IsDefined(valueType) || !Enum.IsDefined(blendMode))
        {
            throw new ArgumentOutOfRangeException(nameof(valueType));
        }
        if (!float.IsFinite(weight) || weight is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(weight));
        }

        Binding = binding;
        TrackName = trackName;
        ValueType = valueType;
        BlendMode = blendMode;
        Weight = weight;
    }

    /// <summary>Gets the target property binding name.</summary>
    public string Binding { get; }

    /// <summary>Gets the source track name in the timeline.</summary>
    public string TrackName { get; }

    /// <summary>Gets the required value type.</summary>
    public SequenceTrackValueType ValueType { get; }

    /// <summary>Gets the blend operation.</summary>
    public SequenceBlendMode BlendMode { get; }

    /// <summary>Gets the blend weight.</summary>
    public float Weight { get; }
}

