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
