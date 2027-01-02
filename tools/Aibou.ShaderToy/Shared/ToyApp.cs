using System.Diagnostics;
using Aibou.Avalonia.Rhi;
using Aibou.RHI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using AvaloniaEdit;

namespace Aibou.ShaderToy;

public sealed class ToyApp : Application, IDisposable
{
    private readonly RhiPresenter _presenter = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly IRHIDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly AuroraSource _source;
    private Window? _window;
    private bool _disposed;
    private bool _reported;
    public event Action<nint>? Attaching;
    public bool VerifyEditor { get; init; }

    public ToyApp(IRHIDevice device, IShaderCompiler compiler)
    {
        _device = device;
        _compiler = compiler;
        _source = new AuroraSource(device, compiler);
        _timer.Tick += Tick;
    }

    public AppBuilder Build() => AppBuilder.Configure(() => this)
        .UseAibou(_presenter, static () => AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Regular.ttf")));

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
                Width = 1060, Height = 600, MinWidth = 640, MinHeight = 380,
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
        _presenter.Attach(_device, _compiler, handle, _source);
        _timer.Start();
        base.OnFrameworkInitializationCompleted();
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (_window is null || (_window.IsVisible && _window.WindowState != WindowState.Minimized))
        {
            if (_presenter.Animate() && !_reported)
            {
                _reported = true;
                Console.WriteLine($"GPU: {_device.Capabilities.AdapterName}");
                ReportModules();
            }
        }
    }

    private static TextBlock Label(string text, string color, double size) =>
        new() { Text = text, Foreground = Brush.Parse(color), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    private Control CreateContent()
    {
        var root = new Grid
        {
            RowDefinitions = new("62,*,42"),
            ColumnDefinitions = new("44*,56*"),
            Background = Brush.Parse("#101423")
        };
        var editor = new TextEditor
        {
            FontFamily = FontFamily.Default,
            FontSize = 16,
            Foreground = Brush.Parse("#CCDBFF"),
            Background = Brush.Parse("#151B2C"),
            ShowLineNumbers = true,
            Padding = new Thickness(12, 18),
            Text = """
                // Aurora.cs   —   fragment study

                float phase = 4f * x + t + k * 2.6f;
                float wave = 0.19f * Sin(phase)
                     + 0.09f * Cos(7f * x - t + k)
                     + 0.18f * (k - 0.5f);

                float d = Abs(y - wave);
                float glow = 0.0012f / (0.002f + d)
                          + 0.002f / (0.04f + d);

                // Editable scratch buffer.
                // Rendering a compiled C# shader.
                """
        };
        var viewport = new RhiViewport();
        var popup = new Popup
        {
            PlacementTarget = viewport,
            Placement = PlacementMode.Center,
            IsLightDismissEnabled = false,
            Child = new Border
            {
                Background = Brush.Parse("#E81A2136"),
                BorderBrush = Brush.Parse("#778AC5"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 14),
                Child = Label("Aurora    /    RHI texture", "#E7EEFF", 16)
            }
        };
        Add(Label("AIBOU    /    ShaderToy", "#A9F3EC", 21), 0, 0);
        Add(Label("01     Aurora", "#CDD6F8", 17), 0, 1);
        Add(editor, 1, 0);
        Add(viewport, 1, 1);
        Add(popup, 1, 1);
        Add(Label("C#     /     AvaloniaEdit", "#98A8C9", 13), 2, 0);
        Add(Label("LIVE      •      " + _device.BackendName, "#78E9D3", 13), 2, 1);
        root.Loaded += (_, _) =>
        {
            popup.IsOpen = true;
            editor.TextArea.Focus();
            if (VerifyEditor)
            {
                Dispatcher.UIThread.Post(() => VerifyEditing(editor), DispatcherPriority.Background);
            }
        };
        return root;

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
            _presenter.Dispose();
            _source.Dispose();
        }
    }
}
