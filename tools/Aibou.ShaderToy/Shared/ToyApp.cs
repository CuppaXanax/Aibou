using System.Diagnostics;
using Aibou.Avalonia.Rhi;
using Aibou.RHI;
using Aibou.ShaderToy.Compiler;
using Avalonia;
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

public sealed class ToyApp : Application, IDisposable
{
    private readonly RhiPresenter _presenter = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private IRHIDevice _device;
    private readonly Func<IRHIDevice> _createDevice;
    private readonly IShaderCompiler _compiler;
    private Playback _source;
    private readonly EditQueue<Candidate> _edits;
    private sealed record Candidate(PreparedShader Prepared, LiveShader? Shader)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000",
            Justification = "Ownership passes to Playback on publication; discarded or failed candidates release the shader.")]
        public static Candidate Create(IRHIDevice device, PreparedShader prepared) =>
            new(prepared, prepared.Document.Success ? new LiveShader(device, prepared) : null);
    }
    private PreparedShader? _lastGood;
    private TextEditor _editor = null!;
    private nint _handle;
    private readonly StackPanel _parameters = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private TextBlock _status = null!;
    private readonly RhiViewport _viewport = new();
    private readonly Canvas _points = new();
    private readonly Dictionary<string, float[]> _values = new(StringComparer.Ordinal);
    private string SerializeDocument() => new ShaderDocument(_editor.Text, _values).Save();
    private readonly FrameChart _chart = new() { IsVisible = false };
    private long _edited;
    private long _published;
    private long _frames;
    private long _allocated;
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
    private string? _original;

    public ToyApp(Func<IRHIDevice> createDevice, IShaderCompiler compiler)
    {
        _createDevice = createDevice;
        _device = createDevice();
        _compiler = compiler;
        _source = new Playback(_device);
        _edits = new(PrepareAsync, Publish, ex => Error(ex.Message), TimeSpan.FromMilliseconds(180),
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
            if (_lastGood is { } previous)
            {
                Publish(Candidate.Create(_device, previous));
            }
            _edits.Submit(_editor.Text);
            _viewport.InvalidateVisual();
        }
        catch (Exception error)
        {
            Error("GPU recovery failed: " + error.Message);
        }
    }

    private async Task<Candidate> PrepareAsync(string text, CancellationToken cancellation)
    {
        _compileStart = Stopwatch.GetTimestamp();
        var target = _device.ShaderTarget;
        var result = await Translation.CompileAsync(text, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var prepared = await Task.Run(() => PreparedShader.Prepare(result, _compiler, target, cancellation), cancellation);
        cancellation.ThrowIfCancellationRequested();
        Candidate? candidate = null;
        try
        {
            if (prepared.Document.Success && ValidatePipelines is { } validate)
            {
                await validate(() => candidate = Candidate.Create(_device, prepared));
            }
            return candidate ?? Candidate.Create(_device, prepared);
        }
        catch
        {
            candidate?.Shader?.Dispose();
            throw;
        }
    }

    private void Error(string message)
    {
        _status.Text = message;
        _status.Foreground = Brush.Parse("#FF9595");
        Console.WriteLine($"Compile failed: {message}");
    }

    private void Publish(Candidate candidate)
    {
        var prepared = candidate.Prepared;
        if (prepared.Document.Problems is [var problem, ..])
        {
            Error($"{problem.Line}:{problem.Column}  {problem.Id}  {problem.Message}");
            return;
        }
        var shader = candidate.Shader!;
        _lastGood = prepared;
        _source.Publish(shader);
        _published = _edited;
        _frames = 0;
        _status.Text = $"Live  /  {_device.BackendName}  /  {prepared.Document.Entries.Length - 1} passes";
        _status.Foreground = Brush.Parse("#78E9D3");
        Console.WriteLine($"Compiled revision {_edits.Revision} in {Stopwatch.GetElapsedTime(_compileStart).TotalMilliseconds:F2} ms");
        _parameters.Children.Clear();
        _points.Children.Clear();
        foreach (var parameter in shader.Document.Parameters)
        {
            if (_values.TryGetValue(parameter.Name, out var remembered) && remembered.Length == parameter.Initial.Length)
            {
                for (int i = 0; i < remembered.Length; i++)
                {
                    shader.Value(parameter)[i] = Math.Clamp(remembered[i], parameter.Minimum, parameter.Maximum);
                }
            }
            void Changed()
            {
                _values[parameter.Name] = shader.Value(parameter).ToArray();
                StoreSource?.Invoke(SerializeDocument());
                _source.Invalidate();
            }
            _parameters.Children.Add(Label(parameter.Name, "#CDD6F8", 13));
            if (parameter.Kind == ParameterKind.Point)
            {
                var handle = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(2),
                    Background = Brush.Parse("#802B4564")
                };
                ToolTip.SetTip(handle, parameter.Name);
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
                check.IsCheckedChanged += (_, _) =>
                {
                    shader.Value(parameter)[0] = check.IsChecked == true ? 1 : 0;
                    Changed();
                };
                _parameters.Children.Add(check);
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
                    Width = parameter.Kind == ParameterKind.Colour ? 62 : 100
                };
                if (parameter.Kind == ParameterKind.Colour)
                {
                    ToolTip.SetTip(slider, "RGBA"[i].ToString());
                    slider.Foreground = i switch { 0 => Brushes.IndianRed, 1 => Brushes.LightGreen, 2 => Brushes.LightBlue, _ => Brushes.White };
                }
                slider.ValueChanged += (_, _) =>
                {
                    shader.Value(parameter)[component] = (float)slider.Value;
                    Changed();
                };
                _parameters.Children.Add(slider);
            }
        }
        PositionPoints();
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
                Width = 1060,
                Height = 600,
                MinWidth = 640,
                MinHeight = 380,
                Content = content
            };
            handle = _window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Missing native window.");
            desktop.MainWindow = _window;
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

    private void Tick(object? sender, EventArgs args)
    {
        if (_window is null || (_window.IsVisible && _window.WindowState != WindowState.Minimized))
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            if (!_presenter.Animate())
            {
                return;
            }
            _animationBytes += GC.GetAllocatedBytesForCurrentThread() - before;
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
            if (!_captured && CapturePath is { } path && (!VerifyLive || _verification == 4) && _frames >= 12)
            {
                _captured = true;
                using var output = File.Create(path);
                _presenter.SaveWindowPng(output);
                Console.WriteLine("Captured " + path);
                Dispatcher.UIThread.Post(() => _window?.Close());
            }
            if (++_frames == 60)
            {
                _allocated = GC.GetAllocatedBytesForCurrentThread();
                _animationBytes = 0;
            }
            else if (_frames == 180)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread() - _allocated;
                Console.WriteLine($"UI thread steady-state: {bytes / 120.0:F2} B/frame; Animate: {_animationBytes / 120.0:F2} B/frame (120 frames)");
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
                static Float4 BufferA(Float2 uv) { return A.SampleLevel(Linear, uv, 0f) * 0.5f + new Float4(0.5f, 0f, 0f, 0.5f); }
                static Float4 BufferB(Float2 uv) { return A.SampleLevel(Linear, uv, 0f); }
                static Float4 BufferC(Float2 uv) { return B.SampleLevel(Linear, uv, 0f); }
                static Float4 BufferD(Float2 uv) { return C.SampleLevel(Linear, uv, 0f); }
                static Float4 Image(Float2 uv) { return D.SampleLevel(Linear, uv, 0f); }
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
            Console.WriteLine($"Feedback pixel: red={red}");
            _verification++;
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
    }

    private Control CreateContent()
    {
        var root = new Grid
        {
            RowDefinitions = new("48,*,44,34"),
            ColumnDefinitions = new("44*,56*"),
            Background = Brush.Parse("#101423")
        };
        using var stream = typeof(ToyApp).Assembly.GetManifestResourceStream("Aurora.cs")!;
        using var reader = new StreamReader(stream);
        var editor = _editor = new TextEditor
        {
            FontFamily = new FontFamily("JetBrains Mono"),
            FontSize = 13,
            Foreground = Brush.Parse("#CCDBFF"),
            Background = Brush.Parse("#151B2C"),
            ShowLineNumbers = true,
            Padding = new Thickness(12, 18),
            Text = reader.ReadToEnd()
        };
        if (RestoreSource?.Invoke() is { } saved)
        {
            RestoreDocument(ShaderDocument.Load(saved));
        }
        void RestoreDocument(ShaderDocument document)
        {
            _values.Clear();
            foreach (var value in document.Values)
            {
                _values.Add(value.Key, value.Value);
            }
            editor.Text = document.Source;
        }
        void Submit()
        {
            _edited = Stopwatch.GetTimestamp();
            _status.Text = "Compiling…";
            StoreSource?.Invoke(SerializeDocument());
            _edits.Submit(editor.Text);
        }
        editor.TextChanged += (_, _) => Submit();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        void ActionButton(string text, Action<Button> action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action(button);
            actions.Children.Add(button);
        }
        ActionButton("Pause", button =>
        {
            _source.Paused = !_source.Paused;
            button.Content = _source.Paused ? "Play" : "Pause";
        });
        ActionButton("Step", _ =>
        {
            _source.Step();
            ((Button)actions.Children[0]).Content = "Play";
        });
        ActionButton("Reset", _ => _source.Seek(0));
        ActionButton("Speed", button =>
        {
            _source.Speed = _source.Speed >= 2 ? 0.25f : _source.Speed * 2;
            button.Content = $"{_source.Speed}×";
        });
        ActionButton("Scale", button =>
        {
            _presenter.ResolutionScale = _presenter.ResolutionScale <= 0.25 ? 1 : _presenter.ResolutionScale / 2;
            button.Content = $"{_presenter.ResolutionScale:P0}";
            _viewport.InvalidateVisual();
        });
        var scrub = new Slider { Minimum = 0, Maximum = 120, Width = 100 };
        scrub.ValueChanged += (_, _) => _source.Seek(scrub.Value);
        actions.Children.Add(scrub);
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
        ActionButton("Open", button => _ = DocumentAsync(save: false));
        ActionButton("Save", button => _ = DocumentAsync(save: true));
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
        var toolbar = new DockPanel { Margin = new Thickness(8, 0) };
        toolbar.Children.Add(Label("AIBOU  /  ShaderToy    ", "#A9F3EC", 17));
        toolbar.Children.Add(new ScrollViewer
        {
            Content = actions,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        Grid.SetColumnSpan(toolbar, 2);
        Add(toolbar, 0, 0);
        Add(editor, 1, 0);
        Add(_viewport, 1, 1);
        _points.SizeChanged += (_, _) => PositionPoints();
        Add(_points, 1, 1);
        Add(_chart, 1, 1);
        var controls = new ScrollViewer
        {
            Content = _parameters,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumnSpan(controls, 2);
        Add(controls, 2, 0);
        _status = Label("Starting…", "#78E9D3", 13);
        Grid.SetColumnSpan(_status, 2);
        Add(_status, 3, 0);
        root.Loaded += (_, _) =>
        {
            Submit();
            editor.TextArea.Focus();
            if (VerifyEditor)
            {
                Dispatcher.UIThread.Post(() => VerifyEditing(editor), DispatcherPriority.Background);
            }
        };
        return root;

        async Task DocumentAsync(bool save)
        {
            try
            {
                var storage = TopLevel.GetTopLevel(_viewport)!.StorageProvider;
                var type = new FilePickerFileType("ShaderToy") { Patterns = ["*.aiboushader"] };
                if (save)
                {
                    using var file = await storage.SaveFilePickerAsync(new()
                    {
                        SuggestedFileName = "shader.aiboushader",
                        DefaultExtension = "aiboushader",
                        FileTypeChoices = [type]
                    });
                    if (file is not null)
                    {
                        await using var output = await file.OpenWriteAsync();
                        if (output.CanSeek)
                        {
                            output.SetLength(0);
                        }
                        await using var writer = new StreamWriter(output);
                        await writer.WriteAsync(SerializeDocument());
                    }
                }
                else
                {
                    var files = await storage.OpenFilePickerAsync(new() { AllowMultiple = false, FileTypeFilter = [type] });
                    if (files.Count != 0)
                    {
                        using var file = files[0];
                        await using var input = await file.OpenReadAsync();
                        using var document = new StreamReader(input);
                        RestoreDocument(ShaderDocument.Load(await document.ReadToEndAsync()));
                        Submit();
                    }
                }
            }
            catch (Exception error)
            {
                Error("Document: " + error.Message);
            }
        }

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
        void Add(Control control, int row, int column)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            if (control is TextBlock)
            {
                control.Margin = new Thickness(20, 0);
            }
            root.Children.Add(control);
        }
    }

    private static void VerifyEditing(TextEditor editor)
    {
        const string suffix = "  // edited";
        string original = editor.Text;
        editor.CaretOffset = original.Length;
        editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = suffix });
        if (editor.Text != original + suffix || !editor.Undo() || editor.Text != original ||
            !editor.Redo() || editor.Text != original + suffix)
        {
            throw new InvalidOperationException("AvaloniaEdit text input, undo or redo failed.");
        }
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
            _disposed = true;
            _timer.Stop();
            _ = _edits.DisposeAsync().AsTask();
            _presenter.Dispose();
            _source.Dispose();
            _device.Dispose();
        }
    }
}
