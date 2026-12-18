using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pcus.Controls;

/// <summary>
/// Base for lightweight self-drawn controls that animate smoothly when their value changes.
/// (No template or visual tree, so resource usage is very low.)
/// </summary>
public abstract class AnimatedValueElement : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(AnimatedValueElement),
        new PropertyMetadata(0d, OnValueChanged));

    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        "DisplayValue", typeof(double), typeof(AnimatedValueElement),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Value from 0 to 100.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected double DisplayValue => Math.Clamp((double)GetValue(DisplayValueProperty), 0, 100);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var el = (AnimatedValueElement)d;
        var target = double.IsNaN((double)e.NewValue) ? 0 : (double)e.NewValue;
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(550))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Timeline.SetDesiredFrameRate(anim, 40);
        el.BeginAnimation(DisplayValueProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    protected static Color ColorOf(Brush? brush, Color fallback)
        => brush is SolidColorBrush s ? s.Color : fallback;

    protected static Color WithAlpha(Color c, double alpha)
        => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B);
}

/// <summary>Usage gauge shaped as a 270° arc.</summary>
public sealed class ArcGauge : AnimatedValueElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(ArcGauge),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(ArcGauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    private const double Start = 135, Sweep = 270;

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - Thickness / 2 - 2;

        var trackPen = new Pen(Track, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, trackPen, Arc(center, r, Start, Sweep));

        // Tick marks (every 10%)
        var tickPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
        for (int i = 0; i <= 10; i++)
        {
            double a = (Start + Sweep * i / 10) * Math.PI / 180;
            double r1 = r - Thickness / 2 - 4, r2 = r1 - (i % 5 == 0 ? 5 : 3);
            dc.DrawLine(tickPen,
                new Point(center.X + r1 * Math.Cos(a), center.Y + r1 * Math.Sin(a)),
                new Point(center.X + r2 * Math.Cos(a), center.Y + r2 * Math.Sin(a)));
        }

        double sweep = Sweep * DisplayValue / 100;
        if (sweep < 0.5) return;
        var color = ColorOf(Stroke, Colors.White);

        // Subtle glow: draw the same arc wider and semi-transparent
        var glow = new Pen(new SolidColorBrush(WithAlpha(color, 0.18)), Thickness + 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var arc = Arc(center, r, Start, sweep);
        dc.DrawGeometry(null, glow, arc);

        var brush = new LinearGradientBrush(WithAlpha(color, 0.55), color, 0);
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, arc);
    }

    private static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        double a0 = startDeg * Math.PI / 180, a1 = (startDeg + sweepDeg) * Math.PI / 180;
        var p0 = new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0));
        var p1 = new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p0, false, false);
            ctx.ArcTo(p1, new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Horizontal fill bar with rounded ends.</summary>
public sealed class MeterBar : AnimatedValueElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24)), FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 100 : availableSize.Width, double.IsNaN(Height) ? 6 : Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double radius = h / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), radius, radius);

        double fw = w * DisplayValue / 100;
        if (fw <= 0.1) return;
        fw = Math.Max(fw, h);
        var color = ColorOf(Fill, Colors.White);
        var brush = new LinearGradientBrush(WithAlpha(color, 0.6), color, 0);
        dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, fw, h), radius, radius);
        // Bright dot at the end
        dc.DrawEllipse(new SolidColorBrush(WithAlpha(Colors.White, 0.55)), null, new Point(fw - radius, h / 2), radius * 0.45, radius * 0.45);
    }
}

/// <summary>Small line chart of the last N readings. NaN values (no data) are not drawn.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(
        nameof(Capacity), typeof(int), typeof(Sparkline),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    public IList<double> Values { get => (IList<double>)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    /// <summary>Number of points that fit the chart width (data flows from right to left).</summary>
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }

    private static readonly Pen GridPen = CreateGridPen();

    private static Pen CreateGridPen()
    {
        var p = new Pen(new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)), 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) };
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 4) return;

        // Background grid lines
        for (int i = 1; i <= 3; i++)
        {
            double y = Math.Round(h * i / 4) + 0.5;
            dc.DrawLine(GridPen, new Point(0, y), new Point(w, y));
        }

        IList<double> values = Values;
        if (values is null || values.Count < 2) return;

        var valid = values.Where(v => !double.IsNaN(v)).ToArray();
        if (valid.Length == 0) return;
        double min = double.IsNaN(Minimum) ? valid.Min() : Math.Min(Minimum, valid.Min());
        double max = double.IsNaN(Maximum) ? valid.Max() : Math.Max(Maximum, valid.Max());
        if (max - min < 1) { max += 0.5; min -= 0.5; }

        int cap = Math.Max(Capacity, values.Count);
        double step = w / (cap - 1);
        double x0 = w - step * (values.Count - 1);
        double pad = 2;
        double Y(double v) => pad + (h - pad * 2) * (1 - (v - min) / (max - min));

        var color = Stroke is SolidColorBrush s ? s.Color : Colors.White;
        var fill = new LinearGradientBrush(Color.FromArgb(70, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        var pen = new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round };

        // Break the line at data gaps
        int start = 0;
        while (start < values.Count)
        {
            while (start < values.Count && double.IsNaN(values[start])) start++;
            int end = start;
            while (end < values.Count && !double.IsNaN(values[end])) end++;
            if (end - start >= 2)
            {
                var line = new StreamGeometry();
                var area = new StreamGeometry();
                using (var lc = line.Open())
                using (var ac = area.Open())
                {
                    var first = new Point(x0 + start * step, Y(values[start]));
                    lc.BeginFigure(first, false, false);
                    ac.BeginFigure(new Point(first.X, h), true, true);
                    ac.LineTo(first, false, false);
                    for (int i = start + 1; i < end; i++)
                    {
                        var p = new Point(x0 + i * step, Y(values[i]));
                        lc.LineTo(p, true, true);
                        ac.LineTo(p, false, false);
                    }
                    ac.LineTo(new Point(x0 + (end - 1) * step, h), false, false);
                }
                dc.DrawGeometry(fill, null, area);
                dc.DrawGeometry(null, pen, line);
            }
            start = end;
        }

        // Last point
        var last = values[values.Count - 1];
        if (!double.IsNaN(last))
        {
            var p = new Point(x0 + (values.Count - 1) * step, Y(last));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B)), null, p, 5, 5);
            dc.DrawEllipse(Stroke, null, p, 2.5, 2.5);
        }
    }
}

/// <summary>Draws Themes/Icons.xaml geometries as strokes, scaled from a 24×24 box.</summary>
public sealed class IconView : FrameworkElement
{
    public static readonly DependencyProperty IconKeyProperty = DependencyProperty.Register(
        nameof(IconKey), typeof(string), typeof(IconView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((IconView)d)._geometry = null));

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(IconView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(IconView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(IconView),
        new FrameworkPropertyMetadata(1.7, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ViewSizeProperty = DependencyProperty.Register(
        nameof(ViewSize), typeof(double), typeof(IconView),
        new FrameworkPropertyMetadata(24d, FrameworkPropertyMetadataOptions.AffectsRender));

    private Geometry? _geometry;

    public string? IconKey { get => (string?)GetValue(IconKeyProperty); set => SetValue(IconKeyProperty, value); }
    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    /// <summary>Stroke thickness in a 24-unit box.</summary>
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    /// <summary>Size of the square box the geometry is drawn in (24 for icons, 10 for window buttons).</summary>
    public double ViewSize { get => (double)GetValue(ViewSizeProperty); set => SetValue(ViewSizeProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsNaN(Width) ? 20 : Width, double.IsNaN(Height) ? 20 : Height);

    protected override void OnRender(DrawingContext dc)
    {
        var geometry = Data ?? (_geometry ??= IconKey is null ? null : (TryFindResource(IconKey) ?? Application.Current?.TryFindResource(IconKey)) as Geometry);
        if (geometry is null) return;
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double scale = size / ViewSize;
        dc.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var pen = new Pen(Stroke, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>Drawing of the motherboard. RAM slots match the real slot count; occupied ones are highlighted.</summary>
public sealed class BoardIllustration : FrameworkElement
{
    public static readonly DependencyProperty SlotCountProperty = DependencyProperty.Register(
        nameof(SlotCount), typeof(int), typeof(BoardIllustration),
        new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsedSlotsProperty = DependencyProperty.Register(
        nameof(UsedSlots), typeof(int), typeof(BoardIllustration),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(BoardIllustration),
        new FrameworkPropertyMetadata(Brushes.HotPink, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsbPortsProperty = DependencyProperty.Register(
        nameof(UsbPorts), typeof(int), typeof(BoardIllustration),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsbUsedProperty = DependencyProperty.Register(
        nameof(UsbUsed), typeof(int), typeof(BoardIllustration),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>USB port count from SMBIOS (0 = unknown; 6 representative ports are drawn).</summary>
    public int UsbPorts { get => (int)GetValue(UsbPortsProperty); set => SetValue(UsbPortsProperty, value); }
    /// <summary>Number of connected USB devices: that many ports are highlighted.</summary>
    public int UsbUsed { get => (int)GetValue(UsbUsedProperty); set => SetValue(UsbUsedProperty, value); }

    public int SlotCount { get => (int)GetValue(SlotCountProperty); set => SetValue(SlotCountProperty, value); }
    public int UsedSlots { get => (int)GetValue(UsedSlotsProperty); set => SetValue(UsedSlotsProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private const double W = 200, H = 220;

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / W, ActualHeight / H);
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - W * scale) / 2, (ActualHeight - H * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));

        var accent = Accent is SolidColorBrush sb ? sb.Color : Colors.HotPink;
        Brush A(double a) => new SolidColorBrush(Color.FromArgb((byte)(a * 255), accent.R, accent.G, accent.B));
        var pcb = new LinearGradientBrush(Color.FromRgb(0x20, 0x20, 0x20), Color.FromRgb(0x16, 0x16, 0x16), 60);
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)), 1.2);
        var dark = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
        var metal = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
        var slotPen = new Pen(new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40)), 1);

        // Board
        dc.DrawRoundedRectangle(pcb, edge, new Rect(2, 2, W - 4, H - 4), 12, 12);

        // Circuit traces
        var trace = new Pen(A(0.13), 1.2);
        var traces = Geometry.Parse("M100,62 H114 V40 M100,80 H120 V150 M60,104 V122 M40,104 V116 H18 M150,158 H178 V96 M150,170 H186 M66,190 H140 V182");
        dc.DrawGeometry(null, trace, traces);

        // I/O shield (rear panel) and USB ports: as many ports as connected devices are highlighted
        dc.DrawRoundedRectangle(metal, null, new Rect(8, 10, 20, 90), 3, 3);
        int ports = UsbPorts > 0 ? Math.Clamp(UsbPorts, 1, 10) : 6;
        int usbOn = Math.Clamp(UsbUsed, 0, ports);
        double portH = Math.Min(7, (82 - (ports - 1) * 2.5) / ports);
        double py = 14;
        for (int i = 0; i < ports; i++)
        {
            var r = new Rect(11.5, py, 13, portH);
            bool on = i < usbOn;
            dc.DrawRoundedRectangle(on ? A(0.95) : dark, on ? null : slotPen, r, 1.2, 1.2);
            dc.DrawRectangle(on ? new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)) : metal, null, new Rect(r.X + 2.5, r.Y + portH * 0.35, 8, portH * 0.3));
            py += portH + 2.5;
        }
        dc.DrawRoundedRectangle(metal, null, new Rect(32, 12, 62, 12), 3, 3);
        for (int i = 0; i < 6; i++) dc.DrawRectangle(dark, null, new Rect(36 + i * 9.5, 15, 5, 6));

        // CPU socket
        var socket = new Rect(34, 32, 64, 64);
        dc.DrawRoundedRectangle(dark, new Pen(A(0.9), 1.6), socket, 4, 4);
        dc.DrawRoundedRectangle(null, new Pen(A(0.35), 1), new Rect(42, 40, 48, 48), 2, 2);
        dc.DrawRectangle(A(0.18), null, new Rect(50, 48, 32, 32));
        dc.DrawGeometry(A(0.9), null, Geometry.Parse("M37,93 L37,85 L45,93 Z"));

        // RAM slots (real count, occupied ones highlighted)
        int slots = Math.Clamp(SlotCount, 1, 8);
        double slotW = 6, gap = slots > 4 ? 3 : 6;
        double totalW = slots * slotW + (slots - 1) * gap;
        double sx = 150 - totalW / 2;
        for (int i = 0; i < slots; i++)
        {
            var r = new Rect(sx + i * (slotW + gap), 18, slotW, 104);
            bool used = i < UsedSlots;
            dc.DrawRoundedRectangle(used ? A(0.85) : dark, used ? null : slotPen, r, 2, 2);
            if (used)
            {
                dc.DrawRectangle(A(0.25), null, new Rect(r.X - 1.5, r.Y + 6, slotW + 3, 92));
                for (int c = 0; c < 4; c++)
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 10, 12, 18)), null, new Rect(r.X + 1.2, r.Y + 14 + c * 21, slotW - 2.4, 12));
            }
        }

        // 24-pin power connector
        dc.DrawRoundedRectangle(dark, slotPen, new Rect(187, 34, 7, 54), 2, 2);

        // M.2 slot
        dc.DrawRoundedRectangle(A(0.22), new Pen(A(0.55), 1), new Rect(22, 142, 78, 9), 2, 2);

        // PCIe slots
        dc.DrawRoundedRectangle(dark, slotPen, new Rect(18, 126, 100, 8), 2, 2);
        dc.DrawRectangle(A(0.7), null, new Rect(20, 128.5, 14, 3));
        dc.DrawRoundedRectangle(dark, slotPen, new Rect(18, 164, 100, 7), 2, 2);
        dc.DrawRoundedRectangle(dark, slotPen, new Rect(18, 184, 46, 6), 2, 2);

        // Chipset
        dc.DrawRoundedRectangle(metal, new Pen(new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)), 1), new Rect(132, 146, 36, 36), 5, 5);
        dc.DrawEllipse(A(0.9), null, new Point(150, 164), 3, 3);

        // SATA connectors
        for (int i = 0; i < 4; i++)
            dc.DrawRoundedRectangle(dark, slotPen, new Rect(180, 128 + i * 12, 12, 8), 1.5, 1.5);

        // BIOS battery
        dc.DrawEllipse(metal, slotPen, new Point(92, 204), 7, 7);

        dc.Pop();
        dc.Pop();
    }
}
