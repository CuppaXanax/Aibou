using System.Diagnostics;
using Aibou.ShaderToy.Compiler;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;

namespace Aibou.ShaderToy;

public sealed partial class ToyApp
{
    private sealed class Tab(SavedTab state)
    {
        public SavedTab State = state;
        public readonly TextDocument Text = new(ShaderDocument.Load(state.Document).Source);
        public int Caret;
    }

    private readonly Grid _root = new() { RowDefinitions = new("52,40,*,5,72,32"), ColumnDefinitions = new("47*,5,53*") };
    private readonly Panel _shell = new();
    private readonly StackPanel _tabs = Row();
    private readonly List<Button> _views = [];
    private readonly StackPanel _problems = new();
    private readonly List<Tab> _documents = [];
    private readonly List<string> _recent = [];
    private readonly List<GalleryItem> _gallery = GalleryItem.Load();
    private readonly List<(string Name, Action Run)> _commands = [];
    private readonly List<Bitmap> _thumbnails = [];
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private ShaderDocument _metadata = new("", []);
    private Tab _active = null!;
    private bool _loading;
    private bool _light;
    private bool _session;
    private Border? _overlay;
    private IBrush Accent => Brush.Parse(_light ? "#07685D" : "#73E9CC");
    private IBrush Surface => Brush.Parse(_light ? "#FFFFFF" : "#161C29");
    private IBrush Ink => Brush.Parse(_light ? "#1B2B42" : "#DCE5F6");

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
    private static ScrollViewer Horizontal(Control content) => new()
    {
        Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    private static Button Tool(string name, Action<Button> click)
    {
        var button = new Button
        {
            Content = name, FontSize = 13, Padding = new Thickness(9, 5), CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click(button);
        return button;
    }

    private void SelectView()
    {
        for (int i = 0; i < _views.Count; i++)
        {
            _views[i].Background = _sourceView == i ? Accent : Surface;
            _views[i].Foreground = _sourceView == i ? Surface : Ink;
        }
    }

    private void Place(Control control, int row, int column = 0, int span = 3)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, span);
        _root.Children.Add(control);
    }

    private void BuildShell(StackPanel playback)
    {
        _session = !(VerifyEditor || VerifyLive || VerifyRecovery || CapturePath is not null || Launch.Showcase is not null);
        var state = _session ? Workspace.Load(RestoreSource) : null;
        _light = Launch.Light ?? state?.Light ?? false;
        if (state is not null)
        {
            _documents.AddRange(state.Tabs.Select(static t => new Tab(t)));
            _recent.AddRange(state.Recent ?? []);
            _quarantined.UnionWith(state.Quarantined ?? []);
            double split = Math.Clamp(state.Split, 0.2, 0.8);
            _root.ColumnDefinitions[0].Width = new GridLength(split, GridUnitType.Star);
            _root.ColumnDefinitions[2].Width = new GridLength(1 - split, GridUnitType.Star);
            _root.RowDefinitions[4].Height = new GridLength(Math.Clamp(state.Inspector, 58, 260));
        }
        else
        {
            var item = _gallery[0];
            if (Launch.Showcase is { } requested)
            {
                var name = requested.Replace('/', '\\');
                item = _gallery.SingleOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? _gallery.SingleOrDefault(g => g.Name.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException("Unknown showcase: " + requested);
            }
            _documents.Add(new(new(item.Document.Title!, null, item.Document.Save(), false)));
        }
        _root.ColumnDefinitions[0].MinWidth = 230;
        _root.ColumnDefinitions[2].MinWidth = 240;
        _root.RowDefinitions[2].MinHeight = 160;
        _root.RowDefinitions[4].MinHeight = 54;
        var header = Row();
        header.Margin = new Thickness(14, 0);
        var brand = new TextBlock { Text = "AIBOU   /   ShaderToy", FontSize = 17, FontWeight = FontWeight.Bold,
            Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(brand);
        var shortcuts = new Dictionary<(KeyModifiers, Key), Action>();
        void Command(string name, Action action, string? shortcut = null, bool visible = true)
        {
            string label = shortcut is null ? name : $"{name}     {shortcut}";
            _commands.Add((label, action));
            if (shortcut is not null)
            {
                var gesture = KeyGesture.Parse(shortcut);
                shortcuts[(gesture.KeyModifiers, gesture.Key)] = action;
            }
            if (visible)
            {
                var button = Tool(name, _ => action());
                if (name is "C#" or "HLSL" or "WGSL")
                {
                    _views.Add(button);
                }
                ToolTip.SetTip(button, label);
                header.Children.Add(button);
            }
        }
        Command("New", () => OpenTab(_gallery.First(g => g.Name == "Templates\\Coordinates").Document with
        {
            Title = null, Description = null, Tags = []
        }, "Untitled", null), "Ctrl+N");
        Command("Open", () => _ = FileAsync(false), "Ctrl+O");
        Command("Save", () => _ = FileAsync(true), "Ctrl+S");
        Command("Save as", () => _ = FileAsync(true, true), "Ctrl+Shift+S");
        Command("Gallery", () => Palette(true), "Ctrl+G");
        Command("Commands", () => Palette(false), "Ctrl+Shift+P");
        Command("Close tab", CloseTab, "Ctrl+W", false);
        Command("Next tab", () => Activate(_documents[(_documents.IndexOf(_active) + 1) % _documents.Count]), "Ctrl+Tab", false);
        Command("Find", () => Find(false), "Ctrl+F", false);
        Command("Replace", () => Find(true), "Ctrl+H", false);
        Command("Complete", () => _ = CompleteAsync(), "Ctrl+Space", false);
        Command("C#", () => SourceView(0));
        Command("HLSL", () => SourceView(1));
        Command("WGSL", () => SourceView(2));
        var caption = new TextBlock { Text = "PARAMETERS", FontSize = 11, FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 18, 0) };
        var inspector = new DockPanel();
        Command("Theme", () => { _light = !_light; Theme(); ScheduleSave(); }, "Ctrl+Shift+T");
        if (SwitchBackend is { } restart)
        {
            Command(_device.BackendName + "  /  Switch", () =>
            {
                SaveWorkspace();
                restart();
                _window?.Close();
            });
        }
        foreach (var button in playback.Children.OfType<Button>())
        {
            _commands.Add(("Viewport: " + button.Content, () => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
        }
        Place(header, 0);
        var strip = new DockPanel();
        _tabs.Margin = new Thickness(14, 0, 8, 0);
        playback.Margin = new Thickness(4, 0, 14, 0);
        DockPanel.SetDock(playback, Dock.Right);
        strip.Children.Add(playback);
        strip.Children.Add(Horizontal(_tabs));
        Place(strip, 1);
        var code = new Grid { RowDefinitions = new("*,Auto") };
        _generated = new() { IsReadOnly = true, IsVisible = false, ShowLineNumbers = true,
            FontFamily = _editor.FontFamily, FontSize = 13, Padding = new Thickness(8, 12) };
        code.Children.Add(_editor);
        code.Children.Add(_generated);
        var issues = new ScrollViewer { Content = _problems, MaxHeight = 140 };
        Grid.SetRow(issues, 1);
        code.Children.Add(issues);
        Place(code, 2, 0, 1);
        var vertical = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var horizontal = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Stretch };
        AutomationProperties.SetName(vertical, "Resize editor");
        AutomationProperties.SetName(horizontal, "Resize parameters");
        Place(vertical, 2, 1, 1);
        Place(horizontal, 3);
        Place(_viewport, 2, 2, 1);
        Place(_points, 2, 2, 1);
        Place(_chart, 2, 2, 1);
        inspector.Children.Add(caption);
        inspector.Children.Add(new ScrollViewer { Content = _parameters, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Place(inspector, 4);
        _status.Margin = new Thickness(14, 0);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        Place(_status, 5);
        _shell.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape && _overlay is not null)
            {
                Dismiss();
                args.Handled = true;
            }
            else if (shortcuts.TryGetValue((args.KeyModifiers, args.Key), out var action))
            {
                args.Handled = true;
                Dismiss();
                action();
            }
        }, RoutingStrategies.Tunnel);
        _autosave.Tick += (_, _) => SaveWorkspace();
        _root.SizeChanged += (_, _) =>
        {
            double width = _root.Bounds.Width;
            bool compact = width < 1040;
            brand.IsVisible = !compact;
            caption.IsVisible = !compact;
            _editor.WordWrap = _generated.WordWrap = compact;
            foreach (var button in header.Children.OfType<Button>())
            {
                button.IsVisible = width >= 850 || (button.Content is not "Save as" &&
                    button.Content?.ToString()?.EndsWith("Switch", StringComparison.Ordinal) != true);
                button.Padding = compact ? new Thickness(6, 4) : new Thickness(9, 5);
            }
            foreach (var button in playback.Children.OfType<Button>())
            {
                button.IsVisible = width >= 850 || button.Content is not ("Stats" or "Image" or "Full");
                button.Padding = compact ? new Thickness(5, 4) : new Thickness(9, 5);
            }
            _root.RowDefinitions[4].MaxHeight = Math.Max(54, _root.Bounds.Height - 300);
            ScheduleSave();
        };
        vertical.DragCompleted += (_, _) => ScheduleSave();
        horizontal.DragCompleted += (_, _) => ScheduleSave();
        Activate(_documents[state?.Active ?? 0], initial: true);
        ConfigureEditor();
        Theme();
        void Theme()
        {
            RequestedThemeVariant = _light ? ThemeVariant.Light : ThemeVariant.Dark;
            _root.Background = Brush.Parse(_light ? "#EAF0F6" : "#0D121E");
            inspector.Background = _editor.Background = _generated.Background = Surface;
            _editor.Foreground = _generated.Foreground = Ink;
            _status.Foreground = caption.Foreground = brand.Foreground = Accent;
            _displaySecond = -1;
            foreach (var button in header.Children.OfType<Button>())
            {
                bool primary = button.Content is "Gallery";
                button.Background = primary ? Accent : Surface;
                button.Foreground = primary ? Surface : Ink;
            }
            foreach (var button in playback.Children.OfType<Button>())
            {
                button.Background = Surface;
                button.Foreground = Ink;
            }
            _editor.TextArea.TextView.Redraw();
            SelectView();
            RefreshTabs();
        }
    }

    private void Submit()
    {
        if (_quarantined.Contains(_editor.Text))
        {
            Quarantine(_editor.Text);
            return;
        }
        _edited = Stopwatch.GetTimestamp();
        _showLive = false;
        _status.Text = "Compiling…";
        _edits.Submit(_editor.Text);
    }

    private void Edited()
    {
        if (!_active.State.Dirty)
        {
            _active.State = _active.State with { Dirty = true };
            RefreshTabs();
        }
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        if (_session && !_disposed)
        {
            _autosave.Stop();
            _autosave.Start();
        }
    }

    private void Snapshot()
    {
        _active.Caret = _editor.CaretOffset;
        _active.State = _active.State with { Document = SerializeDocument() };
    }

    private void SaveWorkspace()
    {
        _autosave.Stop();
        if (!_session || _active is null)
        {
            return;
        }
        Snapshot();
        var state = new Workspace(_documents.Select(static t => t.State).ToArray(), _documents.IndexOf(_active),
            [.. _recent], _light, _root.ColumnDefinitions[0].ActualWidth / Math.Max(1, _root.Bounds.Width),
            _root.RowDefinitions[4].ActualHeight, [.. _quarantined]);
        try
        {
            state.Save(StoreSource);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error("Autosave: " + error.Message);
        }
    }

    private void RefreshTabs()
    {
        _tabs.Children.Clear();
        foreach (var tab in _documents)
        {
            var button = Tool(tab.State.Name + (tab.State.Dirty ? "  •" : ""), _ => Activate(tab));
            button.Background = tab == _active ? Accent : Brushes.Transparent;
            button.Foreground = tab == _active ? Surface : Ink;
            button.MaxWidth = 180;
            _tabs.Children.Add(button);
            if (tab == _active)
            {
                var close = Tool("×", _ => CloseTab());
                AutomationProperties.SetName(close, "Close tab");
                _tabs.Children.Add(close);
            }
        }
    }

    private void Activate(Tab tab, bool initial = false)
    {
        if (!initial)
        {
            Snapshot();
            SourceView(0);
            _problems.Children.Clear();
            _parameters.Children.Clear();
            _points.Children.Clear();
        }
        _active = tab;
        _metadata = ShaderDocument.Load(tab.State.Document);
        _values.Clear();
        foreach (var value in _metadata.Values)
        {
            _values.Add(value.Key, value.Value);
        }
        _loading = true;
        DetachFolding();
        _editor.Document = tab.Text;
        _editor.CaretOffset = tab.Caret;
        _loading = false;
        RefreshTabs();
        if (!initial)
        {
            RefreshEditor();
            Submit();
            _editor.Focus();
            ScheduleSave();
        }
    }

    private void OpenTab(ShaderDocument document, string name, string? path)
    {
        var tab = new Tab(new(name, path, document.Save(), false));
        _documents.Add(tab);
        Activate(tab);
    }

    private void CloseTab()
    {
        void Remove()
        {
            Dismiss();
            int current = _documents.IndexOf(_active);
            _documents.RemoveAt(current);
            if (_documents.Count == 0)
            {
                OpenTab(_gallery[0].Document, "Aurora", null);
            }
            else
            {
                Activate(_documents[Math.Min(current, _documents.Count - 1)]);
            }
        }
        if (!_active.State.Dirty)
        {
            Remove();
            return;
        }
        var row = Row();
        row.Children.Add(new TextBlock { Text = "Discard unsaved changes?", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Tool("Discard", _ => Remove()));
        row.Children.Add(Tool("Cancel", _ => Dismiss()));
        Overlay(row);
    }

    private async Task FileAsync(bool save, bool saveAs = false, string? recent = null)
    {
        var tab = _active;
        Snapshot();
        var state = tab.State;
        try
        {
            var storage = TopLevel.GetTopLevel(_viewport)!.StorageProvider;
            var type = new FilePickerFileType("ShaderToy") { Patterns = ["*.aiboushader"] };
            string? path = save && !saveAs ? state.Path : recent;
            IStorageFile? selected;
            if (path is not null)
            {
                selected = await storage.TryGetFileFromPathAsync(new Uri(path)) ?? throw new FileNotFoundException(path);
            }
            else if (save)
            {
                selected = await storage.SaveFilePickerAsync(new()
                {
                    SuggestedFileName = state.Name + ".aiboushader", DefaultExtension = "aiboushader", FileTypeChoices = [type]
                });
            }
            else
            {
                selected = (await storage.OpenFilePickerAsync(new() { FileTypeFilter = [type] })).FirstOrDefault();
            }
            if (selected is null)
            {
                return;
            }
            using var file = selected;
            path = OperatingSystem.IsBrowser() ? null : file.TryGetLocalPath();
            string name = Path.GetFileNameWithoutExtension(file.Name);
            if (save)
            {
                await using (var output = await file.OpenWriteAsync())
                {
                    if (output.CanSeek)
                    {
                        output.SetLength(0);
                    }
                    await using var writer = new StreamWriter(output);
                    await writer.WriteAsync(state.Document);
                }
                Snapshot();
                tab.State = tab.State with { Name = name, Path = path, Dirty = tab.State.Document != state.Document };
                RefreshTabs();
            }
            else
            {
                await using var input = await file.OpenReadAsync();
                using var reader = new StreamReader(input);
                OpenTab(ShaderDocument.Load(await reader.ReadToEndAsync()), name, path);
            }
            if (path is not null)
            {
                _recent.Remove(path);
                _recent.Insert(0, path);
                if (_recent.Count > 10)
                {
                    _recent.RemoveAt(10);
                }
            }
            ScheduleSave();
        }
        catch (Exception error)
        {
            Error("Document: " + error.Message);
        }
    }

    private void Dismiss()
    {
        if (_overlay is not null)
        {
            _shell.Children.Remove(_overlay);
            _overlay = null;
            foreach (var image in _thumbnails)
            {
                image.Dispose();
            }
            _thumbnails.Clear();
            _editor.Focus();
        }
    }

    private void Overlay(Control content)
    {
        Dismiss();
        _overlay = new Border
        {
            Child = content, Padding = new Thickness(14), Margin = new Thickness(20, 52, 20, 12),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = Accent,
            Background = Surface, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 620
        };
        _shell.Children.Add(_overlay);
    }

    private void Palette(bool gallery)
    {
        var panel = new DockPanel();
        var search = new TextBox { PlaceholderText = gallery ? "Search gallery by name, description or tag" : "Commands and recent files",
            Background = Surface, Foreground = Ink, BorderBrush = Accent, CaretBrush = Accent, CornerRadius = new CornerRadius(6) };
        foreach (string state in new[] { "", "Focused", "PointerOver" })
        {
            search.Resources["TextControlBackground" + state] = Surface;
            search.Resources["TextControlForeground" + state] = Ink;
            search.Resources["TextControlBorderBrush" + state] = Accent;
            search.Resources["TextControlPlaceholderForeground" + state] = Ink;
        }
        AutomationProperties.SetName(search, gallery ? "Search gallery" : "Search commands");
        DockPanel.SetDock(search, Dock.Top);
        panel.Children.Add(search);
        Panel results = gallery ? new WrapPanel() : new StackPanel { Spacing = 4 };
        results.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(new ScrollViewer { Content = results, MaxHeight = gallery ? 530 : 430,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var choices = new List<(string Search, Button Button, Action Run)>();
        void Add(string name, Action run, GalleryItem? item = null)
        {
            void Execute()
            {
                Dismiss();
                run();
            }
            var button = Tool(name, _ => Execute());
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (item is not null)
            {
                button.Padding = new Thickness(8);
                button.Margin = new Thickness(4);
                button.Width = 204;
                button.Height = 194;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Background = Brush.Parse(_light ? "#ECF2F8" : "#222D40");
                button.Foreground = Ink;
                var line = new StackPanel { Spacing = 4 };
                using var stream = item.OpenThumbnail();
                if (stream is not null)
                {
                    var bitmap = new Bitmap(stream);
                    _thumbnails.Add(bitmap);
                    line.Children.Add(new Image { Height = 106, Source = bitmap, Stretch = Stretch.UniformToFill });
                }
                line.Children.Add(new TextBlock { Text = item.Document.Title, FontWeight = FontWeight.Bold, Foreground = Accent });
                line.Children.Add(new TextBlock { Text = item.Document.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                    MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
                button.Content = line;
            }
            choices.Add((name, button, Execute));
            results.Children.Add(button);
        }
        Overlay(panel);
        if (gallery)
        {
            _overlay!.MaxWidth = 900;
            foreach (var entry in _gallery)
            {
                var doc = entry.Document;
                Add($"{doc.Title}     {string.Join(" · ", doc.Tags)}\n{doc.Description}", () => OpenTab(doc, doc.Title!, null), entry);
            }
        }
        else
        {
            foreach (var command in _commands)
            {
                Add(command.Name, command.Run);
            }
            foreach (string file in _recent)
            {
                Add("Recent   " + file, () => _ = FileAsync(false, recent: file));
            }
        }
        search.TextChanged += (_, _) =>
        {
            foreach (var choice in choices)
            {
                choice.Button.IsVisible = choice.Search.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase);
            }
        };
        search.KeyDown += (_, key) =>
        {
            if (key.Key == Key.Enter)
            {
                key.Handled = true;
                choices.FirstOrDefault(static c => c.Button.IsVisible).Run?.Invoke();
            }
        };
        search.Focus();
    }
}
