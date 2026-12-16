using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Receives VMC OSC datagrams into a bounded, thread-safe pose buffer.</summary>
public sealed class UdpMotionCaptureReceiver : IAsyncDisposable
{
    private const int MaximumDatagramBytes = 65_507;
    private const int MaximumSamplesPerDatagram = 4096;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private readonly IPEndPoint _localEndPoint;
    private readonly string _actorId;
    private readonly string _streamId;
    private readonly int _streamOrder;
    private readonly CaptureClockMapping _clockMapping;
    private readonly FrameRate _sessionTimebase;
    private readonly Func<long> _deviceClock;
    private readonly object _gate = new();
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Socket? _socket;
    private IPEndPoint? _boundEndPoint;
    private bool _started;
    private bool _disposed;
    private long _sourceOrdinal = -1;
    private long _receivedDatagrams;
    private long _malformedDatagrams;
    private long _ignoredDatagrams;
    private long _rejectedFrames;
    private Vector3 _rootPosition;
    private Quaternion _rootRotation = Quaternion.Identity;

    /// <summary>Creates a live receiver. The supplied device clock must use the mapping's device rate.</summary>
    public UdpMotionCaptureReceiver(
        IPEndPoint localEndPoint,
        string actorId,
        string streamId,
        int streamOrder,
        CaptureClockMapping clockMapping,
        FrameRate sessionTimebase,
        int bufferCapacity,
        FrameRate nominalCaptureRate,
        Func<long>? deviceClock = null,
        CaptureOverflowPolicy overflowPolicy = CaptureOverflowPolicy.DropOldest)
    {
        ArgumentNullException.ThrowIfNull(localEndPoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ArgumentOutOfRangeException.ThrowIfNegative(streamOrder);
        if (!StringComparer.Ordinal.Equals(clockMapping.StreamId, streamId) || clockMapping.DeviceRate.Numerator <= 0)
        {
            throw new ArgumentException("The clock mapping must be initialized and match the stream.", nameof(clockMapping));
        }

        if (sessionTimebase.Numerator <= 0)
        {
            throw new ArgumentException("The session timebase must be initialized.", nameof(sessionTimebase));
        }

        _localEndPoint = new IPEndPoint(localEndPoint.Address, localEndPoint.Port);
        _actorId = actorId;
        _streamId = streamId;
        _streamOrder = streamOrder;
        _clockMapping = clockMapping;
        _sessionTimebase = sessionTimebase;
        if (deviceClock is null)
        {
            int stopwatchRate = checked((int)Stopwatch.Frequency);
            if (clockMapping.DeviceRate != new FrameRate(stopwatchRate))
            {
                throw new ArgumentException("The default device clock uses Stopwatch.Frequency; provide a matching mapping or clock.", nameof(clockMapping));
            }

            _deviceClock = Stopwatch.GetTimestamp;
        }
        else
        {
            _deviceClock = deviceClock;
        }

        Buffer = new BoundedMotionCaptureBuffer(bufferCapacity, overflowPolicy);
        Diagnostics = new CaptureTimingDiagnostics(sessionTimebase, nominalCaptureRate);
    }

    /// <summary>Gets the bounded pose buffer populated by this receiver.</summary>
    public BoundedMotionCaptureBuffer Buffer { get; }
    /// <summary>Gets timestamp jitter and reorder diagnostics.</summary>
    public CaptureTimingDiagnostics Diagnostics { get; }
    /// <summary>Gets the bound endpoint after receiving has started.</summary>
    public IPEndPoint? BoundEndPoint
    {
        get
        {
            lock (_gate)
            {
                return _boundEndPoint is null
                    ? null
                    : new IPEndPoint(_boundEndPoint.Address, _boundEndPoint.Port);
            }
        }
    }
    /// <summary>Gets the number of received UDP datagrams.</summary>
    public long ReceivedDatagramCount => Interlocked.Read(ref _receivedDatagrams);
    /// <summary>Gets the number of malformed or over-capacity datagrams.</summary>
    public long MalformedDatagramCount => Interlocked.Read(ref _malformedDatagrams);
    /// <summary>Gets the number of valid datagrams containing no supported pose samples.</summary>
    public long IgnoredDatagramCount => Interlocked.Read(ref _ignoredDatagrams);
    /// <summary>Gets the number of frames rejected by a full RejectNewest buffer.</summary>
    public long RejectedFrameCount => Interlocked.Read(ref _rejectedFrames);

    /// <summary>Runs until cancellation or disposal, decoding datagrams into the bounded buffer.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        Socket socket;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                throw new InvalidOperationException("The receiver can only be started once.");
            }

            socket = new Socket(_localEndPoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(_localEndPoint);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            _started = true;
            _socket = socket;
            _boundEndPoint = (IPEndPoint)socket.LocalEndPoint!;
        }

        byte[] packet = new byte[MaximumDatagramBytes];
        VmcPoseSample[] samples = new VmcPoseSample[MaximumSamplesPerDatagram];
        CaptureBonePose[] bones = new CaptureBonePose[MaximumSamplesPerDatagram];
        CaptureScalarChannel[] channels = new CaptureScalarChannel[MaximumSamplesPerDatagram];
        EndPoint remoteEndPoint = _localEndPoint.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                SocketReceiveFromResult received = await socket.ReceiveFromAsync(
                    packet,
                    SocketFlags.None,
                    remoteEndPoint,
                    cancellationToken).ConfigureAwait(false);
                Interlocked.Increment(ref _receivedDatagrams);
                if (!ProcessDatagram(packet.AsSpan(0, received.ReceivedBytes), samples, bones, channels))
                {
                    Interlocked.Increment(ref _malformedDatagrams);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed))
        {
            return;
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed))
        {
            return;
        }
        finally
        {
            lock (_gate)
            {
                _socket = null;
                _boundEndPoint = null;
            }

            socket.Dispose();
            _stopped.TrySetResult();
        }
    }

    /// <summary>Stops a running receive loop and releases its socket.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return new ValueTask(_stopped.Task);
            }

            _disposed = true;
            _socket?.Dispose();
            _socket = null;
            _boundEndPoint = null;
            if (!_started)
            {
                _stopped.TrySetResult();
            }
        }

        return new ValueTask(_stopped.Task);
    }

    private bool ProcessDatagram(
        ReadOnlySpan<byte> packet,
        Span<VmcPoseSample> samples,
        Span<CaptureBonePose> bones,
        Span<CaptureScalarChannel> channels)
    {
        if (!OscVmcDecoder.TryDecode(packet, samples, out int sampleCount))
        {
            return false;
        }

        if (sampleCount == 0)
        {
            Interlocked.Increment(ref _ignoredDatagrams);
            return true;
        }

        int boneCount = 0;
        int channelCount = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            VmcPoseSample sample = samples[i];
            string name = StrictUtf8.GetString(sample.GetNameBytes(packet));
            if (sample.Kind == VmcPoseKind.Root)
            {
                _rootPosition = sample.Position;
                _rootRotation = sample.Rotation;
            }
            else if (sample.Kind == VmcPoseKind.Bone)
            {
                int existing = FindBone(bones[..boneCount], name);
                CaptureBonePose pose = CaptureBonePose.Create(name, sample.Position, sample.Rotation, sample.Scale);
                if (existing >= 0)
                {
                    bones[existing] = pose;
                }
                else if (boneCount < bones.Length)
                {
                    bones[boneCount++] = pose;
                }
                else
                {
                    return false;
                }
            }
            else
            {
                int existing = FindChannel(channels[..channelCount], name);
                CaptureScalarChannel channel = CaptureScalarChannel.Create(name, sample.Value);
                if (existing >= 0)
                {
                    channels[existing] = channel;
                }
                else if (channelCount < channels.Length)
                {
                    channels[channelCount++] = channel;
                }
                else
                {
                    return false;
                }
            }
        }

        long deviceTicks = _deviceClock();
        long sessionTicks = _clockMapping.ToSessionTicks(deviceTicks, _sessionTimebase);
        Diagnostics.Record(sessionTicks);
        long ordinal = Interlocked.Increment(ref _sourceOrdinal);
        var frame = new MotionCaptureFrame(
            _actorId,
            _streamId,
            sessionTicks,
            _streamOrder,
            ordinal,
            _rootPosition,
            _rootRotation,
            bones[..boneCount],
            channels[..channelCount]);
        if (!Buffer.TryWrite(frame))
        {
            Interlocked.Increment(ref _rejectedFrames);
        }

        return true;
    }

    private static int FindBone(ReadOnlySpan<CaptureBonePose> bones, string name)
    {
        for (int i = 0; i < bones.Length; i++)
        {
            if (StringComparer.Ordinal.Equals(bones[i].Name, name))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindChannel(ReadOnlySpan<CaptureScalarChannel> channels, string name)
    {
        for (int i = 0; i < channels.Length; i++)
        {
            if (StringComparer.Ordinal.Equals(channels[i].Name, name))
            {
                return i;
            }
        }

        return -1;
    }
}
