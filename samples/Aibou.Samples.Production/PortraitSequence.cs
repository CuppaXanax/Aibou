using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Animation.Curves;
using Aibou.Animation.MotionCapture;
using Aibou.Animation.Vector;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Animation;
using Aibou.Cinematics.Movie;
using Aibou.Compositing;
using Aibou.Core.Time;
using Aibou.Drawing;
using Aibou.Drawing.Software;

namespace Aibou.Samples.Production;

internal sealed class PortraitSequence : IMovieSampleEvaluator, IDisposable
{
    public const int Cut = 24;
    public const int Frames = 48;
    public static readonly FrameRate Rate = new(24);
    private const int TicksPerSecond = 48000;
    public static readonly FrameRate Clock = new(TicksPerSecond);
    private readonly AvatarStage _stage;
    private readonly SequencePlayer _player;
    private readonly byte[] _rgba;
    private readonly float[] _linear = new float[256];
    private readonly VectorMovie _titles;
    private readonly LinearRgba[] _avatar;
    private readonly LinearRgba[] _painting;
    private readonly List<(SoftwareDrawingTarget Target, int Top, float Depth)> _plates = [];
    private long _artTick = -1;
    private readonly LinearRgba[] _overlay;
    private readonly CompositingLayer[] _layers;
    private readonly SoftwareDrawingDevice _device = new();
    private readonly SoftwareDrawingTarget _art;
    private readonly SoftwareDrawingTarget _credits;
    private float _yaw;
    private float _blink;

    public PortraitSequence(AvatarStage stage, int width, int height, byte[] json, byte[] art)
    {
        _stage = stage;
        _rgba = new byte[checked(width * height * 4)];
        int strip = height / 4;
        _avatar = new LinearRgba[width * height];
        _overlay = new LinearRgba[width * strip];
        _painting = new LinearRgba[width * height];
        var key = ColorKey.Create(DrawingColor.SrgbToLinear(stage.Background.X),
            DrawingColor.SrgbToLinear(stage.Background.Y), DrawingColor.SrgbToLinear(stage.Background.Z), .02f);
        _layers = [
            new(width, height, _painting, Matrix3x2.Identity),
            new(width, height, _avatar, Matrix3x2.Identity, colorKey: key),
            new(width, strip, _overlay, Matrix3x2.CreateTranslation(0, height - strip))
        ];
        float size = Math.Min(width / 24f, strip / 3f);
        var glyphs = new BasicDrawingTextShaper().Shape("SWEET ROLL ACADEMY".AsSpan(),
            new DrawingTextStyle(new VectorBuiltinFontFace(), size, DrawingColor.White));
        var letters = new VectorGlyphTransformTrack[glyphs.Glyphs.Length];
        for (int i = 0; i < letters.Length; i++)
        {
            float start = i * .025f;
            letters[i] = new VectorGlyphTransformTrack(i,
                [new(start, new(new(0, size * .45f), 0, Vector2.One, 0)), new(start + .24f, VectorTransform2D.Identity)]);
        }

        var title = new VectorSymbol("title", width, strip, frameCount: Frames)
            .Add(new VectorPathElement(DrawingPath.CreateRect(new(0, 0, width, strip)),
                DrawingBrush.LinearGradient(Vector2.Zero, new(0, strip),
                    [new(0, DrawingColor.Transparent), new(.6f, new DrawingColor(.01f, .01f, .04f, .8f))]),
                VectorTransform2D.Identity))
            .Add(new VectorTextElement(glyphs, DrawingBrush.Solid(DrawingColor.White),
                new(new(width * .08f, strip * .55f), 0, Vector2.One))
            { GlyphTracks = letters });
        _titles = new VectorMovie([title]);
        for (int i = 0; i < _linear.Length; i++)
        {
            _linear[i] = DrawingColor.SrgbToLinear(i / 255f);
        }

        var sequence = SequenceJsonSerializer.Deserialize(json);
        if (sequence.Rate != new FrameRate(TicksPerSecond) || sequence.DurationTicks != Rate.ConvertFloor(Frames, sequence.Rate))
        {
            throw new InvalidDataException("Portrait requires a two-second sequence at 48,000 ticks per second.");
        }

        _player = sequence.Prepare().CreatePlayer(
            new SequenceFloatBinding("head.yaw", () => _yaw, value => _yaw = value),
            new SequenceFloatBinding("face.blink", () => _blink, value => _blink = value),
            new SequenceFloatBinding("key.intensity", () => stage.Scene.SunLight.Intensity, value => stage.Scene.SunLight.Intensity = value));
        _art = (SoftwareDrawingTarget)_device.CreateTarget(width, height);
        _credits = (SoftwareDrawingTarget)_device.CreateTarget(width, strip);
        try
        {
            PreparePainting(VectorSvgImporter.ImportCover(System.Text.Encoding.UTF8.GetString(art), width, height));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void PreparePainting(VectorSymbol painting)
    {
        // Bake consecutive paths of equal depth together at render resolution, retaining overscan for the pan.
        var paths = painting.Elements.Cast<VectorPathElement>().ToArray();
        for (int start = 0; start < paths.Length;)
        {
            float depth = paths[start].ParallaxDepth;
            int end = start;
            int top = _art.Height, bottom = 0;
            while (end < paths.Length && paths[end].ParallaxDepth == depth)
            {
                var bounds = paths[end++].Path.Bounds;
                top = Math.Min(top, (int)MathF.Floor(bounds.Y));
                bottom = Math.Max(bottom, (int)MathF.Ceiling(bounds.Y + bounds.Height));
            }
            top = Math.Max(0, top);
            bottom = Math.Min(_art.Height, bottom);
            if (bottom > top)
            {
                int overscan = (int)MathF.Ceiling(_art.Width * .025f * depth);
                var target = (SoftwareDrawingTarget)_device.CreateTarget(_art.Width + overscan, bottom - top);
                _plates.Add((target, top, depth));
                using var canvas = _device.BeginDraw(target);
                canvas.Clear(DrawingColor.Transparent);
                canvas.Translate(0, -top);
                for (int i = start; i < end; i++)
                {
                    var path = paths[i];
                    canvas.FillPath(path.Path, path.Fill, DrawingPathTessellator.TessellateFill(path.Path));
                }
            }
            start = end;
        }
    }

    public void Dispose()
    {
        foreach (var plate in _plates)
        {
            plate.Target.Dispose();
        }
        _credits.Dispose();
        _art.Dispose();
        _device.Dispose();
    }

    public static byte[] Author()
    {
        var ticks = new FrameRate(TicksPerSecond);
        long duration = Rate.ConvertFloor(Frames, ticks);
        long cut = Rate.ConvertFloor(Cut, ticks);
        var performance = new SequenceDefinition(ticks, duration)
            .AddFloatClip("head.yaw", 0, duration, Curve((0, -.3f), (1.2f, .45f), (2, .1f)))
            .AddFloatClip("face.blink", 0, duration, Curve((0, 0), (.72f, 0), (.8f, 1), (.9f, 0), (2, 0)));
        var first = CameraRig.Dolly(new(-.1f, 1.32f, 1.15f), new(0, 1.36f, .82f), Quaternion.Identity);
        var second = CameraRig.LookAt(new(.25f, 1.45f, .54f), new(0, 1.42f, 0), 42);
        var sequence = new SequenceDefinition(ticks, duration)
            .AddNested(0, performance)
            .AddCameraShot(0, cut, first)
            .AddCameraShot(cut, duration - cut, second)
            .AddFloatClip("key.intensity", 0, duration, Curve((0, 1.4f), (1, 2.8f), (2, 2.1f)));
        return SequenceJsonSerializer.Serialize(sequence);
    }

    public static AudioMixer CreateMix(MotionCaptureTake? take, string actor)
    {
        var mixer = new AudioMixer();
        float[] samples = new float[Rate.ConvertFloor(Frames, new FrameRate(TicksPerSecond))];
        int cut = (int)Rate.ConvertFloor(Cut, new FrameRate(TicksPerSecond));
        for (int i = 0; i < samples.Length; i++)
        {
            float time = (i < cut ? i : i - cut) / (float)TicksPerSecond;
            float pitch = i < cut ? 330 : 495;
            samples[i] = .2f * MathF.Exp(-5 * time) * MathF.Sin(MathF.Tau * pitch * time);
        }

        mixer.Play(samples, 1, TicksPerSecond, AudioMixPlayParams.Default);
        if (take is not null)
        {
            var audio = new MotionCaptureAudioReplay(take, actor);
            for (int i = 0; i < audio.TrackCount; i++)
            {
                var track = audio.GetTrack(i);
                if (track.SampleRate != Clock || track.ChannelCount > 2)
                {
                    throw new NotSupportedException("Portrait dialogue requires mono or stereo 48 kHz audio.");
                }

                int channels = track.ChannelCount;
                float[] aligned = new float[samples.Length * channels];
                if (audio.CopyWindow(i, 0, aligned) == 0)
                {
                    continue;
                }

                if (mixer.ActiveVoiceCount == mixer.MaxVoices)
                {
                    throw new NotSupportedException("Too many simultaneous dialogue tracks for the preview mixer.");
                }

                mixer.Play(aligned, channels, TicksPerSecond, AudioMixPlayParams.Default);
            }
        }

        return mixer;
    }

    public ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Full-frame shutter: evaluate at the center of each temporal interval.
        int subdivisions = checked(2 * context.SubframeCount);
        var clock = new FrameRate(checked(context.FrameRate.Numerator * subdivisions), context.FrameRate.Denominator);
        long tick = clock.ConvertFloor(checked(context.FrameIndex * subdivisions + 2 * context.SubframeIndex + 1), new FrameRate(TicksPerSecond));
        float seconds = tick / (float)TicksPerSecond;
        _player.Seek(tick);
        var pose = _player.SampleCamera(tick, new CameraPose(new(0, 1.4f, 1), Quaternion.Identity, 50));
        _stage.Scene.Camera.Position = pose.Position;
        _stage.Scene.Camera.Target = pose.Position + Vector3.Transform(-Vector3.UnitZ, pose.Rotation);
        _stage.Scene.Camera.FovYRadians = pose.VerticalFieldOfView * MathF.PI / 180;
        _stage.Scene.Camera.ProjectionJitterPixels = new Vector2(context.SpatialOffsetX, context.SpatialOffsetY);
        _stage.Render(_yaw, _blink, _rgba, tick);
        for (int i = 0; i < _rgba.Length; i += 4)
        {
            _avatar[i / 4] = new(_linear[_rgba[i]], _linear[_rgba[i + 1]], _linear[_rgba[i + 2]], 1);
        }

        if (_artTick != tick)
        {
            using (var canvas = _art.CreateCanvas())
            {
                canvas.Clear(new DrawingColor(.02f, .03f, .08f));
                foreach (var (plate, top, depth) in _plates)
                {
                    float pan = width * .0125f * seconds * depth;
                    canvas.DrawImage(plate.Image, new DrawingRect(pan, 0, width, plate.Height),
                        new DrawingRect(0, top, width, plate.Height));
                }
            }
            CopyPixels(_art, _painting);
            _artTick = tick;
        }

        using (var canvas = _credits.CreateCanvas())
        {
            canvas.Clear(DrawingColor.Transparent);
            _titles.Draw("title", canvas, seconds);
        }

        CopyPixels(_credits, _overlay);
        LinearCompositor.Compose(_layers, MemoryMarshal.Cast<float, LinearRgba>(linearRgba.Span), width, height);
        // A common dusk grade: cool shadows and warm highlights in linear light.
        var pixels = MemoryMarshal.Cast<float, Vector4>(linearRgba.Span);
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = pixels[i] * new Vector4(.99f, .93f, .88f, 1) + pixels[i].W * new Vector4(.007f, .005f, .016f, 0);
        }
        return ValueTask.CompletedTask;
    }

    private static void CopyPixels(SoftwareDrawingTarget target, Span<LinearRgba> destination)
    {
        ReadOnlySpan<byte> pixels = target.Image.Buffer.Span;
        for (int i = 0; i < destination.Length; i++)
        {
            int p = 4 * i;
            destination[i] = new(pixels[p] / 255f, pixels[p + 1] / 255f, pixels[p + 2] / 255f, pixels[p + 3] / 255f);
        }
    }

    private static FloatCurve Curve(params (float Time, float Value)[] keys)
    {
        var curve = new FloatCurve();
        foreach (var (time, value) in keys)
        {
            curve.AddKey(time, value);
        }

        return curve;
    }
}
