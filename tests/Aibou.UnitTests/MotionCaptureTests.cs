using System.Numerics;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class MotionCaptureTests
{
    [Fact]
    public void ClockMappingUsesAbsoluteBoundariesAndFloorForNegativePreroll()
    {
        var mapping = new CaptureClockMapping("vmc", 1_200, new FrameRate(120), 100);
        FrameRate session = new(30);
        Assert.Equal(99, mapping.ToSessionTicks(1_199, session));
        Assert.Equal(100, mapping.ToSessionTicks(1_202, session));
        Assert.Equal(101, mapping.ToSessionTicks(1_204, session));
        Assert.Throws<OverflowException>(() =>
            new CaptureClockMapping("vmc", long.MinValue, new FrameRate(1), long.MaxValue)
                .ToSessionTicks(long.MaxValue, new FrameRate(1)));
    }

    [Fact]
    public void TakeCodecPreservesActorsAudioMappingsGapsAndDeterministicFrameOrder()
    {
        MotionCaptureTake take = MotionCaptureTestFixtures.CreateTake();
        using var stream = new MemoryStream();
        MotionCaptureTakeCodec.Write(stream, take);
        Assert.True(stream.CanWrite);
        stream.Position = 0;
        MotionCaptureTake restored = MotionCaptureTakeCodec.Read(stream);

        Assert.True(stream.CanRead);
        Assert.Equal(2, restored.ActorIds.Length);
        Assert.Equal(1, restored.ClockMappings.Length);
        Assert.Equal(2, restored.AudioTracks[0].SampleFrameCount);
        Assert.Equal(1, restored.Gaps.Length);
        Assert.Equal(new long[] { 0, 5, 10, 10 }, restored.Frames.ToArray().Select(static frame => frame.TimestampTicks));
        Assert.Equal(new long[] { 1, 2 }, restored.Frames.Slice(2, 2).ToArray().Select(static frame => frame.SourceOrdinal));
        Assert.Equal(new float[] { 0.1f, 0.2f, 0.3f, 0.4f }, restored.AudioTracks[0].InterleavedSamples.ToArray());
        Assert.Equal(0f, restored.Frames[0].Channels[0].Value);
        Assert.Equal(1f, restored.Frames[2].Channels[0].Value);
    }

    [Fact]
    public void OscDecoderReadsVmcMessagesInsideBundleAndRejectsTruncationAtomically()
    {
        byte[] root = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Root/Pos", "Seed-san", Quaternion.Identity, extendedRoot: true);
        byte[] bone = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Bone/Pos", "Hips", Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f));
        byte[] blend = MotionCaptureTestFixtures.CreateVmcBlendMessage("Joy", 0.75f);
        byte[] bundle = MotionCaptureTestFixtures.CreateBundle(root, bone, blend);
        VmcPoseSample[] decoded = new VmcPoseSample[3];

        Assert.True(OscVmcDecoder.TryDecode(bundle, decoded, out int count));
        Assert.Equal(3, count);
        Assert.Equal(VmcPoseKind.Root, decoded[0].Kind);
        Assert.True(decoded[0].GetNameBytes(bundle).SequenceEqual("Seed-san"u8));
        Assert.Equal(VmcPoseKind.Bone, decoded[1].Kind);
        Assert.Equal(new Vector3(1f, 2f, 3f), decoded[0].Position);
        Assert.Equal(new Vector3(1f), decoded[0].Scale);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), decoded[0].Offset);
        Assert.Equal(VmcPoseKind.Blend, decoded[2].Kind);
        Assert.True(decoded[2].GetNameBytes(bundle).SequenceEqual("Joy"u8));
        Assert.Equal(0.75f, decoded[2].Value);

        Assert.False(OscVmcDecoder.TryDecode(bundle, decoded.AsSpan(0, 2), out count));
        Assert.Equal(0, count);
        Assert.False(OscVmcDecoder.TryDecode(bundle.AsSpan(0, bundle.Length - 1), decoded, out count));
        Assert.Equal(0, count);

        byte[] legacyRoot = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Root/Pos", "Seed-san", Quaternion.Identity);
        Assert.True(OscVmcDecoder.TryDecode(legacyRoot, decoded, out count));
        Assert.Equal(1, count);
        Assert.Equal(Vector3.One, decoded[0].Scale);
        Assert.Equal(Vector3.Zero, decoded[0].Offset);
    }

    [Fact]
    public void BoundedBufferMakesOverflowAndSeekFlushExplicit()
    {
        MotionCaptureFrame[] frames = MotionCaptureTestFixtures.CreateTake().Frames.ToArray();
        var live = new BoundedMotionCaptureBuffer(1, CaptureOverflowPolicy.DropOldest);
        Assert.True(live.TryWrite(frames[0]));
        Assert.True(live.TryWrite(frames[1]));
        Assert.Equal(1, live.DroppedCount);
        Assert.True(live.TryRead(out MotionCaptureFrame? frame));
        Assert.Same(frames[1], frame);
        Assert.False(live.TryRead(out _));

        var offline = new BoundedMotionCaptureBuffer(1, CaptureOverflowPolicy.RejectNewest);
        Assert.True(offline.TryWrite(frames[0]));
        Assert.False(offline.TryWrite(frames[1]));
        long generation = offline.Generation;
        offline.Flush();
        Assert.Equal(generation + 1, offline.Generation);
        Assert.Equal(0, offline.Count);
    }

    [Fact]
    public void TimingDiagnosticsMeasuresJitterAndCountsReorderedAndDuplicateTicks()
    {
        var diagnostics = new CaptureTimingDiagnostics(new FrameRate(100), new FrameRate(10));
        diagnostics.Record(0);
        diagnostics.Record(11);
        diagnostics.Record(30);
        diagnostics.Record(25);
        diagnostics.Record(30);

        Assert.Equal(5, diagnostics.SampleCount);
        Assert.Equal(1, diagnostics.ReorderedSampleCount);
        Assert.Equal(1, diagnostics.DuplicateTimestampCount);
        Assert.Equal(2, diagnostics.JitterSampleCount);
        Assert.Equal(5d, diagnostics.MeanAbsoluteJitterTicks);
        Assert.Equal(9d, diagnostics.MaximumAbsoluteJitterTicks);
        Assert.Equal(30, diagnostics.LatestTimestampTicks);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task UdpReceiverCapturesLoopbackVmcIntoBoundedStorage()
    {
        byte[] root = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Root/Pos", "Seed-san", Quaternion.Identity);
        byte[] bone = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Bone/Pos", "Hips", Quaternion.Identity);
        byte[] firstPacket = MotionCaptureTestFixtures.CreateBundle(
            root,
            bone,
            MotionCaptureTestFixtures.CreateVmcBlendMessage("Joy", 0.75f));
        byte[] malformedRoot = (byte[])root.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(
            malformedRoot.AsSpan(malformedRoot.Length - 28, 4),
            BitConverter.SingleToInt32Bits(9f));
        byte[] malformedBone = (byte[])bone.Clone();
        int labelOffset = malformedBone.AsSpan().IndexOf("Hips"u8);
        Assert.True(labelOffset >= 0);
        malformedBone[labelOffset] = 0xff;
        byte[] malformedPacket = MotionCaptureTestFixtures.CreateBundle(malformedRoot, malformedBone);
        byte[] boneOnlyPacket = MotionCaptureTestFixtures.CreateVmcMessage(
            "/VMC/Ext/Bone/Pos", "Head", Quaternion.Identity);
        var receiver = new UdpMotionCaptureReceiver(
            new IPEndPoint(IPAddress.Loopback, 0),
            "Seed-san",
            "vmc-loopback",
            0,
            new CaptureClockMapping("vmc-loopback", 100, new FrameRate(1000), 0),
            new FrameRate(1000),
            4,
            new FrameRate(100),
            deviceClock: static () => 110);
        using var cancellation = new CancellationTokenSource();
        Task run = receiver.RunAsync(cancellation.Token);
        IPEndPoint endpoint = Assert.IsType<IPEndPoint>(receiver.BoundEndPoint);

        try
        {
            using (var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                await sender.SendToAsync(firstPacket.AsMemory(), SocketFlags.None, endpoint);
                await sender.SendToAsync(malformedPacket.AsMemory(), SocketFlags.None, endpoint);
                await sender.SendToAsync(boneOnlyPacket.AsMemory(), SocketFlags.None, endpoint);
                await sender.SendToAsync(boneOnlyPacket.AsMemory(), SocketFlags.None, endpoint);
            }

            Stopwatch timeout = Stopwatch.StartNew();
            while (receiver.ReceivedDatagramCount < 4 && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(1);
            }

            MotionCapturePacketInfo borrowedInfo = default;
            bool borrowedHips = false;
            bool borrowedJoy = false;
            BorrowedMotionCapturePacketHandler handler = (info, names, samples) =>
            {
                borrowedInfo = info;
                foreach (VmcPoseSample sample in samples)
                {
                    ReadOnlySpan<byte> name = names.Slice(sample.NameOffset, sample.NameByteLength);
                    borrowedHips |= sample.Kind == VmcPoseKind.Bone && name.SequenceEqual("Hips"u8);
                    borrowedJoy |= sample.Kind == VmcPoseKind.Blend && name.SequenceEqual("Joy"u8);
                }
            };
            Assert.True(receiver.Buffer.TryReadBorrowed(handler));
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool borrowedRead = receiver.Buffer.TryReadBorrowed(handler);
            long borrowedAllocations = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(borrowedRead);
            Assert.Equal(0, borrowedAllocations);
            Assert.Equal("Seed-san", borrowedInfo.ActorId);
            Assert.Equal(10, borrowedInfo.TimestampTicks);
            Assert.Equal(new Vector3(1f, 2f, 3f), borrowedInfo.RootPosition);
            Assert.True(borrowedHips);
            Assert.True(borrowedJoy);

            Assert.True(receiver.Buffer.TryRead(out MotionCaptureFrame? frame));
            Assert.NotNull(frame);
            Assert.Equal(new Vector3(1f, 2f, 3f), frame!.RootPosition);
            Assert.Equal("Head", frame.Bones[0].Name);
            Assert.Equal(4, receiver.ReceivedDatagramCount);
            Assert.Equal(1, receiver.MalformedDatagramCount);
            Assert.Equal(3, receiver.Diagnostics.SampleCount);
        }
        finally
        {
            cancellation.Cancel();
            await receiver.DisposeAsync();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task BorrowedCaptureCallbackCanReenterBufferAndDoesNotBlockReceiverDisposal()
    {
        byte[] packet = MotionCaptureTestFixtures.CreateVmcBlendMessage("Joy", 0.5f);
        var receiver = new UdpMotionCaptureReceiver(
            new IPEndPoint(IPAddress.Loopback, 0),
            "Seed-san",
            "vmc-reentrant",
            0,
            new CaptureClockMapping("vmc-reentrant", 0, new FrameRate(1000), 0),
            new FrameRate(1000),
            1,
            new FrameRate(100),
            deviceClock: static () => 10);
        using var cancellation = new CancellationTokenSource();
        using var callbackEntered = new ManualResetEventSlim();
        using var releaseCallback = new ManualResetEventSlim();
        Task run = receiver.RunAsync(cancellation.Token);
        IPEndPoint endpoint = Assert.IsType<IPEndPoint>(receiver.BoundEndPoint);
        using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        CaptureBonePose[] bones = [];
        var replacementFrame = new MotionCaptureFrame(
            "Seed-san", "replacement", 0, 0, 0, Vector3.Zero, Quaternion.Identity, bones);
        bool reentrantReadEmpty = false;
        bool reentrantWriteSucceeded = false;
        Task<bool>? borrowedRead = null;

        try
        {
            await sender.SendToAsync(packet.AsMemory(), SocketFlags.None, endpoint);
            Stopwatch timeout = Stopwatch.StartNew();
            while (receiver.Diagnostics.SampleCount < 1 && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(1);
            }

            BorrowedMotionCapturePacketHandler handler = (_, _, _) =>
            {
                callbackEntered.Set();
                if (!releaseCallback.Wait(TimeSpan.FromSeconds(5)))
                {
                    return;
                }

                receiver.Buffer.Flush();
                reentrantReadEmpty = !receiver.Buffer.TryRead(out _);
                reentrantWriteSucceeded = receiver.Buffer.TryWrite(replacementFrame);
            };
            borrowedRead = Task.Run(() => receiver.Buffer.TryReadBorrowed(handler));
            Assert.True(callbackEntered.Wait(TimeSpan.FromSeconds(5)));

            await sender.SendToAsync(packet.AsMemory(), SocketFlags.None, endpoint);
            timeout.Restart();
            while (receiver.Diagnostics.SampleCount < 2 && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(1);
            }

            Assert.Equal(2, receiver.Diagnostics.SampleCount);
            await receiver.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            releaseCallback.Set();
            Assert.True(await borrowedRead.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(reentrantReadEmpty);
            Assert.True(reentrantWriteSucceeded);
            Assert.Equal(1, receiver.Buffer.Count);
        }
        finally
        {
            releaseCallback.Set();
            cancellation.Cancel();
            await receiver.DisposeAsync();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            if (borrowedRead is not null)
            {
                await borrowedRead.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    [Fact]
    public void PreparedReplayInterpolatesPoseMarkersAndAudioWithoutSteadyStateAllocation()
    {
        MotionCaptureTake take = MotionCaptureTestFixtures.CreateTake();
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Hips", ParentIndex = -1, RestLocalTransform = new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One) }
            ]
        };
        var replay = new MotionCaptureReplay(take, "Seed-san", skeleton);
        var pose = new SkeletonPose(skeleton);
        CaptureMarker[] markerBuffer = new CaptureMarker[2];
        float[] audioBuffer = new float[4];

        replay.Evaluate(5, pose);
        Assert.Equal(1f, replay.RootPosition.X, precision: 4);
        Assert.Equal(2f, pose.LocalPositions[0].X, precision: 4);
        Assert.Equal(1, replay.CopyCrossedMarkers(0, 5, markerBuffer, out bool truncated));
        Assert.False(truncated);
        Assert.Equal("line", markerBuffer[0].Name);
        CaptureScalarChannel[] channels = new CaptureScalarChannel[1];
        Assert.Equal(1, replay.CopyChannelsAt(5, channels, out bool channelsTruncated));
        Assert.False(channelsTruncated);
        Assert.Equal("Joy", channels[0].Name);
        Assert.Equal(0.5f, channels[0].Value);
        Assert.True(replay.CopyAudio(0, 0, audioBuffer, out int copied));
        Assert.Equal(4, copied);
        Assert.Equal(0.4f, audioBuffer[3]);
        float[] partialAudioBuffer = new float[3];
        Assert.True(replay.CopyAudio(0, 0, partialAudioBuffer, out copied));
        Assert.Equal(2, copied);
        Assert.Equal(0, replay.CopyCrossedMarkers(5, 1, markerBuffer, out _));

        long tick = 0;
        AllocationGate.AssertZeroAllocation(() =>
        {
            replay.Evaluate(tick++ % 11, pose);
            replay.CopyChannelsAt(5, channels, out _);
            replay.CopyCrossedMarkers(0, 10, markerBuffer, out _);
            replay.CopyAudio(0, 0, audioBuffer, out _);
        });
    }

    [Fact]
    public void HumanoidAndArkitMappingRetargetsPreparedReplayNames()
    {
        CaptureBonePose[] bones =
        [
            CaptureBonePose.Create("mixamorig:LeftArm", new Vector3(3f, 0f, 0f), Quaternion.Identity, Vector3.One)
        ];
        CaptureScalarChannel[] channels = [CaptureScalarChannel.Create("jawOpen", 0.6f)];
        MotionCaptureFrame[] frames =
        [
            new MotionCaptureFrame("Seed-san", "vmc", 0, 0, 0, Vector3.Zero, Quaternion.Identity, bones, channels)
        ];
        var take = new MotionCaptureTake(
            new FrameRate(30), ["Seed-san"], [], [], frames, [], [], []);
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "LeftUpperArm", ParentIndex = -1, RestLocalTransform = new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One) }
            ]
        };
        var replay = new MotionCaptureReplay(
            take,
            "Seed-san",
            skeleton,
            MotionCaptureNameMap.HumanoidWithArkit);
        var pose = new SkeletonPose(skeleton);
        replay.Evaluate(0, pose);
        CaptureScalarChannel[] sampledChannels = new CaptureScalarChannel[1];

        Assert.Equal(3f, pose.LocalPositions[0].X);
        Assert.Equal(1, replay.CopyChannelsAt(0, sampledChannels, out _));
        Assert.Equal("ARKit.JawOpen", sampledChannels[0].Name);
        Assert.Equal(0.6f, sampledChannels[0].Value);
    }

    [Fact]
    public void HumanoidTargetLookupUsesCanonicalHumanoidTagInsteadOfJointName()
    {
        CaptureBonePose[] bones =
        [
            CaptureBonePose.Create("Head", new Vector3(1f, 2f, 3f), Quaternion.Identity, Vector3.One)
        ];
        MotionCaptureFrame[] frames =
        [
            new MotionCaptureFrame("Seed-san", "vmc", 0, 0, 0, Vector3.Zero, Quaternion.Identity, bones)
        ];
        var take = new MotionCaptureTake(
            new FrameRate(30), ["Seed-san"], [], [], frames, [], [], []);
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint
                {
                    Name = "avatar_head_joint_03",
                    HumanoidBoneName = "head",
                    ParentIndex = -1,
                    RestLocalTransform = new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One)
                }
            ]
        };
        var replay = new MotionCaptureReplay(
            take,
            "Seed-san",
            skeleton,
            MotionCaptureNameMap.HumanoidWithArkit);
        var pose = new SkeletonPose(skeleton);

        replay.Evaluate(0, pose);

        Assert.Equal(new Vector3(1f, 2f, 3f), pose.LocalPositions[0]);
    }

    [Fact]
    public void ActorAudioReplayUsesDifferenceBetweenAbsoluteSampleBoundaries()
    {
        var audio = new CaptureAudioTrack("Seed-san", "dialogue", 2, new FrameRate(10), 1, [0.1f, 0.2f]);
        var take = new MotionCaptureTake(
            new FrameRate(24),
            ["Seed-san"],
            [],
            [],
            [],
            [audio],
            [],
            []);
        var replay = new MotionCaptureAudioReplay(take, "Seed-san");
        float[] destination = new float[1];

        Assert.True(replay.CopyAt(0, 3, destination, out int copied));

        Assert.Equal(1, copied);
        Assert.Equal(0.2f, destination[0]);
    }

    [Fact]
    public void ActorAudioReplayChecksLongSampleIndexBeforeNarrowing()
    {
        var audio = new CaptureAudioTrack("Seed-san", "dialogue", 0, new FrameRate(1_000_000_000), 1, [0.1f]);
        var take = new MotionCaptureTake(
            new FrameRate(1),
            ["Seed-san"],
            [],
            [],
            [],
            [audio],
            [],
            []);
        var replay = new MotionCaptureAudioReplay(take, "Seed-san");
        float[] destination = new float[1];

        Assert.True(replay.CopyAt(0, 3, destination, out int copied));

        Assert.Equal(0, copied);
    }

    [Fact]
    public void PortableTakeRoundTripsCameraAndDeviceChannels()
    {
        CaptureScalarChannel[] recordedChannels =
        [
            CaptureScalarChannel.Create("camera.position.x", 1.25f),
            CaptureScalarChannel.Create("camera.fov", 55f),
            CaptureScalarChannel.Create("device.headset.battery", 0.8f)
        ];
        MotionCaptureFrame[] frames =
        [
            new MotionCaptureFrame("Seed-san", "devices", 0, 0, 0, Vector3.Zero, Quaternion.Identity, [], recordedChannels)
        ];
        var take = new MotionCaptureTake(
            new FrameRate(30), ["Seed-san"], [], [], frames, [], [], []);
        using var stream = new MemoryStream();
        MotionCaptureTakeCodec.Write(stream, take);
        stream.Position = 0;
        MotionCaptureTake restored = MotionCaptureTakeCodec.Read(stream);

        Assert.Equal(
            new[]
            {
                CaptureScalarChannel.Create("camera.fov", 55f),
                CaptureScalarChannel.Create("camera.position.x", 1.25f),
                CaptureScalarChannel.Create("device.headset.battery", 0.8f)
            },
            restored.Frames[0].Channels.ToArray());
    }

    [Fact]
    public void OscVmcDecodeUsesCallerStorageWithoutAllocating()
    {
        byte[] packet = MotionCaptureTestFixtures.CreateVmcBlendMessage("Joy", 0.75f);
        VmcPoseSample[] samples = new VmcPoseSample[1];
        AllocationGate.AssertZeroAllocation(
            () => OscVmcDecoder.TryDecode(packet, samples, out _),
            warmupFrames: 5,
            measuredFrames: 50);
    }
}
