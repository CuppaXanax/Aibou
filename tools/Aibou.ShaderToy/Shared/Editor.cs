using Aibou.ShaderToy.Compiler;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using Microsoft.CodeAnalysis.CSharp;

namespace Aibou.ShaderToy;

public sealed partial class ToyApp
{
    private TextEditor _generated = null!;
    private FoldingManager? _folding;
    private readonly Dictionary<int, int> _pairs = [];
    private readonly List<(int Start, int End, int Style)> _tokens = [];
    private ShaderProblem[] _errors = [];
    private int _sourceView;
    private int _bracket = -1;
    private int _partner = -1;
    private int _request;

    private void SourceView(int view)
    {
        _sourceView = view;
        SelectView();
        _editor.IsVisible = view == 0;
        _generated.IsVisible = view != 0;
        if (view != 0)
        {
            var doc = _source.Shader?.Document;
            _generated.Text = (view == 1 ? doc?.Hlsl : doc?.Wgsl) ?? "// Waiting for successful translation";
            _generated.Focus();
        }
        else
        {
            _editor.Focus();
        }
    }

    private void ConfigureEditor()
    {
        AutomationProperties.SetName(_editor, "C# shader editor");
        AutomationProperties.SetName(_generated, "Generated shader source");
        _editor.Options.HighlightCurrentLine = true;
        _editor.Options.ConvertTabsToSpaces = true;
        var view = _editor.TextArea.TextView;
        SteadyCaret(_editor);
        SteadyCaret(_generated);
        var marks = new Marks(this);
        view.LineTransformers.Add(marks);
        view.BackgroundRenderers.Add(marks);
        _editor.TextChanged += (_, _) =>
        {
            if (!_loading)
            {
                _errors = [];
                _problems.Children.Clear();
                Edited();
                RefreshEditor();
                Submit();
            }
        };
        _editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            int cursor = _editor.CaretOffset;
            int start = _pairs.ContainsKey(cursor - 1) ? cursor - 1 : _pairs.ContainsKey(cursor) ? cursor : -1;
            int end = _pairs.GetValueOrDefault(start, -1);
            if (start != _bracket || end != _partner)
            {
                _bracket = start;
                _partner = end;
                view.Redraw();
            }
        };
        _editor.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text == ".")
            {
                _ = CompleteAsync();
            }
        };
        var hover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480) };
        int offset = -1;
        view.PointerMoved += (_, e) =>
        {
            hover.Stop();
            ToolTip.SetIsOpen(view, false);
            var point = _editor.GetPositionFromPoint(e.GetPosition(_editor));
            if (point is { } position)
            {
                offset = _editor.Document.GetOffset(position.Location);
                hover.Start();
            }
        };
        view.PointerExited += (_, _) => { hover.Stop(); offset = -1; ToolTip.SetIsOpen(view, false); };
        hover.Tick += async (_, _) =>
        {
            hover.Stop();
            int at = offset;
            var text = _editor.Text;
            if (at < 0 || at >= text.Length || !Identifier(text[at]))
            {
                return;
            }
            int first = at, last = at + 1;
            while (first > 0 && Identifier(text[first - 1]))
            {
                first--;
            }
            while (last < text.Length && Identifier(text[last]))
            {
                last++;
            }
            string word = text[first..last];
            string? tip = _errors.FirstOrDefault(p => at >= p.Start && at < p.Start + p.Length)?.Message;
            if (tip is null)
            {
                try
                {
                    var symbols = await Task.Run(() => ShaderCompilerService.Lookup(text, last));
                    tip = symbols.FirstOrDefault(s => SymbolName(s) == word);
                }
                catch (Exception error)
                {
                    Console.WriteLine("Hover: " + error.Message);
                }
            }
            if (tip is not null && at == offset && _editor.Text == text)
            {
                ToolTip.SetTip(view, tip);
                ToolTip.SetIsOpen(view, true);
            }
        };
        RefreshEditor();
    }

    private static void SteadyCaret(TextEditor editor)
    {
        // AvaloniaEdit's blink timer invalidates both UI recordings twice a second.
        // Keep the editor's real caret for navigation and IME, painting its position
        // in the retained text view only when the position or focus changes.
        var area = editor.TextArea;
        var view = area.TextView;
        view.BackgroundRenderers.Add(new CursorRenderer(editor));
        area.GotFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            area.Caret.Hide();
            view.InvalidateLayer(KnownLayer.Selection);
        });
        area.LostFocus += (_, _) => view.InvalidateLayer(KnownLayer.Selection);
        area.Caret.PositionChanged += (_, _) => view.InvalidateLayer(KnownLayer.Selection);
    }

    private sealed class CursorRenderer(TextEditor editor) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Selection;
        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (editor.TextArea.IsKeyboardFocusWithin && textView.VisualLinesValid)
            {
                var bounds = editor.TextArea.Caret.CalculateCaretRectangle();
                if (bounds.Height > 0)
                {
                    drawingContext.FillRectangle(editor.Foreground!, new Rect(bounds.X - textView.ScrollOffset.X,
                        bounds.Y - textView.ScrollOffset.Y, 1.5, bounds.Height));
                }
            }
        }
    }

    private void DetachFolding()
    {
        if (_folding is not null)
        {
            FoldingManager.Uninstall(_folding);
            _folding = null;
        }
    }

    private void RefreshEditor()
    {
        _request++;
        _folding ??= FoldingManager.Install(_editor.TextArea);
        _pairs.Clear();
        _tokens.Clear();
        var stack = new Stack<(char Symbol, int Offset)>();
        var folds = new List<NewFolding>();
        string source = _editor.Text;
        foreach (var token in SyntaxFactory.ParseTokens(source))
        {
            foreach (var trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
            {
                if (trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia)
                {
                    _tokens.Add((trivia.SpanStart, trivia.Span.End, 0));
                }
            }
            if (token.Text.Length == 1)
            {
                char c = token.Text[0];
                if ("({[".Contains(c))
                {
                    stack.Push((c, token.SpanStart));
                }
                else if (stack.TryPeek(out var open) && ")}]".IndexOf(c) == "({[".IndexOf(open.Symbol))
                {
                    stack.Pop();
                    _pairs[open.Offset] = token.SpanStart;
                    _pairs[token.SpanStart] = open.Offset;
                    if (c == '}' && source.AsSpan(open.Offset, token.SpanStart - open.Offset).Contains('\n'))
                    {
                        folds.Add(new NewFolding(open.Offset, token.Span.End));
                    }
                }
            }
            int style = SyntaxFacts.IsKeywordKind(token.Kind()) ? 1 :
                token.Kind() is SyntaxKind.NumericLiteralToken or SyntaxKind.StringLiteralToken ? 2 :
                token.RawKind == (int)SyntaxKind.IdentifierToken && char.IsUpper(token.Text[0]) ? 3 : -1;
            if (style >= 0)
            {
                _tokens.Add((token.SpanStart, token.Span.End, style));
            }
        }
        _folding.UpdateFoldings(folds.OrderBy(static f => f.StartOffset), -1);
        _editor.TextArea.TextView.Redraw();
    }

    private void ShowProblems(ShaderCompilation result)
    {
        _errors = result.Problems;
        _problems.Children.Clear();
        foreach (var issue in _errors)
        {
            var button = Tool($"{issue.Line}:{issue.Column}   {issue.Id}   {issue.Message}", _ =>
            {
                SourceView(0);
                _editor.Select(issue.Start, issue.Length);
                _editor.ScrollTo(issue.Line, issue.Column);
            });
            button.Foreground = _light ? Brushes.DarkRed : Brushes.Salmon;
            ToolTip.SetTip(button, issue.Message);
            _problems.Children.Add(button);
        }
        if (_sourceView != 0 && result.Success)
        {
            _generated.Text = _sourceView == 1 ? result.Hlsl : result.Wgsl;
        }
        _editor.TextArea.TextView.Redraw();
    }

    private sealed class Marks(ToyApp app) : DocumentColorizingTransformer, IBackgroundRenderer
    {
        private static readonly IBrush[] Dark = [Brush.Parse("#8699B5"), Brush.Parse("#CE9BFF"), Brush.Parse("#FFBE87"), Brush.Parse("#69DDCE")];
        private static readonly IBrush[] Light = [Brush.Parse("#4C6A63"), Brush.Parse("#7728AB"), Brush.Parse("#AB490D"), Brush.Parse("#006D7C")];
        private static readonly Pen ErrorPen = new(Brushes.IndianRed, 1.5);
        public KnownLayer Layer => KnownLayer.Selection;
        protected override void ColorizeLine(DocumentLine line)
        {
            foreach (var token in app._tokens)
            {
                int start = Math.Max(line.Offset, token.Start);
                int end = Math.Min(line.EndOffset, token.End);
                if (end > start)
                {
                    var brush = (app._light ? Light : Dark)[token.Style];
                    ChangeLinePart(start, end, element => element.TextRunProperties.SetForegroundBrush(brush));
                }
            }
            Mark(app._bracket);
            Mark(app._partner);
            void Mark(int index)
            {
                if (index >= line.Offset && index < line.EndOffset)
                {
                    ChangeLinePart(index, index + 1, element => element.TextRunProperties.SetBackgroundBrush(Brushes.SteelBlue));
                }
            }
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid)
            {
                return;
            }
            foreach (var error in app._errors)
            {
                var segment = new TextSegment { StartOffset = error.Start, Length = error.Length };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    double y = rect.Bottom - 1;
                    for (double x = rect.Left; x < Math.Max(rect.Left + 4, rect.Right); x += 4)
                    {
                        drawingContext.DrawLine(ErrorPen, new(x, y), new(x + 2, y - 2));
                        drawingContext.DrawLine(ErrorPen, new(x + 2, y - 2), new(x + 4, y));
                    }
                }
            }
        }
    }

    private static bool Identifier(char c) => char.IsLetterOrDigit(c) || c == '_';
    private static string SymbolName(string signature)
    {
        int stop = signature.IndexOf('(');
        string name = stop < 0 ? signature : signature[..stop];
        return name[(Math.Max(name.LastIndexOf(' '), name.LastIndexOf('.')) + 1)..];
    }

    private async Task CompleteAsync()
    {
        if (!_editor.IsVisible)
        {
            return;
        }
        int request = ++_request;
        string text = _editor.Text;
        int at = _editor.CaretOffset;
        int start = at;
        while (start > 0 && Identifier(text[start - 1]))
        {
            start--;
        }
        try
        {
            string[] names = Complete is { } desktop
                ? await Task.Run(() => desktop(text, at, CancellationToken.None))
                : ShaderCompilerService.Lookup(text, at).Select(SymbolName).Distinct(StringComparer.Ordinal).ToArray();
            if (request != _request || at != _editor.CaretOffset)
            {
                return;
            }
            var list = new ListBox { MaxHeight = 300 };
            var filter = new TextBox { Text = text[start..at], PlaceholderText = "Filter completions", CaretIndex = at - start };
            AutomationProperties.SetName(filter, "Filter completions");
            void Filter()
            {
                list.ItemsSource = names.Where(n => n.StartsWith(filter.Text ?? "", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
                list.SelectedIndex = 0;
            }
            void Insert()
            {
                if (list.SelectedItem is string name && request == _request)
                {
                    Dismiss();
                    _editor.Document.Replace(start, at - start, name);
                    _editor.CaretOffset = start + name.Length;
                }
            }
            filter.TextChanged += (_, _) => Filter();
            filter.KeyDown += (_, key) =>
            {
                if (key.Key is Key.Down or Key.Up)
                {
                    list.SelectedIndex = Math.Clamp(list.SelectedIndex + (key.Key == Key.Down ? 1 : -1), 0, Math.Max(0, list.ItemCount - 1));
                    list.ScrollIntoView(list.SelectedIndex);
                    key.Handled = true;
                }
                else if (key.Key is Key.Enter or Key.Tab)
                {
                    key.Handled = true;
                    Insert();
                }
            };
            list.DoubleTapped += (_, _) => Insert();
            Overlay(new StackPanel { Children = { filter, list } });
            Filter();
            filter.Focus();
        }
        catch (Exception error)
        {
            Error("Completion: " + error.Message);
        }
    }

    private void Find(bool replace)
    {
        var editor = _generated.IsVisible ? _generated : _editor;
        var search = new TextBox { Text = editor.SelectedText, PlaceholderText = "Find", Width = 160 };
        var replacement = new TextBox { PlaceholderText = "Replace with", Width = 150 };
        AutomationProperties.SetName(search, "Find text");
        AutomationProperties.SetName(replacement, "Replacement");
        void Next()
        {
            if (search.Text is not { Length: > 0 } query)
            {
                return;
            }
            string text = editor.Text;
            int index = text.IndexOf(query, editor.SelectionStart + editor.SelectionLength, StringComparison.Ordinal);
            if (index < 0)
            {
                index = text.IndexOf(query, StringComparison.Ordinal);
            }
            if (index >= 0)
            {
                editor.Select(index, query.Length);
                editor.ScrollToLine(editor.Document.GetLineByOffset(index).LineNumber);
            }
        }
        var row = Row();
        row.Children.Add(search);
        row.Children.Add(Tool("Next", _ => Next()));
        if (replace && !editor.IsReadOnly)
        {
            row.Children.Add(replacement);
            row.Children.Add(Tool("Replace", _ =>
            {
                if (editor.SelectionLength > 0 && editor.SelectedText == search.Text)
                {
                    editor.SelectedText = replacement.Text ?? "";
                }
                Next();
            }));
            row.Children.Add(Tool("All", _ =>
            {
                if (search.Text is { Length: > 0 } query)
                {
                    editor.Document.Replace(0, editor.Document.TextLength, editor.Text.Replace(query, replacement.Text ?? "", StringComparison.Ordinal));
                }
            }));
        }
        row.Children.Add(Tool("×", _ => Dismiss()));
        Overlay(row);
        search.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                Next();
                args.Handled = true;
            }
        };
        search.Focus();
        search.SelectAll();
    }
}
