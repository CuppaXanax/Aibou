namespace Aibou.Animation.Vector;

/// <summary>Amplitude summary of one time bucket in a dialogue waveform.</summary>
public readonly record struct VectorWaveformBucket
{
    /// <summary>Creates a waveform amplitude summary.</summary>
    public VectorWaveformBucket(float minimum, float maximum, float rootMeanSquare)
    {
        Minimum = minimum;
        Maximum = maximum;
        RootMeanSquare = rootMeanSquare;
    }

    /// <summary>Gets the minimum amplitude in the bucket.</summary>
    public float Minimum { get; init; }
    /// <summary>Gets the maximum amplitude in the bucket.</summary>
    public float Maximum { get; init; }
    /// <summary>Gets the root-mean-square amplitude in the bucket.</summary>
    public float RootMeanSquare { get; init; }
}
