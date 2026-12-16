using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content.Assets;

namespace Aibou.Animation.MotionCapture;

/// <summary>Prepared allocation-free random-access replay of one actor's captured take.</summary>
public sealed class MotionCaptureReplay
{
    private readonly MotionCaptureTake _take;
    private readonly AibouSkeleton _skeleton;
    private readonly BoundFrame[] _frames;
    private readonly Vector3[] _bindPositions;
    private readonly Quaternion[] _bindRotations;
    private readonly Vector3[] _bindScales;
    private readonly CaptureActorCalibration _calibration;

    /// <summary>Prepares actor frame bindings against a skeleton before entering the evaluation path.</summary>
    public MotionCaptureReplay(MotionCaptureTake take, string actorId, AibouSkeleton skeleton)
        : this(take, actorId, skeleton, MotionCaptureNameMap.Identity)
    {
    }

    /// <summary>Prepares actor bindings with an optional humanoid and ARKit name map.</summary>
    public MotionCaptureReplay(
        MotionCaptureTake take,
        string actorId,
        AibouSkeleton skeleton,
        MotionCaptureNameMap nameMap)
    {
        ArgumentNullException.ThrowIfNull(take);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(nameMap);
        _take = take;
        _skeleton = skeleton;
        bool actorExists = false;
        foreach (string id in take.ActorIds)
        {
            if (StringComparer.Ordinal.Equals(id, actorId))
            {
                actorExists = true;
                break;
            }
        }

        if (!actorExists)
        {
            throw new ArgumentException("Actor is not present in the take.", nameof(actorId));
        }

        _bindPositions = new Vector3[skeleton.Joints.Length];
        _bindRotations = new Quaternion[skeleton.Joints.Length];
        _bindScales = new Vector3[skeleton.Joints.Length];
        for (int i = 0; i < skeleton.Joints.Length; i++)
        {
            _bindPositions[i] = skeleton.Joints[i].RestLocalTransform.Position;
            _bindRotations[i] = NormalizeOrIdentity(skeleton.Joints[i].RestLocalTransform.Rotation);
            _bindScales[i] = skeleton.Joints[i].RestLocalTransform.Scale;
        }

        var jointLookup = new Dictionary<string, int>(skeleton.Joints.Length, StringComparer.Ordinal);
        for (int i = 0; i < skeleton.Joints.Length; i++)
        {
            if (!string.IsNullOrEmpty(skeleton.Joints[i].Name))
            {
                jointLookup.TryAdd(skeleton.Joints[i].Name, i);
            }

            if (nameMap.TryMapHumanoidBoneName(skeleton.Joints[i].HumanoidBoneName, out string humanoidName))
            {
                jointLookup.TryAdd(humanoidName, i);
            }
        }

        var boundFrames = new List<BoundFrame>();
        foreach (MotionCaptureFrame frame in take.Frames)
        {
            if (!StringComparer.Ordinal.Equals(frame.ActorId, actorId))
            {
                continue;
            }

            var positions = new Vector3[skeleton.Joints.Length];
            var rotations = new Quaternion[skeleton.Joints.Length];
            var scales = new Vector3[skeleton.Joints.Length];
            var present = new bool[skeleton.Joints.Length];
            foreach (CaptureBonePose bone in frame.Bones)
            {
                if (!jointLookup.TryGetValue(nameMap.MapBoneName(bone.Name), out int joint))
                {
                    continue;
                }

                positions[joint] = bone.Position;
                rotations[joint] = bone.Rotation;
                scales[joint] = bone.Scale;
                present[joint] = true;
            }

            CaptureScalarChannel[] channels = MapChannels(frame.Channels, nameMap);
            boundFrames.Add(new BoundFrame(
                frame.TimestampTicks,
                frame.RootPosition,
                frame.RootRotation,
                positions,
                rotations,
                scales,
                present,
                channels));
        }

        if (boundFrames.Count == 0)
        {
            throw new ArgumentException("The selected actor has no pose frames.", nameof(take));
        }

        _frames = boundFrames.ToArray();
        _calibration = default;
        foreach (CaptureActorCalibration calibration in take.Calibrations)
        {
            if (StringComparer.Ordinal.Equals(calibration.ActorId, actorId))
            {
                _calibration = calibration;
                break;
            }
        }

        if (_calibration.ActorId is null)
        {
            _calibration = new CaptureActorCalibration(actorId, Vector3.Zero, Quaternion.Identity, 1f);
        }
    }

    /// <summary>Gets the target skeleton prepared by this replay.</summary>
    public AibouSkeleton Skeleton => _skeleton;
    /// <summary>Gets the actor identifier being replayed.</summary>
    public string ActorId => _calibration.ActorId;
    /// <summary>Gets the latest evaluated root position.</summary>
    public Vector3 RootPosition { get; private set; }
    /// <summary>Gets the latest evaluated root rotation.</summary>
    public Quaternion RootRotation { get; private set; } = Quaternion.Identity;

    /// <summary>Samples the take at an absolute session tick without firing markers or external effects.</summary>
    public void Evaluate(long timestampTicks, SkeletonPose destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (destination.JointCount != _skeleton.Joints.Length)
        {
            throw new ArgumentException("Destination pose must match the prepared skeleton.", nameof(destination));
        }

        int right = LowerBound(timestampTicks);
        int left;
        float amount;
        if (right == 0)
        {
            left = right = 0;
            amount = 0f;
        }
        else if (right == _frames.Length)
        {
            left = right = _frames.Length - 1;
            amount = 0f;
        }
        else if (_frames[right].TimestampTicks == timestampTicks)
        {
            left = right;
            amount = 0f;
        }
        else
        {
            left = right - 1;
            long start = _frames[left].TimestampTicks;
            long delta = checked(_frames[right].TimestampTicks - start);
            amount = (float)((double)(timestampTicks - start) / delta);
        }

        BoundFrame a = _frames[left];
        BoundFrame b = _frames[right];
        RootPosition = Vector3.Transform(
            Vector3.Lerp(a.RootPosition, b.RootPosition, amount) * _calibration.UnitScale,
            _calibration.RotationOffset) + _calibration.PositionOffset;
        RootRotation = NormalizeOrIdentity(_calibration.RotationOffset * Quaternion.Slerp(a.RootRotation, b.RootRotation, amount));

        for (int joint = 0; joint < destination.JointCount; joint++)
        {
            bool hasA = a.Present[joint];
            bool hasB = b.Present[joint];
            if (hasA && hasB)
            {
                destination.LocalPositions[joint] = Vector3.Lerp(a.Positions[joint], b.Positions[joint], amount);
                destination.LocalRotations[joint] = NormalizeOrIdentity(Quaternion.Slerp(a.Rotations[joint], b.Rotations[joint], amount));
                destination.LocalScales[joint] = Vector3.Lerp(a.Scales[joint], b.Scales[joint], amount);
            }
            else if (hasA || hasB)
            {
                BoundFrame source = hasA ? a : b;
                destination.LocalPositions[joint] = source.Positions[joint];
                destination.LocalRotations[joint] = source.Rotations[joint];
                destination.LocalScales[joint] = source.Scales[joint];
            }
            else
            {
                destination.LocalPositions[joint] = _bindPositions[joint];
                destination.LocalRotations[joint] = _bindRotations[joint];
                destination.LocalScales[joint] = _bindScales[joint];
            }
        }
    }

    /// <summary>Copies markers crossed in forward playback interval (previous, current] into caller storage.</summary>
    public int CopyCrossedMarkers(long previousTicks, long currentTicks, Span<CaptureMarker> destination, out bool truncated)
    {
        truncated = false;
        if (currentTicks <= previousTicks)
        {
            return 0;
        }

        ReadOnlySpan<CaptureMarker> markers = _take.Markers;
        int index = FirstMarkerAfter(previousTicks, markers);
        int count = 0;
        while (index < markers.Length && markers[index].TimestampTicks <= currentTicks)
        {
            if (count == destination.Length)
            {
                truncated = true;
                break;
            }

            destination[count++] = markers[index++];
        }

        return count;
    }

    /// <summary>Copies scalar channels sampled at an absolute session tick into caller storage.</summary>
    public int CopyChannelsAt(long timestampTicks, Span<CaptureScalarChannel> destination, out bool truncated)
    {
        truncated = false;
        int right = LowerBound(timestampTicks);
        int left;
        float amount;
        if (right == 0)
        {
            left = right = 0;
            amount = 0f;
        }
        else if (right == _frames.Length)
        {
            left = right = _frames.Length - 1;
            amount = 0f;
        }
        else if (_frames[right].TimestampTicks == timestampTicks)
        {
            left = right;
            amount = 0f;
        }
        else
        {
            left = right - 1;
            long start = _frames[left].TimestampTicks;
            long delta = checked(_frames[right].TimestampTicks - start);
            amount = (float)((double)(timestampTicks - start) / delta);
        }

        ReadOnlySpan<CaptureScalarChannel> a = _frames[left].Channels;
        ReadOnlySpan<CaptureScalarChannel> b = _frames[right].Channels;
        int ai = 0;
        int bi = 0;
        int count = 0;
        while (ai < a.Length || bi < b.Length)
        {
            bool hasA = ai < a.Length;
            bool hasB = bi < b.Length;
            CaptureScalarChannel channel;
            if (hasA && hasB && StringComparer.Ordinal.Equals(a[ai].Name, b[bi].Name))
            {
                channel = new CaptureScalarChannel(a[ai].Name, float.Lerp(a[ai].Value, b[bi].Value, amount));
                ai++;
                bi++;
            }
            else if (hasA && (!hasB || StringComparer.Ordinal.Compare(a[ai].Name, b[bi].Name) < 0))
            {
                channel = a[ai++];
            }
            else
            {
                channel = b[bi++];
            }

            if (count == destination.Length)
            {
                truncated = true;
                break;
            }

            destination[count++] = channel;
        }

        return count;
    }

    /// <summary>Copies a range of interleaved audio scalars from the selected track without allocating.</summary>
    public bool CopyAudio(int trackIndex, int startSampleFrame, Span<float> destination, out int copiedScalars)
    {
        copiedScalars = 0;
        ReadOnlySpan<CaptureAudioTrack> tracks = _take.AudioTracks;
        if ((uint)trackIndex >= (uint)tracks.Length || startSampleFrame < 0)
        {
            return false;
        }

        CaptureAudioTrack track = tracks[trackIndex];
        if (startSampleFrame > track.SampleFrameCount)
        {
            return false;
        }

        int sourceOffset = checked(startSampleFrame * track.ChannelCount);
        if (sourceOffset > track.InterleavedSamples.Length)
        {
            return false;
        }

        int availableFrames = track.SampleFrameCount - startSampleFrame;
        int destinationFrames = destination.Length / track.ChannelCount;
        int copiedFrames = System.Math.Min(availableFrames, destinationFrames);
        copiedScalars = copiedFrames * track.ChannelCount;
        track.InterleavedSamples.Slice(sourceOffset, copiedScalars).CopyTo(destination);
        return true;
    }

    private int LowerBound(long timestampTicks)
    {
        int low = 0;
        int high = _frames.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_frames[middle].TimestampTicks < timestampTicks)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static int FirstMarkerAfter(long timestamp, ReadOnlySpan<CaptureMarker> markers)
    {
        int low = 0;
        int high = markers.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (markers[middle].TimestampTicks <= timestamp)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static Quaternion NormalizeOrIdentity(Quaternion value) =>
        !float.IsFinite(value.LengthSquared()) || value.LengthSquared() < 1e-12f
            ? Quaternion.Identity
            : Quaternion.Normalize(value);

    private static CaptureScalarChannel[] MapChannels(
        ReadOnlySpan<CaptureScalarChannel> source,
        MotionCaptureNameMap nameMap)
    {
        if (ReferenceEquals(nameMap, MotionCaptureNameMap.Identity))
        {
            return source.ToArray();
        }

        var mapped = new List<CaptureScalarChannel>(source.Length);
        foreach (CaptureScalarChannel channel in source)
        {
            string name = nameMap.MapChannelName(channel.Name);
            int existing = -1;
            for (int i = 0; i < mapped.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(mapped[i].Name, name))
                {
                    existing = i;
                    break;
                }
            }

            var value = new CaptureScalarChannel(name, channel.Value);
            if (existing < 0)
            {
                mapped.Add(value);
            }
            else
            {
                mapped[existing] = value;
            }
        }

        CaptureScalarChannel[] result = mapped.ToArray();
        Array.Sort(result, static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
        return result;
    }

    private sealed record BoundFrame(
        long TimestampTicks,
        Vector3 RootPosition,
        Quaternion RootRotation,
        Vector3[] Positions,
        Quaternion[] Rotations,
        Vector3[] Scales,
        bool[] Present,
        CaptureScalarChannel[] Channels);
}
