using System.Numerics;
using Aibou.Animation.MotionCapture;
using Aibou.Core.Time;

namespace Aibou.UnitTests;

internal static class MotionCaptureTestFixtures
{
    public static MotionCaptureTake CreateTake()
    {
        CaptureBonePose[] firstBones =
        [
            CaptureBonePose.Create("Hips", Vector3.Zero, Quaternion.Identity, Vector3.One)
        ];
        CaptureBonePose[] secondBones =
        [
            CaptureBonePose.Create("Hips", new Vector3(4f, 0f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f), Vector3.One)
        ];
        CaptureScalarChannel[] startChannels = [CaptureScalarChannel.Create("Joy", 0f)];
        CaptureScalarChannel[] endChannels = [CaptureScalarChannel.Create("Joy", 1f)];
        MotionCaptureFrame[] frames =
        [
            new MotionCaptureFrame("Seed-san", "vmc-a", 10, 0, 2, new Vector3(2f, 0f, 0f), Quaternion.Identity, secondBones, endChannels),
            new MotionCaptureFrame("Seed-san-partner-stream", "vmc-b", 5, 1, 0, new Vector3(8f, 0f, 0f), Quaternion.Identity, firstBones),
            new MotionCaptureFrame("Seed-san", "vmc-a", 0, 0, 0, Vector3.Zero, Quaternion.Identity, firstBones, startChannels),
            new MotionCaptureFrame("Seed-san", "vmc-a", 10, 0, 1, new Vector3(2f, 0f, 0f), Quaternion.Identity, secondBones, endChannels)
        ];
        float[] audioSamples = [0.1f, 0.2f, 0.3f, 0.4f];
        var audio = new CaptureAudioTrack("Seed-san", "dialogue", 0, new FrameRate(48000), 2, audioSamples);
        return new MotionCaptureTake(
            new FrameRate(30),
            ["Seed-san", "Seed-san-partner-stream"],
            [new CaptureClockMapping("vmc-a", 100, new FrameRate(120), 0)],
            [new CaptureActorCalibration("Seed-san", Vector3.Zero, Quaternion.Identity, 1f)],
            frames,
            [audio],
            [CaptureMarker.Create(5, "line", "start"), CaptureMarker.Create(10, "line", "end")],
            [CaptureGap.Create("vmc-a", 11, 12)]);
    }

    public static byte[] CreateVmcMessage(
        string address,
        string name,
        Quaternion rotation,
        bool extendedRoot = false)
    {
        using var stream = new MemoryStream();
        WriteOscString(stream, address);
        WriteOscString(stream, extendedRoot ? ",sfffffffffffff" : ",sfffffff");
        WriteOscString(stream, name);
        WriteOscFloat(stream, 1f);
        WriteOscFloat(stream, 2f);
        WriteOscFloat(stream, 3f);
        WriteOscFloat(stream, rotation.X);
        WriteOscFloat(stream, rotation.Y);
        WriteOscFloat(stream, rotation.Z);
        WriteOscFloat(stream, rotation.W);
        if (extendedRoot)
        {
            WriteOscFloat(stream, 1f);
            WriteOscFloat(stream, 1f);
            WriteOscFloat(stream, 1f);
            WriteOscFloat(stream, 0.1f);
            WriteOscFloat(stream, 0.2f);
            WriteOscFloat(stream, 0.3f);
        }

        return stream.ToArray();
    }

    public static byte[] CreateBundle(params byte[][] messages)
    {
        using var stream = new MemoryStream();
        stream.Write("#bundle\0"u8);
        stream.Write(new byte[8]);
        Span<byte> length = stackalloc byte[4];
        foreach (byte[] message in messages)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, message.Length);
            stream.Write(length);
            stream.Write(message);
        }

        return stream.ToArray();
    }

    public static byte[] CreateVmcBlendMessage(string channel, float value)
    {
        using var stream = new MemoryStream();
        WriteOscString(stream, "/VMC/Ext/Blend/Val");
        WriteOscString(stream, ",sf");
        WriteOscString(stream, channel);
        WriteOscFloat(stream, value);
        return stream.ToArray();
    }

    private static void WriteOscString(Stream stream, string value)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(value);
        stream.Write(utf8);
        stream.WriteByte(0);
        int padding = (4 - ((utf8.Length + 1) & 3)) & 3;
        for (int i = 0; i < padding; i++)
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteOscFloat(Stream stream, float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes, BitConverter.SingleToInt32Bits(value));
        stream.Write(bytes);
    }
}
