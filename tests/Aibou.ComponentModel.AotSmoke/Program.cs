using Aibou.ComponentModel;
using Aibou.ComponentModel.Generated;
using Aibou.Core.Time;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Cinematics.Movie;
using Aibou.Cinematics.Animation;
using Aibou.Animation.Curves;
using Aibou.Compositing;
using Aibou.Media;
using Aibou.Plugin.FFmpeg;
using Aibou.Networking;
using Aibou.World.Networking;

namespace Aibou.ComponentModel.AotSmoke;

[Component(Name = "AotCodecProbe", Version = 1, GenerateCodec = true, GenerateEditorBindings = true)]
public struct AotCodecProbe
{
    public int Value;
    public string Label { get; set; }
}

[Component(Name = "AotNetworkProbe", Version = 1, GenerateNetworkCodec = true)]
public struct AotNetworkProbe
{
    public int Score;
    public bool Alive;
}

public static class Program
{
    public static int Main()
    {
        int fired = 0;
        var symbol = new VectorSymbol("probe", 1, 1, 24, 2).OnFrame(1, _ => fired++);
        new VectorMovie([symbol]).DispatchScripts("probe", 0, 1f / 24);
        var traced = VectorRasterTrace.TraceBoundaries([1, 1, 1, 1, 0, 1, 1, 1, 1], 3, 3);
        var mouth = new VectorCel { Id = "closed", Viseme = "M", Path = VectorSvgImporter.FormatPath(traced) };
        var cartoon = new VectorDocument
        {
            Symbols = [new() { Id = "face", Layers = [new() { Id = "mouth", Cels = [mouth] }] }],
            Shots = [new() { Id = "intro", Symbol = "face", Frames = 2 }]
        };
        var decodedCartoon = VectorDocument.Deserialize(cartoon.Serialize());
        if (decodedCartoon.Symbols[0].Layers[0].Cels[0].Viseme != "M")
        {
            return 11;
        }
        var cartoonPlayer = new VectorDocumentPlayer(decodedCartoon);
        var isolated = VectorPreviewRenderer.RenderFrameRgba8(3, 3, 0,
            (canvas, frame) => cartoonPlayer.DrawLayer(canvas, "intro", frame, "face/mouth"));
        var stroke = VectorInkOutline.Create(DrawingPath.CreatePolyline([new(0, 1), new(3, 1)]), 2);
        var motion = new VectorInbetweenBuilder("ink", 3, 3, 24, 3)
            .AddContour("stroke", stroke, stroke.Transform(System.Numerics.Matrix3x2.CreateTranslation(0, 1)),
                DrawingBrush.Solid(DrawingColor.Black))
            .AddLandmark("stroke", "end", .5f, .5f).Bake();
        var inkMovie = new VectorMovie([motion]);
        var selected = VectorAgentInspection.RenderChangedFrames(3, 3, [0, 1, 2], new HashSet<int> { 2 },
            (canvas, frame) => inkMovie.Draw("ink", canvas, frame / 24f));
        if (VectorAgentInspection.MeasureSilhouette(isolated).ForegroundPixels != 8 ||
            selected.Count != 1 || selected[0].Frame != 2 || selected[0].Image.Pixels.Span[3] != 0 ||
            selected[0].Image.Pixels.Span[19] != 255)
        {
            return 13;
        }
        using var preview = new MemoryStream();
        VectorPreviewRenderer.WriteContactSheetPng(preview, [0, 1],
            (canvas, frame) => cartoonPlayer.Draw(canvas, "intro", frame));
        if (preview.Length == 0)
        {
            return 12;
        }
        if (Environment.GetEnvironmentVariable("AIBOU_CARTOON_SMOKE_OUTPUT") is { Length: > 0 } output)
        {
            Aibou.Cinematics.Vector.Movie.VectorMovieExport.Render(decodedCartoon, output, output, cartoonPlayer.Draw);
        }
        if (fired != 1 || new CapturePlaybackProbe().Sample(60) != .5f)
        {
            return 10;
        }

        FrameRate rate = new(30000, 1001);
        FloatCurve curve = new();
        curve.AddKey(0, 0);
        curve.AddKey(1, 1);
        var sequence = new SequenceDefinition(new FrameRate(24), 24).AddFloatClip("gain", 0, 24, curve);
        var decodedSequence = SequenceJsonSerializer.Deserialize(SequenceJsonSerializer.Serialize(sequence));
        float gain = 0;
        decodedSequence.Prepare().CreatePlayer(new SequenceFloatBinding("gain", () => gain, value => gain = value)).Seek(12);
        if (gain != .5f)
        {
            return 11;
        }

        var sample = new MovieSampleContext(-1, rate, 0, 1, 0, 1, 0, 0,
            -1001.0 / 60000, IsCut: false, IsWarmup: true, ResetHistory: true);
        var timestamp = new MediaTimestamp(sample.FrameIndex, 1, sample.FrameRate);
        var video = new MediaFormat(MediaStreamKind.Video, "rawvideo", "rawvideo", rate, 1, 1);
        var codecs = new FfmpegCapabilities(["rawvideo"], [], ["rawvideo"], [], [], []);
        LinearRgba[] source = [new(1, 0, 0, 1)];
        Span<LinearRgba> result = stackalloc LinearRgba[1];
        LinearCompositor.Compose([new CompositingLayer(1, 1, source, System.Numerics.Matrix3x2.Identity, 0.5f)], result, 1, 1);
        if (timestamp.ConvertPresentationFloor(new FrameRate(48000)) != -1602 ||
            !codecs.CanEncode(video) || result[0] != new LinearRgba(0.5f, 0, 0, 0.5f))
        {
            return 9;
        }

        if (!GeneratedComponentMetadataRegistry.TryGet<AotCodecProbe>(out var descriptor) ||
            descriptor?.Codec is not { } codec)
        {
            return 1;
        }

        AotCodecProbe value = descriptor.Factory();
        value.Value = 42;
        value.Label = "generated";
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            codec.Write(writer, in value);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        AotCodecProbe decoded = codec.Read(reader);
        if (decoded.Value != 42 || decoded.Label != "generated")
        {
            return 2;
        }

        if (!GeneratedComponentMetadataRegistry.TryGetNetworkSerializer<AotNetworkProbe>(out var serializer) ||
            serializer is null)
        {
            return 3;
        }

        var registry = new NetComponentRegistry();
        registry.Register(serializer);
        if (registry.Count != 1 || registry.ProtocolHash == 2166136261u)
        {
            return 4;
        }

        AotNetworkProbe baseline = default;
        var current = new AotNetworkProbe { Score = 0x01020304, Alive = true };
        ulong mask = serializer.ComputeChangeMask(in current, in baseline);
        if (mask != 3UL)
        {
            return 5;
        }

        Span<byte> packet = stackalloc byte[16];
        var warmWriter = new NetBitWriter(packet);
        serializer.WriteDelta(ref warmWriter, in current, in baseline, mask);
        int byteLength = warmWriter.Flush();
        var warmReader = new NetBitReader(packet[..byteLength]);
        if (!serializer.TryReadDelta(ref warmReader, in baseline, out AotNetworkProbe warmDecoded) ||
            warmDecoded.Score != current.Score || warmDecoded.Alive != current.Alive)
        {
            return 6;
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            var writer = new NetBitWriter(packet);
            serializer.WriteDelta(ref writer, in current, in baseline, mask);
            int written = writer.Flush();
            var networkReader = new NetBitReader(packet[..written]);
            if (!serializer.TryReadDelta(ref networkReader, in baseline, out AotNetworkProbe roundTrip) ||
                roundTrip.Score != current.Score || roundTrip.Alive != current.Alive)
            {
                return 7;
            }
        }

        return GC.GetAllocatedBytesForCurrentThread() == allocatedBefore ? 0 : 8;
    }
}
