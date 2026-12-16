using System.Numerics;
using System.Text;
using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Reads and writes the portable, versioned Aibou capture-take binary format.</summary>
public static class MotionCaptureTakeCodec
{
    private const uint Magic = 0x54434241;
    private const ushort Version = 1;
    private const int MaximumStringBytes = 4096;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>Writes a take to a caller-owned stream without closing it.</summary>
    public static void Write(Stream destination, MotionCaptureTake take)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(take);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("Destination stream must be writable.", nameof(destination));
        }

        using var writer = new BinaryWriter(destination, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        WriteRate(writer, take.Timebase);

        writer.Write(take.ActorIds.Length);
        foreach (string actor in take.ActorIds)
        {
            WriteString(writer, actor);
        }

        writer.Write(take.ClockMappings.Length);
        foreach (CaptureClockMapping mapping in take.ClockMappings)
        {
            WriteString(writer, mapping.StreamId);
            writer.Write(mapping.DeviceOriginTicks);
            WriteRate(writer, mapping.DeviceRate);
            writer.Write(mapping.SessionOriginTicks);
        }

        writer.Write(take.Calibrations.Length);
        foreach (CaptureActorCalibration calibration in take.Calibrations)
        {
            WriteString(writer, calibration.ActorId);
            WriteVector(writer, calibration.PositionOffset);
            WriteQuaternion(writer, calibration.RotationOffset);
            writer.Write(calibration.UnitScale);
        }

        writer.Write(take.Frames.Length);
        foreach (MotionCaptureFrame frame in take.Frames)
        {
            WriteString(writer, frame.ActorId);
            WriteString(writer, frame.StreamId);
            writer.Write(frame.TimestampTicks);
            writer.Write(frame.StreamOrder);
            writer.Write(frame.SourceOrdinal);
            WriteVector(writer, frame.RootPosition);
            WriteQuaternion(writer, frame.RootRotation);
            writer.Write(frame.Bones.Length);
            foreach (CaptureBonePose bone in frame.Bones)
            {
                WriteString(writer, bone.Name);
                WriteVector(writer, bone.Position);
                WriteQuaternion(writer, bone.Rotation);
                WriteVector(writer, bone.Scale);
            }

            writer.Write(frame.Channels.Length);
            foreach (CaptureScalarChannel channel in frame.Channels)
            {
                WriteString(writer, channel.Name);
                writer.Write(channel.Value);
            }
        }

        writer.Write(take.AudioTracks.Length);
        foreach (CaptureAudioTrack track in take.AudioTracks)
        {
            WriteString(writer, track.ActorId);
            WriteString(writer, track.StreamId);
            writer.Write(track.StartTicks);
            WriteRate(writer, track.SampleRate);
            writer.Write(track.ChannelCount);
            writer.Write(track.InterleavedSamples.Length);
            foreach (float sample in track.InterleavedSamples)
            {
                writer.Write(sample);
            }
        }

        writer.Write(take.Markers.Length);
        foreach (CaptureMarker marker in take.Markers)
        {
            writer.Write(marker.TimestampTicks);
            WriteString(writer, marker.Name);
            WriteString(writer, marker.Value);
        }

        writer.Write(take.Gaps.Length);
        foreach (CaptureGap gap in take.Gaps)
        {
            WriteString(writer, gap.StreamId);
            writer.Write(gap.StartTicks);
            writer.Write(gap.EndTicks);
        }
    }

    /// <summary>Reads one bounded version-1 take from a caller-owned stream.</summary>
    public static MotionCaptureTake Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
        {
            throw new ArgumentException("Source stream must be readable.", nameof(source));
        }

        using var reader = new BinaryReader(source, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Not an Aibou motion-capture take.");
        }

        ushort version = reader.ReadUInt16();
        if (version != Version)
        {
            throw new InvalidDataException($"Unsupported motion-capture take version {version}.");
        }

        FrameRate timebase = ReadRate(reader);

        int actorCount = ReadCount(reader, MotionCaptureTake.MaximumActors);
        string[] actors = new string[actorCount];
        for (int i = 0; i < actorCount; i++)
        {
            actors[i] = ReadString(reader);
        }

        int mappingCount = ReadCount(reader, MotionCaptureTake.MaximumMetadataEntries);
        var mappings = new CaptureClockMapping[mappingCount];
        for (int i = 0; i < mappingCount; i++)
        {
            mappings[i] = new CaptureClockMapping(ReadString(reader), reader.ReadInt64(), ReadRate(reader), reader.ReadInt64());
        }

        int calibrationCount = ReadCount(reader, MotionCaptureTake.MaximumMetadataEntries);
        var calibrations = new CaptureActorCalibration[calibrationCount];
        for (int i = 0; i < calibrationCount; i++)
        {
            calibrations[i] = new CaptureActorCalibration(ReadString(reader), ReadVector(reader), ReadQuaternion(reader), reader.ReadSingle());
        }

        int frameCount = ReadCount(reader, MotionCaptureTake.MaximumFrames);
        var frames = new MotionCaptureFrame[frameCount];
        long totalBonePoses = 0;
        long totalChannels = 0;
        for (int i = 0; i < frameCount; i++)
        {
            string actor = ReadString(reader);
            string stream = ReadString(reader);
            long timestamp = reader.ReadInt64();
            int streamOrder = reader.ReadInt32();
            long ordinal = reader.ReadInt64();
            Vector3 rootPosition = ReadVector(reader);
            Quaternion rootRotation = ReadQuaternion(reader);
            int boneCount = ReadCount(reader, MotionCaptureTake.MaximumBonesPerFrame);
            totalBonePoses += boneCount;
            if (totalBonePoses > MotionCaptureTake.MaximumTotalBonePoses)
            {
                throw new InvalidDataException("Take bone poses exceed configured capacity.");
            }

            var bones = new CaptureBonePose[boneCount];
            for (int bone = 0; bone < boneCount; bone++)
            {
                bones[bone] = CaptureBonePose.Create(ReadString(reader), ReadVector(reader), ReadQuaternion(reader), ReadVector(reader));
            }

            int channelCount = ReadCount(reader, MotionCaptureTake.MaximumChannelsPerFrame);
            totalChannels += channelCount;
            if (totalChannels > MotionCaptureTake.MaximumTotalChannels)
            {
                throw new InvalidDataException("Take scalar channels exceed configured capacity.");
            }

            var channels = new CaptureScalarChannel[channelCount];
            for (int channel = 0; channel < channelCount; channel++)
            {
                channels[channel] = CaptureScalarChannel.Create(ReadString(reader), reader.ReadSingle());
            }

            frames[i] = new MotionCaptureFrame(actor, stream, timestamp, streamOrder, ordinal, rootPosition, rootRotation, bones, channels);
        }

        int audioCount = ReadCount(reader, MotionCaptureTake.MaximumAudioTracks);
        var audio = new CaptureAudioTrack[audioCount];
        long totalAudioScalars = 0;
        for (int i = 0; i < audioCount; i++)
        {
            string actor = ReadString(reader);
            string stream = ReadString(reader);
            long start = reader.ReadInt64();
            FrameRate sampleRate = ReadRate(reader);
            int channels = reader.ReadInt32();
            int scalarCount = ReadCount(reader, MotionCaptureTake.MaximumAudioScalars);
            totalAudioScalars += scalarCount;
            if (totalAudioScalars > MotionCaptureTake.MaximumTotalAudioScalars)
            {
                throw new InvalidDataException("Take audio exceeds configured capacity.");
            }

            if (channels is < 1 or > 64 || scalarCount % channels != 0)
            {
                throw new InvalidDataException("Invalid audio channel or sample-frame count.");
            }

            var samples = new float[scalarCount];
            for (int sample = 0; sample < scalarCount; sample++)
            {
                samples[sample] = reader.ReadSingle();
            }

            audio[i] = new CaptureAudioTrack(actor, stream, start, sampleRate, channels, samples);
        }

        int markerCount = ReadCount(reader, MotionCaptureTake.MaximumMetadataEntries);
        var markers = new CaptureMarker[markerCount];
        for (int i = 0; i < markerCount; i++)
        {
            markers[i] = CaptureMarker.Create(reader.ReadInt64(), ReadString(reader), ReadString(reader));
        }

        int gapCount = ReadCount(reader, MotionCaptureTake.MaximumMetadataEntries);
        var gaps = new CaptureGap[gapCount];
        for (int i = 0; i < gapCount; i++)
        {
            gaps[i] = CaptureGap.Create(ReadString(reader), reader.ReadInt64(), reader.ReadInt64());
        }

        return new MotionCaptureTake(timebase, actors, mappings, calibrations, frames, audio, markers, gaps);
    }

    private static void WriteRate(BinaryWriter writer, FrameRate rate)
    {
        writer.Write(rate.Numerator);
        writer.Write(rate.Denominator);
    }

    private static FrameRate ReadRate(BinaryReader reader)
    {
        int numerator = reader.ReadInt32();
        int denominator = reader.ReadInt32();
        try
        {
            return new FrameRate(numerator, denominator);
        }
        catch (ArgumentOutOfRangeException error)
        {
            throw new InvalidDataException("Invalid time rate.", error);
        }
    }

    private static int ReadCount(BinaryReader reader, int maximum)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > maximum)
        {
            throw new InvalidDataException("Take section exceeds configured capacity.");
        }

        return count;
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = StrictUtf8.GetBytes(value);
        if (bytes.Length > MaximumStringBytes)
        {
            throw new InvalidDataException("Take string exceeds configured capacity.");
        }

        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        int byteCount = ReadCount(reader, MaximumStringBytes);
        byte[] bytes = reader.ReadBytes(byteCount);
        if (bytes.Length != byteCount)
        {
            throw new EndOfStreamException();
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("Invalid UTF-8 in take.", error);
        }
    }

    private static void WriteVector(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static Vector3 ReadVector(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void WriteQuaternion(BinaryWriter writer, Quaternion value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
        writer.Write(value.W);
    }

    private static Quaternion ReadQuaternion(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
