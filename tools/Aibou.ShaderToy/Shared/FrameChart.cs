using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Aibou.ShaderToy;

internal sealed class FrameChart : Panel
{
    private readonly double[] _samples = new double[100];
    private readonly TextBlock _text = new() { FontSize = 12, Foreground = Brushes.White };
    private readonly Plot _plot;
    private static readonly Pen Line = new(Brushes.Turquoise);
    private long _last;
    private int _cursor;

    public FrameChart()
    {
        Width = 230;
        Height = 90;
        Margin = new Thickness(12);
        _text.Margin = new Thickness(8);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        IsHitTestVisible = false;
        Background = Brush.Parse("#CD101423");
        Children.Add(_text);
        _plot = new Plot(this);
        Children.Add(_plot);
    }

    public void Record(double gpu)
    {
        long now = Stopwatch.GetTimestamp();
        double ms = _last == 0 ? 0 : Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds;
        _last = now;
        _samples[_cursor] = ms;
        _cursor = (_cursor + 1) % _samples.Length;
        if (IsVisible && _cursor % 10 == 0)
        {
            string timing = gpu > 0 ? $"{gpu:F2} ms" : "unavailable";
            _text.Text = $"Frame {ms:F1} ms    GPU {timing}";
            _plot.InvalidateVisual();
        }
    }

    private sealed class Plot(FrameChart chart) : Control
    {
        public override void Render(DrawingContext context) => chart.Draw(context);
    }

    private void Draw(DrawingContext context)
    {
        Point At(int index) => new(12 + index * 2,
            82 - Math.Min(50, _samples[(_cursor + index) % _samples.Length]));
        for (int i = 1; i < _samples.Length; i++)
        {
            context.DrawLine(Line, At(i - 1), At(i));
        }
    }
}
