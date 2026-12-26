#:project ../src/dev/Aibou.GameTest.Rendering/Aibou.GameTest.Rendering.csproj

using System.Globalization;
using System.Net;
using Aibou.GameTest.Rendering;

const string usage = """
    Compare-RenderFrames.cs <expected.png> <actual.png> <report.html>
        [--region x,y,width,height] [--max-rmse 0..255] [--min-ssim -1..1]
    RGB only. Exit: 0 within limits, 1 outside limits, 2 invalid input.
    """;

if (args is ["--help"])
{
    Console.WriteLine(usage);
    return 0;
}
try
{
    if (args.Length < 3 || args.Length % 2 == 0 ||
        !string.Equals(Path.GetExtension(args[2]), ".html", StringComparison.OrdinalIgnoreCase))
    {
        throw new ArgumentException(usage);
    }

    var expected = GameTestFrameCapture.LoadPng(args[0]);
    var actual = GameTestFrameCapture.LoadPng(args[1]);
    if (expected.Width != actual.Width || expected.Height != actual.Height)
    {
        throw new ArgumentException($"Frame dimensions differ: {expected.Width}x{expected.Height} vs {actual.Width}x{actual.Height}.");
    }
    int x = 0, y = 0;
    double maxRmse = 255, minSsim = -1;
    var seen = new HashSet<string>();
    for (int i = 3; i < args.Length; i += 2)
    {
        string value = args[i + 1];
        if (!seen.Add(args[i]))
        {
            throw new ArgumentException($"Duplicate option: {args[i]}");
        }
        switch (args[i])
        {
            case "--region":
                if (value.Split(',') is not [var left, var top, var w, var h])
                {
                    throw new ArgumentException("Use --region x,y,width,height.");
                }
                x = int.Parse(left, CultureInfo.InvariantCulture);
                y = int.Parse(top, CultureInfo.InvariantCulture);
                int width = int.Parse(w, CultureInfo.InvariantCulture);
                int height = int.Parse(h, CultureInfo.InvariantCulture);
                expected = Crop(expected, x, y, width, height);
                actual = Crop(actual, x, y, width, height);
                break;
            case "--max-rmse":
                maxRmse = Limit(value, 0, 255);
                break;
            case "--min-ssim":
                minSsim = Limit(value, -1, 1);
                break;
            default:
                throw new ArgumentException($"Unknown option: {args[i]}");
        }
    }
    var difference = GameTestImageComparison.Compare(expected, actual, changeThreshold: 0);
    bool pass = difference.RootMeanSquareError <= maxRmse && difference.StructuralSimilarity >= minSsim;
    string result = seen.Contains("--max-rmse") || seen.Contains("--min-ssim") ? (pass ? "PASS" : "FAIL") : "PREVIEW";
    string limits = FormattableString.Invariant($"RMSE <= {maxRmse}, SSIM >= {minSsim}");
    string path = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    using var output = new StreamWriter(path);
    output.Write($$"""
        <!doctype html><html lang="en"><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Aibou | Frame comparison</title>
        <style>
        body{background:#101820;color:#edf2f7;font:16px system-ui;margin:2vw}
        h1{font-size:1.4rem} strong{color:{{(pass ? "#71dfcf" : "#ff947d")}}}
        p,output{font:14px/1.6 monospace;overflow-wrap:anywhere}
        label,button,select{margin:0 .7em .7em 0}button,select{padding:.4em;font:inherit}
        input{vertical-align:middle}main{overflow:auto;max-height:66vh;background:#080d12}
        canvas{display:block;image-rendering:pixelated;cursor:crosshair}
        </style>
        <h1>Aibou / Frame comparison &nbsp; <strong>{{result}}</strong></h1>
        <p>A: {{WebUtility.HtmlEncode(Path.GetFileName(args[0]))}} &nbsp; B: {{WebUtility.HtmlEncode(Path.GetFileName(args[1]))}}<br>
        {{expected.Width}} x {{expected.Height}} at ({{x}}, {{y}}) &middot; RGB &middot; {{difference}}<br>
        Limits: {{WebUtility.HtmlEncode(limits)}}</p>
        <label>View <select id="mode"><option>Wipe</option><option>Expected A</option><option>Actual B</option><option>Heatmap (8x)</option></select></label>
        <label>A / B <input id="split" type="range" value="50"></label>
        <label>Zoom <select id="zoom"><option value="0">Fit</option><option value="1">1x</option><option value="2">2x</option><option value="4">4x</option><option value="8">8x</option></select></label>
        <main><canvas width="{{expected.Width}}" height="{{expected.Height}}"></canvas></main>
        <output>Move over the frame to inspect RGB values in original image coordinates.</output>
        <script>
        const canvas=document.querySelector('canvas'), ctx=canvas.getContext('2d');
        const mode=document.querySelector('#mode'), split=document.querySelector('#split'), zoom=document.querySelector('#zoom');
        const w=canvas.width, h=canvas.height;
        const images=['{{Png(expected)}}','{{Png(actual)}}','{{Png(GameTestImageComparison.CreateDifferenceHeatmap(expected, actual))}}'].map(data=>{
          const image=new Image(); image.src='data:image/png;base64,'+data; return image;
        });
        function draw(){
          const scale=Number(zoom.value)||Math.min(canvas.parentNode.clientWidth/w,innerHeight*.65/h);
          canvas.style.width=w*scale+'px';
          if(mode.selectedIndex){ctx.drawImage(images[mode.selectedIndex-1],0,0);return;}
          ctx.drawImage(images[1],0,0);
          const cut=Math.round(w*split.value/100);
          if(cut)ctx.drawImage(images[0],0,0,cut,h,0,0,cut,h);
        }
        Promise.all(images.map(i=>i.decode())).then(()=>{
          const rgb=images.slice(0,2).map(i=>{ctx.drawImage(i,0,0);return ctx.getImageData(0,0,w,h).data;});
          canvas.onpointermove=e=>{
            const r=canvas.getBoundingClientRect(), col=Math.floor((e.clientX-r.left)*w/r.width), row=Math.floor((e.clientY-r.top)*h/r.height);
            if(col<0||row<0||col>=w||row>=h)return;
            const p=(row*w+col)*4, [a,b]=rgb.map(bytes=>bytes.slice(p,p+3));
            document.querySelector('output').textContent=`(${col+{{x}}}, ${row+{{y}}})   A [${a}]   B [${b}]   |A-B| [${a.map((v,i)=>Math.abs(v-b[i]))}]`;
          };
          split.oninput=()=>{mode.selectedIndex=0;draw();};
          mode.onchange=zoom.onchange=window.onresize=draw;
          draw();
        });
        </script></html>
        """);
    Console.WriteLine($"{result}: {difference} ({limits}){Environment.NewLine}{path}");
    return pass ? 0 : 1;
}
catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or
    FormatException or OverflowException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Frame comparison: {error.Message}");
    return 2;
}

static double Limit(string value, double min, double max)
{
    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double limit) ||
        !double.IsFinite(limit) || limit < min || limit > max)
    {
        throw new ArgumentException($"Expected a number in [{min}, {max}], got '{value}'.");
    }
    return limit;
}

static GameTestFrameCapture Crop(GameTestFrameCapture source, int x, int y, int width, int height)
{
    if (x < 0 || y < 0 || width < 8 || height < 8 || (long)x + width > source.Width || (long)y + height > source.Height)
    {
        throw new ArgumentException("Region must be inside the frame and at least 8x8 for SSIM.");
    }
    byte[] pixels = new byte[checked(width * height * 4)];
    for (int row = 0; row < height; row++)
    {
        int start = checked(((y + row) * (int)source.Width + x) * 4);
        source.RgbaPixels.Slice(start, width * 4).CopyTo(pixels.AsSpan(row * width * 4));
    }
    return new GameTestFrameCapture((uint)width, (uint)height, pixels);
}

static string Png(GameTestFrameCapture frame)
{
    using var data = new MemoryStream();
    frame.WritePng(data);
    return Convert.ToBase64String(data.GetBuffer(), 0, checked((int)data.Length));
}
