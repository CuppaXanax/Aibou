namespace Aibou.Animation.MotionCapture;

/// <summary>A bounded, thread-safe pose queue with explicit overflow accounting.</summary>
public sealed class BoundedMotionCaptureBuffer
{
    private readonly MotionCaptureFrame?[] _frames;
    private readonly LiveCaptureSlot[]? _liveSlots;
    private readonly CaptureOverflowPolicy _overflowPolicy;
    private readonly object _gate = new();
    private int _readIndex;
    private int _writeIndex;
    private int _count;
    private long _droppedCount;
    private long _generation;
    private int _borrowedSlotIndex = -1;

    /// <summary>Creates a fixed-capacity buffer.</summary>
    public BoundedMotionCaptureBuffer(int capacity, CaptureOverflowPolicy overflowPolicy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, MotionCaptureTake.MaximumFrames, nameof(capacity));

        if (!Enum.IsDefined(overflowPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(overflowPolicy));
        }

        _frames = new MotionCaptureFrame[capacity];
        _overflowPolicy = overflowPolicy;
    }

    internal BoundedMotionCaptureBuffer(
        int capacity,
        CaptureOverflowPolicy overflowPolicy,
        int maximumSamplesPerFrame,
        int maximumNameBytesPerFrame)
        : this(capacity, overflowPolicy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumSamplesPerFrame);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumSamplesPerFrame, MotionCaptureTake.MaximumBonesPerFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumNameBytesPerFrame);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumNameBytesPerFrame, 65_507);

        const long maximumBufferStorageBytes = 64L * 1024 * 1024;
        long estimatedBytes = (long)capacity * (maximumSamplesPerFrame * 96L + maximumNameBytesPerFrame);
        if (estimatedBytes > maximumBufferStorageBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Live capture slot storage exceeds 64 MiB.");
        }

        _liveSlots = new LiveCaptureSlot[capacity];
        for (int i = 0; i < _liveSlots.Length; i++)
        {
            _liveSlots[i] = new LiveCaptureSlot(maximumSamplesPerFrame, maximumNameBytesPerFrame);
        }
    }

    /// <summary>Gets the fixed queue capacity.</summary>
    public int Capacity => _frames.Length;
    /// <summary>Gets the number of queued frames.</summary>
    public int Count { get { lock (_gate) { return _count; } } }
    /// <summary>Gets cumulative live frames dropped due to overflow.</summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);
    /// <summary>Gets the generation, incremented whenever queued stale frames are flushed.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Queues a frame or reports explicit saturation according to the configured policy.</summary>
    public bool TryWrite(MotionCaptureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            WaitForBorrowedWriteSlot();
            if (_count == _frames.Length)
            {
                if (_overflowPolicy == CaptureOverflowPolicy.RejectNewest)
                {
                    return false;
                }

                ClearSlot(_readIndex);
                _readIndex = (_readIndex + 1) % _frames.Length;
                _count--;
                Interlocked.Increment(ref _droppedCount);
            }

            _liveSlots?[_writeIndex].Clear();
            _frames[_writeIndex] = frame;
            _writeIndex = (_writeIndex + 1) % _frames.Length;
            _count++;
            return true;
        }
    }

    /// <summary>Dequeues the oldest frame without allocating.</summary>
    public bool TryRead(out MotionCaptureFrame? frame)
    {
        lock (_gate)
        {
            while (_borrowedSlotIndex >= 0)
            {
                Monitor.Wait(_gate);
            }

            if (_count == 0)
            {
                frame = null;
                return false;
            }

            frame = _frames[_readIndex];
            if (_liveSlots?[_readIndex].HasData == true)
            {
                frame = CreateSnapshot(_liveSlots[_readIndex]);
            }

            ClearSlot(_readIndex);
            _readIndex = (_readIndex + 1) % _frames.Length;
            _count--;
            return true;
        }
    }

    /// <summary>Consumes the oldest live packet through borrowed spans without allocating a frame snapshot.</summary>
    public bool TryReadBorrowed(BorrowedMotionCapturePacketHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        LiveCaptureSlot slot;
        int slotIndex;
        lock (_gate)
        {
            if (_count == 0 || _borrowedSlotIndex >= 0 || _liveSlots?[_readIndex].HasData != true)
            {
                return false;
            }

            slotIndex = _readIndex;
            slot = _liveSlots[slotIndex];
            _borrowedSlotIndex = slotIndex;
            _readIndex = (_readIndex + 1) % _frames.Length;
            _count--;
        }

        try
        {
            handler(
                slot.Info,
                slot.NameBytes.AsSpan(0, slot.NameByteCount),
                slot.Samples.AsSpan(0, slot.SampleCount));
            return true;
        }
        finally
        {
            lock (_gate)
            {
                slot.Clear();
                _borrowedSlotIndex = -1;
                Monitor.PulseAll(_gate);
            }
        }
    }

    /// <summary>Discards queued frames after a seek or source discontinuity.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            while (_borrowedSlotIndex >= 0)
            {
                Monitor.Wait(_gate);
            }

            Array.Clear(_frames);
            if (_liveSlots is not null)
            {
                foreach (LiveCaptureSlot slot in _liveSlots)
                {
                    slot.Clear();
                }
            }

            _readIndex = 0;
            _writeIndex = 0;
            _count = 0;
            Interlocked.Increment(ref _generation);
        }
    }

    internal RawCaptureWriteResult TryWriteRaw(
        ReadOnlySpan<byte> packet,
        ReadOnlySpan<VmcPoseSample> samples,
        MotionCapturePacketInfo info)
    {
        if (_liveSlots is null)
        {
            return RawCaptureWriteResult.Invalid;
        }

        if (samples.Length > _liveSlots[0].Samples.Length)
        {
            return RawCaptureWriteResult.Invalid;
        }

        int nameByteCount = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            VmcPoseSample sample = samples[i];
            if (sample.Kind is not (VmcPoseKind.Bone or VmcPoseKind.Blend) ||
                sample.NameOffset < 0 ||
                sample.NameByteLength < 0 ||
                sample.NameOffset > packet.Length - sample.NameByteLength)
            {
                return RawCaptureWriteResult.Invalid;
            }

            if (sample.NameByteLength > _liveSlots[0].NameBytes.Length - nameByteCount)
            {
                return RawCaptureWriteResult.Invalid;
            }

            nameByteCount += sample.NameByteLength;
        }

        lock (_gate)
        {
            WaitForBorrowedWriteSlot();
            if (_count == _frames.Length)
            {
                if (_overflowPolicy == CaptureOverflowPolicy.RejectNewest)
                {
                    return RawCaptureWriteResult.Rejected;
                }

                ClearSlot(_readIndex);
                _readIndex = (_readIndex + 1) % _frames.Length;
                _count--;
                Interlocked.Increment(ref _droppedCount);
            }

            LiveCaptureSlot slot = _liveSlots[_writeIndex];
            slot.Info = info;
            int nameOffset = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                VmcPoseSample sample = samples[i];
                ReadOnlySpan<byte> name = sample.GetNameBytes(packet);
                name.CopyTo(slot.NameBytes.AsSpan(nameOffset));
                slot.Samples[i] = sample with { NameOffset = nameOffset };
                nameOffset += name.Length;
            }

            slot.SampleCount = samples.Length;
            slot.NameByteCount = nameByteCount;
            slot.HasData = true;
            _frames[_writeIndex] = null;
            _writeIndex = (_writeIndex + 1) % _frames.Length;
            _count++;
            return RawCaptureWriteResult.Written;
        }
    }

    private void ClearSlot(int index)
    {
        _frames[index] = null;
        _liveSlots?[index].Clear();
    }

    private void WaitForBorrowedWriteSlot()
    {
        while (_liveSlots is not null && _borrowedSlotIndex == _writeIndex)
        {
            Monitor.Wait(_gate);
        }
    }

    private static MotionCaptureFrame CreateSnapshot(LiveCaptureSlot slot)
    {
        CaptureBonePose[] bones = new CaptureBonePose[slot.SampleCount];
        CaptureScalarChannel[] channels = new CaptureScalarChannel[slot.SampleCount];
        int boneCount = 0;
        int channelCount = 0;
        for (int i = 0; i < slot.SampleCount; i++)
        {
            VmcPoseSample sample = slot.Samples[i];
            string name = System.Text.Encoding.UTF8.GetString(
                slot.NameBytes.AsSpan(sample.NameOffset, sample.NameByteLength));
            if (sample.Kind == VmcPoseKind.Bone)
            {
                bones[boneCount++] = CaptureBonePose.Create(name, sample.Position, sample.Rotation, sample.Scale);
            }
            else
            {
                channels[channelCount++] = CaptureScalarChannel.Create(name, sample.Value);
            }
        }

        return new MotionCaptureFrame(
            slot.Info.ActorId,
            slot.Info.StreamId,
            slot.Info.TimestampTicks,
            slot.Info.StreamOrder,
            slot.Info.SourceOrdinal,
            slot.Info.RootPosition,
            slot.Info.RootRotation,
            bones.AsSpan(0, boneCount),
            channels.AsSpan(0, channelCount));
    }

    private sealed class LiveCaptureSlot(int maximumSamples, int maximumNameBytes)
    {
        public readonly VmcPoseSample[] Samples = new VmcPoseSample[maximumSamples];
        public readonly byte[] NameBytes = new byte[maximumNameBytes];
        public MotionCapturePacketInfo Info;
        public int SampleCount;
        public int NameByteCount;
        public bool HasData;

        public void Clear()
        {
            Array.Clear(Samples, 0, SampleCount);
            SampleCount = 0;
            NameByteCount = 0;
            HasData = false;
        }
    }
}
