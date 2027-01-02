using System.Diagnostics;
using Aibou.Avalonia.Rhi;
using Aibou.RHI;
using Aibou.ShaderToy.Compiler;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using AvaloniaEdit;
using StbImageSharp;

namespace Aibou.ShaderToy;

public sealed partial class ToyApp : Application, IDisposable
{
    public LaunchOptions Launch { get; init; } = new(null, null, null);
    public Func<string, int, CancellationToken, Task<string[]>>? Complete { get; init; }
    public Action? SwitchBackend { get; init; }
    private readonly RhiPresenter _presenter = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private IRHIDevice _device;
    private readonly Func<IRHIDevice> _createDevice;
    private readonly IShaderCompiler _compiler;
    private Playback _source;
    private readonly EditQueue<Candidate> _edits;
    private sealed record Candidate(string Source, PreparedShader Prepared, LiveShader? Shader)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000",
            Justification = "Ownership passes to Playback on publication; discarded or failed candidates release the shader.")]
        public static Candidate Create(IRHIDevice device, string text, PreparedShader prepared) =>
            new(text, prepared, prepared.Document.Success ? new LiveShader(device, prepared) : null);
    }
    private const string SafeSource = "static Float4 Image(Float2 uv) { return new Float4(0.05f, 0.09f, 0.16f, 1f); }";
    private readonly HashSet<string> _quarantined = new(StringComparer.Ordinal);
    private string? _running;
    public bool StartQuarantined { get; init; }
    private TextEditor _editor = null!;
    private nint _handle;
    private readonly WrapPanel _parameters = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _clock = new() { Width = 50, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private Drawing.TrueTypeFontFace? _clockFace;
    private readonly Slider _scrub = new() { Minimum = 0, Maximum = 120, Width = 92, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -5, 0, 0) };
    private int _displaySecond = -1;
    private Point _clockOrigin;
    private float _clockScale;
    private bool _settingClock;
    private TextBlock _status = null!;
    private PixelSize _reportedSize;
    private bool _showLive;
    private readonly RhiViewport _viewport = new();
    private readonly Canvas _points = new();
    private readonly Dictionary<string, float[]> _values = new(StringComparer.Ordinal);
    private string SerializeDocument() => (_metadata with { Source = _editor.Text, Values = _values }).Save();
    private readonly FrameChart _chart = new() { IsVisible = false };
    private long _edited;
    private long _published;
    private long _frames;
    private long _allocated;
    private readonly long[] _samples = new long[120];
    private long _compileStart;
    private long _animationBytes;
    public IShaderCompilerService Translation { get; init; } = new ShaderCompilerService();
    public Func<Action, Task>? ValidatePipelines { get; init; }
    public Func<string?>? RestoreSource { get; init; }
    public Action<string>? StoreSource { get; init; }
    public Func<int, Task>? CaptureBrowser { get; init; }
    public Func<int, Task<int>>? ReadBrowserPixel { get; init; }
    public Action? FullscreenBrowser { get; init; }
    private Window? _window;
    private bool _disposed;
    private bool _reported;
    public event Action<nint>? Attaching;
    public bool VerifyEditor { get; init; }
    public bool VerifyLive { get; init; }
    public bool VerifyRecovery { get; init; }
    private bool _recoveryRequested;
    public string? CapturePath { get; init; }
    private bool _captured;
    private int _verification;
    private Task<int>? _firstPixel;
    private Task<int>? _feedbackPixel;
    private int _pausedRed;
    private string? _original;

    public ToyApp(Func<IRHIDevice> createDevice, IShaderCompiler compiler)
    {
        _createDevice = createDevice;
        _device = createDevice();
        _compiler = compiler;
        _source = new Playback(_device);
        // In WASM the worker runs the debounce concurrently with the editor's layout and paint.
        _edits = new(PrepareAsync, Publish, ex => Error(ex.Message), OperatingSystem.IsBrowser() ? TimeSpan.Zero : TimeSpan.FromMilliseconds(180),
            static candidate => candidate.Shader?.Dispose());
        _presenter.DeviceLost += () => Dispatcher.UIThread.Post(Recover);
        _timer.Tick += Tick;
    }

    private void Recover()
    {
        if (_disposed || !_presenter.IsLost)
        {
            return;
        }
        try
        {
            _presenter.Detach();
            _source.Dispose();
            _device.Dispose();
            _device = _createDevice();
            _source = new Playback(_device);
            _presenter.Attach(_device, _compiler, _handle, _source);
            Quarantine(_running ?? _editor.Text);
            _viewport.InvalidateVisual();
        }
        catch (Exception error)
        {
            Error("GPU recovery failed: " + error.Message);
        }
    }

    private void Quarantine(string source)
    {
        _quarantined.Add(source);
        SaveWorkspace();
        _edited = Stopwatch.GetTimestamp();
        _edits.Submit(SafeSource);
        Error("GPU lost. Shader quarantined; running a safe colour. Edit the shader to try again.");
    }

    private async Task<Candidate> PrepareAsync(string text, CancellationToken cancellation)
    {
        _compileStart = Stopwatch.GetTimestamp();
        var target = _device.ShaderTarget;
        var result = await Translation.CompileAsync(text, cancellation);
        if (VerifyLive)
        {
            Console.WriteLine($"Edit to compiler: {Stopwatch.GetElapsedTime(_edited, _compileStart).TotalMilliseconds:F2} ms; translation + transport: {Stopwatch.GetElapsedTime(_compileStart).TotalMilliseconds:F2} ms");
        }
        cancellation.ThrowIfCancellationRequested();
        var prepared = OperatingSystem.IsBrowser()
            ? PreparedShader.Prepare(result, _compiler, target, cancellation)
            : await Task.Run(() => PreparedShader.Prepare(result, _compiler, target, cancellation), cancellation);
        cancellation.ThrowIfCancellationRequested();
        Candidate? candidate = null;
        try
        {
            if (prepared.Document.Success && ValidatePipelines is { } validate)
            {
                await validate(() => candidate = Candidate.Create(_device, text, prepared));
            }
            return candidate ?? Candidate.Create(_device, text, prepared);
        }
        catch
        {
            candidate?.Shader?.Dispose();
            throw;
        }
    }

    private void Error(string message)
    {
        _showLive = false;
        _status.Text = message;
        _status.Foreground = _light ? Brushes.DarkRed : Brush.Parse("#FF9595");
        Console.WriteLine($"Compile failed: {message}");
    }

    private void Publish(Candidate candidate)
    {
        var prepared = candidate.Prepared;
        ShowProblems(prepared.Document);
        if (prepared.Document.Problems is [var problem, ..])
        {
            Error($"{problem.Line}:{problem.Column}  {problem.Id}  {problem.Message}");
            return;
        }
        var shader = candidate.Shader!;
        _running = candidate.Source;
        _source.Publish(shader);
        if (Launch.Time is { } seconds && !VerifyLive)
        {
            _source.Seek(seconds);
            _source.Paused = true;
        }
        SyncScrubber();
        _published = _edited;
        _frames = 0;
        _showLive = true;
        LiveStatus();
        _status.Foreground = Accent;
        Console.WriteLine($"Compiled revision {_edits.Revision} in {Stopwatch.GetElapsedTime(_compileStart).TotalMilliseconds:F2} ms");
        _parameters.Children.Clear();
        _points.Children.Clear();
        foreach (var parameter in shader.Document.Parameters)
        {
            Border? swatch = null;
            TextBlock? point = null;
            if (_values.TryGetValue(parameter.Name, out var remembered) && remembered.Length == parameter.Initial.Length)
            {
                for (int i = 0; i < remembered.Length; i++)
                {
                    shader.Value(parameter)[i] = Math.Clamp(remembered[i], parameter.Minimum, parameter.Maximum);
                }
            }
            void UpdatePreview()
            {
                var value = shader.Value(parameter);
                if (swatch is not null)
                {
                    static byte Byte(float component) => (byte)MathF.Round(component * 255);
                    swatch.Background = new SolidColorBrush(Color.FromArgb(Byte(value[3]), Byte(value[0]), Byte(value[1]), Byte(value[2])));
                }
                if (point is not null)
                {
                    point.Text = $"{value[0]:F2}, {value[1]:F2}";
                }
            }
            void Changed()
            {
                _values[parameter.Name] = shader.Value(parameter).ToArray();
                UpdatePreview();
                Edited();
                _source.Invalidate();
            }
            var group = Row();
            group.Height = 34;
            group.Spacing = 5;
            _parameters.Children.Add(group);
            group.Children.Add(new TextBlock { Text = parameter.Name, FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            if (parameter.Kind == ParameterKind.Colour)
            {
                swatch = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(5),
                    BorderThickness = new Thickness(1), BorderBrush = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center };
                group.Children.Add(swatch);
                UpdatePreview();
            }
            if (parameter.Kind == ParameterKind.Point)
            {
                point = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                group.Children.Add(point);
                UpdatePreview();
                var handle = new Border
                {
                    Focusable = true,
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(2),
                    Background = Brush.Parse("#802B4564")
                };
                ToolTip.SetTip(handle, parameter.Name);
                AutomationProperties.SetName(handle, parameter.Name + " point, move with arrow keys");
                handle.KeyDown += (_, args) =>
                {
                    if (args.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                    {
                        int axis = args.Key is Key.Up or Key.Down ? 1 : 0;
                        float amount = args.Key is Key.Left or Key.Up ? -0.01f : 0.01f;
                        shader.Value(parameter)[axis] = Math.Clamp(shader.Value(parameter)[axis] + amount, 0, 1);
                        Changed();
                        PositionPoints();
                        args.Handled = true;
                    }
                };
                handle.PointerPressed += (_, args) => args.Pointer.Capture(handle);
                handle.PointerReleased += (_, args) => args.Pointer.Capture(null);
                handle.PointerMoved += (_, args) =>
                {
                    if (args.Pointer.Captured != handle)
                    {
                        return;
                    }
                    var position = args.GetPosition(_points);
                    shader.Value(parameter)[0] = (float)Math.Clamp(position.X / Math.Max(1, _points.Bounds.Width), 0, 1);
                    shader.Value(parameter)[1] = (float)Math.Clamp(position.Y / Math.Max(1, _points.Bounds.Height), 0, 1);
                    Changed();
                    PositionPoints();
                };
                handle.Tag = parameter;
                _points.Children.Add(handle);
                continue;
            }
            if (parameter.Kind == ParameterKind.Toggle)
            {
                var check = new CheckBox { IsChecked = shader.Value(parameter)[0] != 0 };
                AutomationProperties.SetName(check, parameter.Name);
                check.IsCheckedChanged += (_, _) =>
                {
                    shader.Value(parameter)[0] = check.IsChecked == true ? 1 : 0;
                    Changed();
                };
                group.Children.Add(check);
                continue;
            }
            for (int i = 0; i < parameter.Initial.Length; i++)
            {
                int component = i;
                var slider = new Slider
                {
                    Minimum = parameter.Minimum,
                    Maximum = parameter.Maximum,
                    Value = shader.Value(parameter)[i],
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -8, 0, 0),
                    Width = parameter.Kind == ParameterKind.Colour ? 50 : 88
                };
                AutomationProperties.SetName(slider,
                    parameter.Kind == ParameterKind.Colour ? $"{parameter.Name} {"RGBA"[i]}" : parameter.Name);
                if (parameter.Kind == ParameterKind.Colour)
                {
                    group.Children.Add(new TextBlock { Text = "RGBA"[i].ToString(), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                    slider.Foreground = i switch { 0 => Brushes.IndianRed, 1 => Brushes.MediumSeaGreen, 2 => Brushes.DodgerBlue, _ => Brushes.SlateGray };
                }
                ToolTip.SetTip(slider, $"{parameter.Name} · double click to reset");
                slider.DoubleTapped += (_, _) => slider.Value = parameter.Initial[component];
                slider.ValueChanged += (_, _) =>
                {
                    shader.Value(parameter)[component] = (float)slider.Value;
                    Changed();
                };
                group.Children.Add(slider);
                if (parameter.Kind == ParameterKind.Slider)
                {
                    var value = new TextBlock { Text = $"{slider.Value:F2}", Width = 48, VerticalAlignment = VerticalAlignment.Center };
                    slider.ValueChanged += (_, _) => value.Text = $"{slider.Value:F2}";
                    group.Children.Add(value);
                }
            }
        }
        PositionPoints();
        if (_running == SafeSource && _quarantined.Count != 0)
        {
            Error("GPU lost. Shader quarantined; running a safe colour. Edit the shader to try again.");
        }
    }

    private void LiveStatus()
    {
        _reportedSize = _presenter.ViewportSize;
        int passes = _source.Shader!.Document.Entries.Length - 1;
        string resolution = _reportedSize.Width > 0 ? $"   /   {_reportedSize.Width} × {_reportedSize.Height}" : "";
        _status.Text = $"Live   /   {_device.BackendName}   /   {passes} {(passes == 1 ? "pass" : "passes")}{resolution}   /   Ctrl+Shift+P  Commands";
    }

    private void PositionPoints()
    {
        if (_source.Shader is not { } shader)
        {
            return;
        }
        foreach (var control in _points.Children)
        {
            var value = shader.Value((ShaderParameter)control.Tag!);
            Canvas.SetLeft(control, value[0] * _points.Bounds.Width - 8);
            Canvas.SetTop(control, value[1] * _points.Bounds.Height - 8);
        }
    }

    public AppBuilder Build() => AppBuilder.Configure(() => this)
        .UseAibou(_presenter, static () => AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Regular.ttf")),
            new RhiFont(static () => AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Bold.ttf")), FontWeight.Bold),
            new RhiFont(static () => Mono("Regular")), new RhiFont(static () => Mono("Bold"), FontWeight.Bold));

    private static Stream Mono(string face) => AssetLoader.Open(new Uri(
        $"avares://Murml.Fonts.JetBrainsMono/Assets/JetBrainsMono-2.304/fonts/ttf/JetBrainsMono-{face}.ttf"));

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://Aibou.ShaderToy/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml")
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var content = CreateContent();
        nint handle = 0;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _window = new Window
            {
                Title = "Aibou ShaderToy  /  " + _device.BackendName,
                Width = Launch.Small ? 750 : 1280,
                Height = Launch.Small ? 480 : 760,
                MinWidth = 640,
                MinHeight = 380,
                Content = content
            };
            handle = _window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Missing native window.");
            desktop.MainWindow = _window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            _window.Closing += (_, args) =>
            {
                if (!args.Cancel)
                {
                    // Tear down Vulkan's Xlib surface while its native window still exists.
                    Dispose();
                }
            };
            _window.Closed += (_, _) => _timer.Stop();
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime browser)
        {
            browser.MainView = content;
        }
        else
        {
            throw new NotSupportedException("A desktop or browser lifetime is required.");
        }
        Attaching?.Invoke(handle);
        _handle = handle;
        _presenter.Attach(_device, _compiler, handle, _source);
        _timer.Start();
        base.OnFrameworkInitializationCompleted();
    }

    private void SyncScrubber()
    {
        _settingClock = true;
        _scrub.Value = _source.Seconds;
        _settingClock = false;
        UpdateClock();
    }

    private void UpdateClock()
    {
        if (_disposed || TopLevel.GetTopLevel(_clock) is not { } top || _clock.TranslatePoint(default, top) is not { } origin)
        {
            return;
        }
        float scale = (float)top.RenderScaling;
        if (_displaySecond == (int)_source.Seconds && origin == _clockOrigin && scale == _clockScale)
        {
            return;
        }
        if (_clockFace is null)
        {
            using var stream = Mono("Regular");
            _clockFace = new Drawing.TrueTypeFontFace(stream);
        }
        _clockOrigin = origin;
        _clockScale = scale;
        _displaySecond = (int)_source.Seconds;
        string text = $"{_displaySecond / 60:00}:{_displaySecond % 60:00}";
        Span<Drawing.DrawingPositionedGlyph> glyphs = stackalloc Drawing.DrawingPositionedGlyph[text.Length];
        float advance = 0;
        for (int i = 0; i < text.Length; i++)
        {
            _clockFace.TryGetGlyphId(text[i], out uint id);
            var metrics = _clockFace.GetGlyphMetrics(id, 12 * scale);
            glyphs[i] = new(id, new(advance, 0), metrics);
            advance += metrics.Advance;
        }
        var ink = _light ? new Drawing.DrawingColor(0.03f, 0.41f, 0.36f) : new Drawing.DrawingColor(0.45f, 0.91f, 0.8f);
        _presenter.SetOverlay(new Drawing.DrawingDisplayListBuilder()
            .DrawGlyphRun(new(_clockFace, 12 * scale, glyphs), new((float)origin.X * scale, (float)(origin.Y + 12) * scale),
                Drawing.DrawingBrush.Solid(ink)).Build());
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (_window is null || (_window.IsVisible && _window.WindowState != WindowState.Minimized))
        {
            if ((int)_source.Seconds != _displaySecond)
            {
                UpdateClock();
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool animated = _presenter.Animate();
            if (!animated && !(_source.Paused && _source.Shader is not null && (CapturePath is not null || Launch.Capture || VerifyLive)))
            {
                return;
            }
            _animationBytes += GC.GetAllocatedBytesForCurrentThread() - before;
            if (_showLive && _reportedSize != _presenter.ViewportSize)
            {
                LiveStatus();
            }
            _chart.Record(_device.LastGpuFrameTimeMs);
            if (_published != 0)
            {
                Console.WriteLine($"Edit to present: {Stopwatch.GetElapsedTime(_published).TotalMilliseconds:F2} ms");
                if (VerifyLive && _verification == 2)
                {
                    _firstPixel = ReadRedAsync(_published);
                }
                _published = 0;
            }
            if (VerifyLive)
            {
                VerifyLoop();
            }
            if (VerifyRecovery && !_recoveryRequested && (!VerifyLive || _verification == 4) && _frames >= 10)
            {
                _recoveryRequested = true;
                _device.WaitIdle();
                Console.WriteLine("Simulating GPU loss after idle.");
                _presenter.NotifyDeviceLost();
                return;
            }
            if (!_captured && Launch.Capture && CaptureBrowser is { } browser && _frames >= (Launch.Frames ?? 12))
            {
                _captured = true;
                _ = browser(checked((int)_presenter.ViewportTexture.Value));
            }
            if (!_captured && CapturePath is { } path && (!VerifyLive || _verification == 4) && _frames >= (Launch.Frames ?? (VerifyEditor ? 181 : 12)))
            {
                _captured = true;
                using var output = File.Create(path);
                if (Launch.Showcase is not null)
                {
                    _presenter.SaveViewportPng(output);
                }
                else
                {
                    _presenter.SaveWindowPng(output);
                }
                Console.WriteLine("Captured " + path);
                Dispatcher.UIThread.Post(() => _window?.Close());
            }
            if (++_frames == 60)
            {
                _allocated = GC.GetAllocatedBytesForCurrentThread();
                _animationBytes = 0;
            }
            else if (_frames is > 60 and <= 180)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread() - _allocated;
                _samples[_frames - 61] = bytes;
                if (_frames == 180)
                {
                    for (int i = 119; i > 0; i--)
                    {
                        _samples[i] -= _samples[i - 1];
                    }
                    Array.Sort(_samples);
                    Console.WriteLine($"UI thread steady-state: {bytes / 120.0:F2} B/frame; Animate: {_animationBytes / 120.0:F2} B/frame (120 frames); median={_samples[60]}, p95={_samples[114]}, max={_samples[119]}");
                }
            }
            if (!_reported)
            {
                _reported = true;
                Console.WriteLine($"GPU: {_device.Capabilities.AdapterName}");
                ReportModules();
            }
        }
    }

    private static TextBlock Label(string text, string color, double size) =>
        new() { Text = text, Foreground = Brush.Parse(color), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    private async Task<int> ReadRedAsync(long edited)
    {
        int red;
        if (ReadBrowserPixel is { } read)
        {
            red = await read(checked((int)_presenter.ViewportTexture.Value));
        }
        else
        {
            var size = _presenter.ViewportSize;
            byte[] data = new byte[checked(size.Width * size.Height * 4)];
            if (!_device.TryReadbackTexture2D(_presenter.ViewportTexture, data, out _, out _))
            {
                throw new InvalidOperationException("Viewport readback unavailable.");
            }
            red = data[(size.Height / 2 * size.Width + size.Width / 2) * 4];
        }
        if (edited != 0)
        {
            Console.WriteLine($"Edit to GPU readback: {Stopwatch.GetElapsedTime(edited).TotalMilliseconds:F2} ms; red={red}");
        }
        return red;
    }

    private void VerifyLoop()
    {
        if (_verification == 0 && _frames == 180)
        {
            _verification++;
            _original = _editor.Text;
            _editor.Text = "static Float4 Image(Float2 uv) { return badIdentifier; }";
        }
        else if (_verification == 1 && _edits.Completion.IsCompleted)
        {
            if (!_status.Text!.Contains("badIdentifier", StringComparison.Ordinal) || _source.Shader is null)
            {
                throw new InvalidOperationException("Failed to retain the previous shader.");
            }
            _verification++;
            _editor.Text = """
                [Slider(0f, 2f, 0f)] public float Probe;
                static Float4 BufferA(Float2 uv) { return A.SampleLevel(Linear, uv, 0f) + new Float4(1f, 0f, 0f, 0f); }
                static Float4 BufferB(Float2 uv) { return A.SampleLevel(Linear, uv, 0f); }
                static Float4 BufferC(Float2 uv) { return B.SampleLevel(Linear, uv, 0f); }
                static Float4 BufferD(Float2 uv) { return C.SampleLevel(Linear, uv, 0f); }
                static Float4 Image(Float2 uv)
                {
                    float x = D.SampleLevel(Linear, uv, 0f).x;
                    float result = U.Probe == 0f ? x * 0.5f : Frac(x / 16f) * 0.5f + U.Probe * 0.125f;
                    return new Float4(result, 0f, 0f, 1f);
                }
                """;
        }
        else if (_verification == 2 && _edits.Completion.IsCompleted)
        {
            if (_source.Shader?.Document.Entries.Length != 6)
            {
                throw new InvalidOperationException("Failed to publish the feedback shader.");
            }
            if (_frames < 4 || _firstPixel is not { IsCompleted: true })
            {
                return;
            }
            _feedbackPixel ??= ReadRedAsync(0);
            if (!_feedbackPixel.IsCompleted)
            {
                return;
            }
            int red = _feedbackPixel.GetAwaiter().GetResult();
            if (_firstPixel.GetAwaiter().GetResult() < 127 || red < 240)
            {
                throw new InvalidOperationException($"Feedback failed: expected red >= 240, got {red}.");
            }
            Console.WriteLine($"HDR feedback pixel: red={red}");
            _source.Paused = true;
            _verification = 5;
            Probe(1);
        }
        else if (_verification is 5 or 6)
        {
            _feedbackPixel ??= ReadRedAsync(0);
            if (!_feedbackPixel.IsCompleted)
            {
                return;
            }
            int red = _feedbackPixel.GetAwaiter().GetResult();
            if (_verification == 5)
            {
                _pausedRed = red;
                _verification = 6;
                Probe(2);
                return;
            }
            if (red - _pausedRed is < 31 or > 33)
            {
                throw new InvalidOperationException($"Paused history advanced: red {_pausedRed} -> {red}.");
            }
            Console.WriteLine($"Paused parameter redraw: red {_pausedRed} -> {red}; history stable.");
            _source.Paused = false;
            _verification = 3;
            _editor.Text = _original!;
        }
        else if (_verification == 3 && _edits.Completion.IsCompleted)
        {
            if (_source.Shader?.Document.Entries.Length != 2)
            {
                throw new InvalidOperationException("Failed to recover Aurora.");
            }
            _verification++;
            Console.WriteLine("Live verification passed: error, last good, four buffers, recovery.");
        }

        void Probe(float value)
        {
            var shader = _source.Shader!;
            shader.Value(shader.Document.Parameters[0])[0] = value;
            _feedbackPixel = null;
            _source.Invalidate();
        }
    }

    private Control CreateContent()
    {
        var root = _root;
        var editor = _editor = new TextEditor
        {
            FontFamily = new FontFamily("JetBrains Mono"),
            FontSize = 13,
            Foreground = Brush.Parse("#CCDBFF"),
            Background = Brush.Parse("#151B2C"),
            ShowLineNumbers = true,
            Padding = new Thickness(8, 12)
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        void ActionButton(string text, Action<Button> action)
        {
            var button = Tool(text, action);
            actions.Children.Add(button);
        }
        ActionButton(Launch.Time is null ? "Pause" : "Play", button =>
        {
            _source.Paused = !_source.Paused;
            SyncScrubber();
            button.Content = _source.Paused ? "Play" : "Pause";
        });
        ActionButton("Step", _ =>
        {
            _source.Step();
            SyncScrubber();
            ((Button)actions.Children[0]).Content = "Play";
        });
        ActionButton("Reset", _ => { _source.Seek(0); SyncScrubber(); });
        ActionButton("1×", button =>
        {
            _source.Speed = _source.Speed >= 2 ? 0.25f : _source.Speed * 2;
            button.Content = $"{_source.Speed}×";
        });
        ActionButton("100%", button =>
        {
            _presenter.ResolutionScale = _presenter.ResolutionScale <= 0.25 ? 1 : _presenter.ResolutionScale / 2;
            button.Content = $"{_presenter.ResolutionScale:P0}";
            _viewport.InvalidateVisual();
        });
        AutomationProperties.SetName(_scrub, "Seek time");
        _clock.LayoutUpdated += (_, _) => UpdateClock();
        _scrub.ValueChanged += (_, _) =>
        {
            if (!_settingClock)
            {
                _source.Seek(_scrub.Value);
            }
        };
        actions.Children.Add(_scrub);
        actions.Children.Add(_clock);
        ActionButton("Full", _ =>
        {
            if (_window is not null)
            {
                _window.WindowState = _window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
            }
            else
            {
                FullscreenBrowser?.Invoke();
            }
        });
        ActionButton("Image", button => _ = LoadPictureAsync());
        ActionButton("PNG", button => _ = CaptureAsync());
        ActionButton("Stats", _ => _chart.IsVisible = !_chart.IsVisible);
        void Pointer(object? sender, PointerEventArgs args)
        {
            var point = args.GetCurrentPoint(_viewport);
            var properties = point.Properties;
            _source.Mouse = new((float)(point.Position.X / Math.Max(1, _viewport.Bounds.Width)),
                (float)(point.Position.Y / Math.Max(1, _viewport.Bounds.Height)));
            _source.Buttons = (properties.IsLeftButtonPressed ? 1u : 0) |
                (properties.IsRightButtonPressed ? 2u : 0) | (properties.IsMiddleButtonPressed ? 4u : 0);
            if (args is PointerPressedEventArgs)
            {
                args.Pointer.Capture(_viewport);
                _source.Press = _source.Mouse;
            }
            if (_source.Buttons == 0 && args is PointerReleasedEventArgs)
            {
                args.Pointer.Capture(null);
            }
            _source.Invalidate();
        }
        _viewport.PointerPressed += Pointer;
        _viewport.PointerMoved += Pointer;
        _viewport.PointerReleased += Pointer;
        _points.SizeChanged += (_, _) => PositionPoints();
        _status = Label("Starting…", "#78E9D3", 13);
        BuildShell(actions);
        root.Loaded += (_, _) =>
        {
            if (StartQuarantined)
            {
                Quarantine(editor.Text);
            }
            else
            {
                Submit();
            }
            editor.TextArea.Focus();
            if (VerifyEditor)
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    VerifyEditing(editor);
                    if (Complete is { } complete)
                    {
                        const string probe = "static Float4 Image(Float2 uv) { return U.; }";
                        var names = await Task.Run(() => complete(probe, probe.IndexOf("U.", StringComparison.Ordinal) + 2, CancellationToken.None));
                        if (!names.Contains("Time"))
                        {
                            throw new InvalidOperationException("Roslyn completion did not find U.Time.");
                        }
                        Console.WriteLine("Roslyn desktop completion: U.Time passed.");
                    }
                }, DispatcherPriority.Background);
            }
        };
        _shell.Children.Add(root);
        if (Launch.Gallery)
        {
            _shell.Loaded += (_, _) => Dispatcher.UIThread.Post(() => Palette(true), DispatcherPriority.Background);
        }
        return _shell;

        async Task LoadPictureAsync()
        {
            try
            {
                var files = await TopLevel.GetTopLevel(_viewport)!.StorageProvider.OpenFilePickerAsync(new()
                {
                    AllowMultiple = false,
                    FileTypeFilter = [FilePickerFileTypes.ImageAll]
                });
                if (files.Count == 0)
                {
                    return;
                }
                using var file = files[0];
                await using var input = await file.OpenReadAsync();
                using var copy = new MemoryStream();
                await input.CopyToAsync(copy);
                copy.Position = 0;
                var image = ImageResult.FromStream(copy, ColorComponents.RedGreenBlueAlpha);
                _source.SetPicture(image.Data, (uint)image.Width, (uint)image.Height);
            }
            catch (Exception error)
            {
                Error("Image: " + error.Message);
            }
        }

        async Task CaptureAsync()
        {
            try
            {
                if (CaptureBrowser is { } browser)
                {
                    await browser(checked((int)_presenter.ViewportTexture.Value));
                    return;
                }
                using var file = await TopLevel.GetTopLevel(_viewport)!.StorageProvider.SaveFilePickerAsync(new()
                {
                    SuggestedFileName = "shader.png",
                    DefaultExtension = "png",
                    FileTypeChoices = [FilePickerFileTypes.ImagePng]
                });
                if (file is null)
                {
                    return;
                }
                await using var output = await file.OpenWriteAsync();
                output.SetLength(0);
                _presenter.SaveViewportPng(output);
            }
            catch (Exception error)
            {
                Error("Capture: " + error.Message);
            }
        }
    }

    private static void VerifyEditing(TextEditor editor)
    {
        const string suffix = "  // edited";
        string original = editor.Text;
        editor.CaretOffset = original.Length;
        editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = suffix });
        if (editor.Text != original + suffix || !editor.Undo() || editor.Text != original ||
            !editor.Redo() || editor.Text != original + suffix || !editor.Undo() || editor.Text != original)
        {
            throw new InvalidOperationException("AvaloniaEdit text input, undo or redo failed.");
        }
        editor.CaretOffset = 0;
        editor.ScrollToHome();
        Console.WriteLine("AvaloniaEdit: routed text input, undo and redo passed.");
    }

    private static void ReportModules()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Console.WriteLine($"managed: {assembly.GetName().Name}");
        }
        if (!OperatingSystem.IsBrowser())
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessModule module in process.Modules)
            {
                Console.WriteLine($"native: {module.FileName}");
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            SaveWorkspace();
            _disposed = true;
            _timer.Stop();
            Dismiss();
            _ = _edits.DisposeAsync().AsTask();
            _presenter.Dispose();
            _clockFace?.Dispose();
            _source.Dispose();
            _device.Dispose();
            Console.WriteLine("GPU shutdown complete.");
        }
    }
}
