namespace Aibou.Media;

/// <summary>Chooses a requested format from provider-supported formats.</summary>
public static class MediaFormatNegotiator
{
    /// <summary>Returns the first supported format satisfying the requested constraints.</summary>
    /// <exception cref="NotSupportedException">No supported format satisfies the request.</exception>
    public static MediaFormat Negotiate(MediaFormat requested, IEnumerable<MediaFormat> supported)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(supported);
        foreach (MediaFormat candidate in supported)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            if (candidate.Kind == requested.Kind
                && Matches(requested.Container, candidate.Container)
                && Matches(requested.Codec, candidate.Codec)
                && requested.TimeBase == candidate.TimeBase
                && (requested.Width == 0 || requested.Width == candidate.Width)
                && (requested.Height == 0 || requested.Height == candidate.Height)
                && (requested.SampleRate == 0 || requested.SampleRate == candidate.SampleRate)
                && (requested.Channels == 0 || requested.Channels == candidate.Channels)
                && MatchesOptional(requested.PixelFormat, candidate.PixelFormat)
                && MatchesOptional(requested.ColorSpace, candidate.ColorSpace)
                && MatchesOptional(requested.ColorRange, candidate.ColorRange)
                && MatchesOptional(requested.TransferFunction, candidate.TransferFunction)
                && MatchesOptional(requested.AlphaMode, candidate.AlphaMode)
                && MatchesOptional(requested.SampleFormat, candidate.SampleFormat))
            {
                return candidate;
            }
        }

        throw new NotSupportedException($"No supported {requested.Kind} format matches {requested.Container}/{requested.Codec}.");
    }

    private static bool Matches(string requested, string supported) =>
        string.Equals(requested, supported, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesOptional(string? requested, string? supported) =>
        requested is null || string.Equals(requested, supported, StringComparison.OrdinalIgnoreCase);
}
