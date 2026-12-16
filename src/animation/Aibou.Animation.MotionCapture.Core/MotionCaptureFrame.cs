using System.Numerics;

namespace Aibou.Animation.MotionCapture;

/// <summary>A portable, session-timestamped actor pose.</summary>
public sealed class MotionCaptureFrame
{
    private readonly CaptureBonePose[] _bones;
    private readonly CaptureScalarChannel[] _channels;

    /// <summary>Creates a pose frame without scalar channels.</summary>
    public MotionCaptureFrame(
        string actorId,
        string streamId,
        long timestampTicks,
        int streamOrder,
        long sourceOrdinal,
        Vector3 rootPosition,
        Quaternion rootRotation,
        ReadOnlySpan<CaptureBonePose> bones)
        : this(actorId, streamId, timestampTicks, streamOrder, sourceOrdinal, rootPosition, rootRotation, bones, default)
    {
    }

    /// <summary>Creates a pose frame. The bone list is copied and bone names must be unique.</summary>
    public MotionCaptureFrame(
        string actorId,
        string streamId,
        long timestampTicks,
        int streamOrder,
        long sourceOrdinal,
        Vector3 rootPosition,
        Quaternion rootRotation,
        ReadOnlySpan<CaptureBonePose> bones,
        ReadOnlySpan<CaptureScalarChannel> channels)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ArgumentOutOfRangeException.ThrowIfNegative(streamOrder);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceOrdinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bones.Length, MotionCaptureTake.MaximumBonesPerFrame, nameof(bones));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels.Length, MotionCaptureTake.MaximumChannelsPerFrame, nameof(channels));
        if (!float.IsFinite(rootPosition.X) || !float.IsFinite(rootPosition.Y) || !float.IsFinite(rootPosition.Z) ||
            !float.IsFinite(rootRotation.X) || !float.IsFinite(rootRotation.Y) ||
            !float.IsFinite(rootRotation.Z) || !float.IsFinite(rootRotation.W) ||
            !float.IsFinite(rootRotation.LengthSquared()) || rootRotation.LengthSquared() < 1e-12f)
        {
            throw new ArgumentException("Root transform values must be finite and rotation must be nonzero.");
        }

        ActorId = actorId;
        StreamId = streamId;
        TimestampTicks = timestampTicks;
        StreamOrder = streamOrder;
        SourceOrdinal = sourceOrdinal;
        RootPosition = rootPosition;
        RootRotation = Quaternion.Normalize(rootRotation);
        _bones = bones.ToArray();
        Array.Sort(_bones, static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
        for (int i = 0; i < _bones.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(_bones[i].Name) ||
                (i > 0 && StringComparer.Ordinal.Equals(_bones[i - 1].Name, _bones[i].Name)))
            {
                throw new ArgumentException("Bone names must be nonempty and unique.", nameof(bones));
            }

            _bones[i] = CaptureBonePose.Create(
                _bones[i].Name,
                _bones[i].Position,
                _bones[i].Rotation,
                _bones[i].Scale);
        }

        _channels = channels.ToArray();
        Array.Sort(_channels, static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
        for (int i = 0; i < _channels.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(_channels[i].Name) || !float.IsFinite(_channels[i].Value) ||
                (i > 0 && StringComparer.Ordinal.Equals(_channels[i - 1].Name, _channels[i].Name)))
            {
                throw new ArgumentException("Channel names must be nonempty and unique and values must be finite.", nameof(channels));
            }
        }
    }

    /// <summary>Gets the stable actor identifier.</summary>
    public string ActorId { get; }
    /// <summary>Gets the source stream identifier.</summary>
    public string StreamId { get; }
    /// <summary>Gets the absolute timestamp in the take's session ticks.</summary>
    public long TimestampTicks { get; }
    /// <summary>Gets the stable stream tie-break order.</summary>
    public int StreamOrder { get; }
    /// <summary>Gets the source sequence ordinal tie-breaker.</summary>
    public long SourceOrdinal { get; }
    /// <summary>Gets the root position.</summary>
    public Vector3 RootPosition { get; }
    /// <summary>Gets the root rotation.</summary>
    public Quaternion RootRotation { get; }
    /// <summary>Gets the sorted, immutable bone pose view.</summary>
    public ReadOnlySpan<CaptureBonePose> Bones => _bones;
    /// <summary>Gets the sorted, immutable scalar channel view.</summary>
    public ReadOnlySpan<CaptureScalarChannel> Channels => _channels;
}
