using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Prepared session-tick audio reads restricted to one actor's tracks.</summary>
public sealed class MotionCaptureAudioReplay
{
    private readonly MotionCaptureTake _take;
    private readonly CaptureAudioTrack[] _tracks;

    /// <summary>Prepares audio tracks for an actor, or the empty actor identifier for ambient tracks.</summary>
    public MotionCaptureAudioReplay(MotionCaptureTake take, string actorId)
    {
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(actorId);
        bool actorExists = actorId.Length == 0;
        foreach (string id in take.ActorIds)
        {
            actorExists |= StringComparer.Ordinal.Equals(id, actorId);
        }

        if (!actorExists)
        {
            throw new ArgumentException("Actor is not present in the take.", nameof(actorId));
        }

        _take = take;
        ActorId = actorId;
        var tracks = new List<CaptureAudioTrack>();
        foreach (CaptureAudioTrack track in take.AudioTracks)
        {
            if (StringComparer.Ordinal.Equals(track.ActorId, actorId))
            {
                tracks.Add(track);
            }
        }

        _tracks = tracks.ToArray();
    }

    /// <summary>Gets the actor identifier, or an empty string for ambient audio.</summary>
    public string ActorId { get; }
    /// <summary>Gets the number of tracks isolated to this actor.</summary>
    public int TrackCount => _tracks.Length;

    /// <summary>Gets an isolated source track, including its native rate and channel layout.</summary>
    public CaptureAudioTrack GetTrack(int trackIndex) => _tracks[trackIndex];

    /// <summary>
    /// Fills whole interleaved sample frames at the track's native rate. The first frame is
    /// relative to session zero. Regions before and after the recording are filled with silence.
    /// Returns the number of sample frames copied from the recording, excluding silence.
    /// </summary>
    public int CopyWindow(int trackIndex, long firstSampleFrame, Span<float> destination)
    {
        CaptureAudioTrack track = _tracks[trackIndex];
        int channels = track.ChannelCount;
        if (destination.Length % channels != 0)
        {
            throw new ArgumentException("The window must contain whole sample frames.", nameof(destination));
        }

        int length = destination.Length / channels;
        long origin = _take.Timebase.ConvertFloor(track.StartTicks, track.SampleRate);
        Int128 start = (Int128)origin - firstSampleFrame;
        destination.Clear();
        if (start >= length || start <= -track.SampleFrameCount)
        {
            return 0;
        }

        int source = Math.Max(0, -(int)start);
        int offset = Math.Max(0, (int)start);
        int count = Math.Min(track.SampleFrameCount - source, length - offset);
        track.InterleavedSamples.Slice(source * channels, count * channels).CopyTo(destination[(offset * channels)..]);
        return count;
    }

    /// <summary>Copies whole sample frames beginning at the session tick into caller storage.</summary>
    public bool CopyAt(int trackIndex, long sessionTicks, Span<float> destination, out int copiedScalars)
    {
        copiedScalars = 0;
        if ((uint)trackIndex >= (uint)_tracks.Length)
        {
            return false;
        }

        CaptureAudioTrack track = _tracks[trackIndex];
        if (sessionTicks < track.StartTicks)
        {
            return true;
        }

        long currentSampleFrame = _take.Timebase.ConvertFloor(sessionTicks, track.SampleRate);
        long trackStartSampleFrame = _take.Timebase.ConvertFloor(track.StartTicks, track.SampleRate);
        long relativeSampleFrame = checked(currentSampleFrame - trackStartSampleFrame);
        if (relativeSampleFrame >= track.SampleFrameCount)
        {
            return true;
        }

        int startSampleFrame = checked((int)Math.Max(0, relativeSampleFrame));
        int sourceOffset = checked(startSampleFrame * track.ChannelCount);
        int framesToCopy = Math.Min(
            track.SampleFrameCount - startSampleFrame,
            destination.Length / track.ChannelCount);
        copiedScalars = framesToCopy * track.ChannelCount;
        track.InterleavedSamples.Slice(sourceOffset, copiedScalars).CopyTo(destination);
        return true;
    }
}
