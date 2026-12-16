using System.Numerics;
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
