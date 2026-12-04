using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Onefixes;

public static class Ui
{
    // Кисти общие с темой (Theme.cs): при смене темы меняется их Color, поэтому весь код-созданный UI обновляется сам.
    public static readonly Brush Text = Theme.Text, Muted = Theme.Muted, Accent = Theme.Accent,
        Good = Theme.Good, Bad = Theme.Bad, Warn = Theme.Warn,
        Surface = Theme.Surface, Surface2 = Theme.Surface2, Line = Theme.Line;

    public static readonly FontFamily IconFont = new("Segoe MDL2 Assets");
    public static readonly FontFamily HeadFont = new("Bahnschrift, Segoe UI Semibold, Segoe UI");

    public static Brush PingColor(double ms) => ms < 60 ? Good : ms < 120 ? Warn : Bad;
    public static Brush LossColor(double pct) => pct <= 0.01 ? Good : pct < 5 ? Warn : Bad;
    public static Brush JitterColor(double ms) => ms < 15 ? Good : ms < 40 ? Warn : Bad;

    public static TextBlock T(string text, double size = 13, Brush fg = null, FontWeight? w = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = fg ?? Text,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        if (w.HasValue)
        {
            // Жирный текст — это заголовок: особый шрифт
            t.FontWeight = w.Value >= FontWeights.SemiBold ? FontWeights.Bold : w.Value;
            if (w.Value >= FontWeights.SemiBold) t.FontFamily = HeadFont;
        }
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 16, Brush fg = null) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        Foreground = fg ?? Accent,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Border Card(UIElement child, double pad = 18) => new()
    {
        Background = Surface,
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(pad),
        Child = child,
        Margin = new Thickness(0, 0, 0, 12)
    };

    public static StackPanel Stat(string label, string value, Brush color = null)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 30, 6) };
        p.Children.Add(T(label, 11, Muted));
        var v = T(value, 20, color ?? Text, FontWeights.SemiBold);
        v.Margin = new Thickness(0, 4, 0, 0);
        p.Children.Add(v);
        return p;
    }

    public static Grid Row(params (string text, double width, Brush color)[] cols)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        for (int i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = cols[i].width > 0 ? new GridLength(cols[i].width) : new GridLength(1, GridUnitType.Star)
            });
            var t = T(cols[i].text, 12.5, cols[i].color ?? Text);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    /// <summary>Карточка-раздел с заголовком; возвращает панель для содержимого.</summary>
    public static StackPanel Section(Panel host, string title, string glyph = "\uE9D9")
    {
        var inner = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Icon(glyph, 14));
        var t = T(title, 13, Text, FontWeights.SemiBold);
        t.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(t);
        inner.Children.Add(head);
        var card = Card(inner);
        host.Children.Add(card);
        FadeIn(card);
        return inner;
    }

    public static void FadeIn(UIElement e, double ms = 240, double dy = 8)
    {
        var tt = new TranslateTransform(0, dy);
        e.RenderTransform = tt;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(ms);
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, d) { EasingFunction = ease });
    }

    public static void Spin(System.Windows.Shapes.Ellipse e, bool on)
    {
        var rt = (RotateTransform)e.RenderTransform;
        if (on)
        {
            e.Visibility = Visibility.Visible;
            rt.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            e.Visibility = Visibility.Collapsed;
        }
    }

    public static void Pulse(FrameworkElement e, bool on)
    {
        if (on)
        {
            if (e.Tag as string == "p") return;
            e.Tag = "p";
            e.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, 0.4, TimeSpan.FromMilliseconds(1100))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        }
        else
        {
            e.Tag = null;
            e.BeginAnimation(UIElement.OpacityProperty, null);
            e.Opacity = 1;
        }
    }

    public static void SetProgress(ProgressBar p, double v)
    {
        p.BeginAnimation(RangeBase.ValueProperty,
            new DoubleAnimation(v, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase() });
    }
}

/// <summary>Небольшой график пинга. Потерянные пакеты рисуются красными засечками.</summary>
public class Sparkline : FrameworkElement
{
    readonly List<double?> _s = new();

    // Перья не замораживаются: кисти темы меняют цвет на лету, и график должен перекрашиваться вместе с ними.
    static Pen MakePen(Brush b, double t) =>
        new Pen(b, t) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    static readonly Pen LinePen = MakePen(Ui.Accent, 1.8);
    static readonly Pen LossPen = MakePen(Ui.Bad, 1.5);
    static readonly Pen BasePen = MakePen(Ui.Line, 1);

    /// <summary>Сколько последних замеров хранить (0 — без ограничения).</summary>
    public int Max { get; set; }

    public void Clear() { _s.Clear(); InvalidateVisual(); }
    public void Add(double? v)
    {
        _s.Add(v);
        if (Max > 0) while (_s.Count > Max) _s.RemoveAt(0);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        dc.DrawLine(BasePen, new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (_s.Count == 0) return;

        var vals = _s.Where(x => x.HasValue).Select(x => x.Value).ToList();
        double max = Math.Max((vals.Count > 0 ? vals.Max() : 10) * 1.25, 10);
        double dx = _s.Count > 1 ? w / (_s.Count - 1) : 0;
        const double pad = 4;
        Point? last = null;

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            bool open = false;
            for (int i = 0; i < _s.Count; i++)
            {
                double x = i * dx;
                if (_s[i] is double v)
                {
                    var pt = new Point(x, h - pad - (v / max) * (h - 2 * pad));
                    if (!open) { c.BeginFigure(pt, false, false); open = true; }
                    else c.LineTo(pt, true, true);
                    last = pt;
                }
                else
                {
                    open = false;
                    dc.DrawLine(LossPen, new Point(x, h - pad), new Point(x, h - pad - 8));
                }
            }
        }
        g.Freeze();
        dc.DrawGeometry(null, LinePen, g);
        if (last.HasValue) dc.DrawEllipse(Ui.Accent, null, last.Value, 2.5, 2.5);
    }
}
