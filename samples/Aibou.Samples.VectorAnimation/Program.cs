using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;

string input = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "GoldenPath.svg");
string output = args.Length > 1 ? args[1] : Path.Combine(Environment.CurrentDirectory, "golden-path.ppm");
VectorSymbol symbol = VectorSvgImporter.Import(File.ReadAllText(input), "golden-path");
BasicDrawingTextShaper shaper = new();
DrawingGlyphRun title = shaper.Shape("VECTOR".AsSpan(),
    new DrawingTextStyle(new VectorBuiltinFontFace(), 8, DrawingColor.White));
symbol.Add(new VectorTextElement(title, DrawingBrush.Solid(DrawingColor.White),
    new VectorTransform2D(new Vector2(5, 8), 0, Vector2.One))
{
    Name = "title",
    GlyphTracks =
    [
        new VectorGlyphTransformTrack(0,
        [
            new VectorTransformKeyframe(0, VectorTransform2D.Identity),
            new VectorTransformKeyframe(.9f, new(new Vector2(0, -2), 0, Vector2.One))
        ])
    ]
});
DrawingPath animatedAccent = new DrawingPathBuilder()
    .MoveTo(new Vector2(8, 50))
    .CubicTo(new Vector2(28, 44), new Vector2(68, 56), new Vector2(88, 50))
    .Build();
VectorPathElement accent = new(animatedAccent, DrawingBrush.Solid(DrawingColor.Transparent), VectorTransform2D.Identity)
{
    Name = "animated-accent",
    Stroke = DrawingBrush.Solid(DrawingColor.White),
    StrokeStyle = new DrawingStrokeStyle(1.5f, dashPattern: [3, 2]),
    TrimTrack = new VectorPathTrimTrack([
        new VectorPathTrimKeyframe(0, 0, .1f),
        new VectorPathTrimKeyframe(.9f, 0, 1)
    ]),
    DashOffsetTrack = new VectorDashOffsetTrack([
        new VectorDashOffsetKeyframe(0, 0),
        new VectorDashOffsetKeyframe(.9f, 5)
    ])
};
VectorSymbol scene = new VectorSymbol("scene", symbol.Width, symbol.Height, framesPerSecond: 24, frameCount: 24)
    .Add(new VectorSymbolInstance(symbol, VectorTransform2D.Identity) { Name = "artwork" })
    .Add(accent)
    .Animate(new VectorTransformTrack("artwork",
    [
        new VectorTransformKeyframe(0, VectorTransform2D.Identity),
        new VectorTransformKeyframe(1, new(new System.Numerics.Vector2(4, 0), 0, System.Numerics.Vector2.One))
    ]))
    .OnFrame(12, context => Console.WriteLine($"C# frame script crossed frame {context.Frame}"));
VectorMovie movie = new([scene]);
movie.DispatchScripts("scene", 0, .5f);
using SoftwareDrawingDevice device = new();
using IDrawingTarget target = device.CreateTarget((int)symbol.Width, (int)symbol.Height);
using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
{
    canvas.Clear(new DrawingColor(.015f, .025f, .06f));
    movie.Draw(scene.Name, canvas, .5f, new System.Numerics.Vector2(8, 0));
}

SoftwareDrawingImage image = ((SoftwareDrawingTarget)target).Image;
using FileStream stream = File.Create(output);
byte[] header = System.Text.Encoding.ASCII.GetBytes($"P6\n{image.Width} {image.Height}\n255\n");
stream.Write(header);
ReadOnlySpan<byte> pixels = image.Buffer.Span;
for (int i = 0; i < pixels.Length; i += 4)
{
    stream.WriteByte(pixels[i]);
    stream.WriteByte(pixels[i + 1]);
    stream.WriteByte(pixels[i + 2]);
}

Console.WriteLine($"Rendered {image.Width}x{image.Height} SVG vector frame to {output}");
