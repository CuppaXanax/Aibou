using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Versioned, portable multi-actor capture data in one explicit session timebase.</summary>
public sealed class MotionCaptureTake
{
    /// <summary>Maximum actor count accepted by a take.</summary>
    public const int MaximumActors = 256;
    /// <summary>Maximum pose frames accepted by a take.</summary>
    public const int MaximumFrames = 2_000_000;
    /// <summary>Maximum bone poses in one frame.</summary>
    public const int MaximumBonesPerFrame = 4096;
    /// <summary>Maximum total audio scalar samples accepted by one audio track.</summary>
    public const int MaximumAudioScalars = 16_000_000;
    /// <summary>Maximum number of audio tracks accepted by a take.</summary>
    public const int MaximumAudioTracks = 256;
    /// <summary>Maximum total audio scalar samples accepted by a take.</summary>
    public const int MaximumTotalAudioScalars = 64_000_000;
    /// <summary>Maximum total bone poses accepted by a take.</summary>
    public const int MaximumTotalBonePoses = 16_000_000;
    /// <summary>Maximum scalar channels in one pose frame.</summary>
    public const int MaximumChannelsPerFrame = 4096;
    /// <summary>Maximum scalar channels accepted by one take.</summary>
    public const int MaximumTotalChannels = 16_000_000;
    /// <summary>Maximum mappings, calibrations, markers, or gaps in a take.</summary>
    public const int MaximumMetadataEntries = 65_536;

    private readonly string[] _actorIds;
    private readonly CaptureClockMapping[] _clockMappings;
    private readonly CaptureActorCalibration[] _calibrations;
    private readonly MotionCaptureFrame[] _frames;
    private readonly CaptureAudioTrack[] _audioTracks;
    private readonly CaptureMarker[] _markers;
    private readonly CaptureGap[] _gaps;

    /// <summary>Creates a take and snapshots all supplied metadata, poses, and audio tracks.</summary>
    public MotionCaptureTake(
        FrameRate timebase,
        ReadOnlySpan<string> actorIds,
        ReadOnlySpan<CaptureClockMapping> clockMappings,
        ReadOnlySpan<CaptureActorCalibration> calibrations,
        ReadOnlySpan<MotionCaptureFrame> frames,
        ReadOnlySpan<CaptureAudioTrack> audioTracks,
        ReadOnlySpan<CaptureMarker> markers,
        ReadOnlySpan<CaptureGap> gaps)
    {
        if (timebase.Numerator <= 0)
        {
            throw new ArgumentException("The take timebase must be initialized.", nameof(timebase));
        }

        if (actorIds.Length > MaximumActors || frames.Length > MaximumFrames ||
            audioTracks.Length > MaximumAudioTracks ||
            clockMappings.Length > MaximumMetadataEntries || calibrations.Length > MaximumMetadataEntries ||
            markers.Length > MaximumMetadataEntries || gaps.Length > MaximumMetadataEntries)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), "Take data exceeds a configured capacity.");
        }

        Timebase = timebase;
        _actorIds = actorIds.ToArray();
        _clockMappings = clockMappings.ToArray();
        _calibrations = calibrations.ToArray();
        MotionCaptureFrame[] suppliedFrames = frames.ToArray();
        for (int i = 0; i < suppliedFrames.Length; i++)
        {
            if (suppliedFrames[i] is null)
            {
                throw new ArgumentException("Pose frames cannot be null.", nameof(frames));
            }
        }

        _frames = suppliedFrames
            .OrderBy(static frame => frame.TimestampTicks)
            .ThenBy(static frame => frame.StreamOrder)
            .ThenBy(static frame => frame.SourceOrdinal)
            .ThenBy(static frame => frame.StreamId, StringComparer.Ordinal)
            .ToArray();
        _audioTracks = audioTracks.ToArray();
        _markers = markers.ToArray().OrderBy(static marker => marker.TimestampTicks).ToArray();
        _gaps = gaps.ToArray();

        var knownActors = new HashSet<string>(StringComparer.Ordinal);
        foreach (string actorId in _actorIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
            if (!knownActors.Add(actorId))
            {
                throw new ArgumentException("Actor identifiers must be unique.", nameof(actorIds));
            }
        }

        for (int i = 0; i < _calibrations.Length; i++)
        {
            if (!knownActors.Contains(_calibrations[i].ActorId))
            {
                throw new ArgumentException("Calibration refers to an unknown actor.", nameof(calibrations));
            }
        }

        for (int i = 0; i < _clockMappings.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(_clockMappings[i].StreamId) || _clockMappings[i].DeviceRate.Numerator <= 0)
            {
                throw new ArgumentException("Clock mappings require a stream id and initialized device rate.", nameof(clockMappings));
            }
        }

        long bonePoseCount = 0;
        long channelCount = 0;
        for (int i = 0; i < _frames.Length; i++)
        {
            MotionCaptureFrame frame = _frames[i];
            if (frame.Bones.Length > MaximumBonesPerFrame || frame.Channels.Length > MaximumChannelsPerFrame)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "A pose frame exceeds configured channel or bone capacity.");
            }

            bonePoseCount += frame.Bones.Length;
            if (bonePoseCount > MaximumTotalBonePoses)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "Take bone poses exceed configured capacity.");
            }

            channelCount += frame.Channels.Length;
            if (channelCount > MaximumTotalChannels)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "Take scalar channels exceed configured capacity.");
            }

            if (!knownActors.Contains(frame.ActorId))
            {
                throw new ArgumentException("Pose frame refers to an unknown actor.", nameof(frames));
            }
        }

        long audioScalarCount = 0;
        for (int i = 0; i < _audioTracks.Length; i++)
        {
            CaptureAudioTrack track = _audioTracks[i] ?? throw new ArgumentException("Audio tracks cannot be null.", nameof(audioTracks));
            if (track.ActorId.Length != 0 && !knownActors.Contains(track.ActorId))
            {
                throw new ArgumentException("Audio track refers to an unknown actor.", nameof(audioTracks));
            }

            audioScalarCount += track.InterleavedSamples.Length;
            if (audioScalarCount > MaximumTotalAudioScalars)
            {
                throw new ArgumentOutOfRangeException(nameof(audioTracks), "Take audio exceeds configured capacity.");
            }
        }

        for (int i = 0; i < _markers.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(_markers[i].Name) || _markers[i].Value is null)
            {
                throw new ArgumentException("Markers require a name and nonnull value.", nameof(markers));
            }
        }

        for (int i = 0; i < _gaps.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(_gaps[i].StreamId) || _gaps[i].EndTicks < _gaps[i].StartTicks)
            {
                throw new ArgumentException("Gap intervals require a stream id and ordered boundaries.", nameof(gaps));
            }
        }

    }

    /// <summary>Gets the exact session tick rate.</summary>
    public FrameRate Timebase { get; }
    /// <summary>Gets the take's stable actor identifiers.</summary>
    public ReadOnlySpan<string> ActorIds => _actorIds;
    /// <summary>Gets device-to-session clock mappings.</summary>
    public ReadOnlySpan<CaptureClockMapping> ClockMappings => _clockMappings;
    /// <summary>Gets per-actor calibration data.</summary>
    public ReadOnlySpan<CaptureActorCalibration> Calibrations => _calibrations;
    /// <summary>Gets captured pose frames sorted by timestamp, stream order, then source ordinal.</summary>
    public ReadOnlySpan<MotionCaptureFrame> Frames => _frames;
    /// <summary>Gets independently timestamped dialogue or ambient audio tracks.</summary>
    public ReadOnlySpan<CaptureAudioTrack> AudioTracks => _audioTracks;
    /// <summary>Gets named timeline markers sorted by absolute session time.</summary>
    public ReadOnlySpan<CaptureMarker> Markers => _markers;
    /// <summary>Gets known loss and missing-data intervals.</summary>
    public ReadOnlySpan<CaptureGap> Gaps => _gaps;

}
