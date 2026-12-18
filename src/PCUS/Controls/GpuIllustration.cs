using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Pcus.Controls;

/// <summary>
/// Graphics card drawing. The fan count follows the real card (1/2/3); fans spin according to fan speed
/// and the bar inside the card fills with GPU usage. Integrated graphics are drawn as a fanless chip.
/// </summary>
public sealed class GpuIllustration : Grid
{
    public static readonly DependencyProperty FanCountProperty = DependencyProperty.Register(
        nameof(FanCount), typeof(int), typeof(GpuIllustration), new PropertyMetadata(2, (d, _) => ((GpuIllustration)d).Rebuild()));

    public static readonly DependencyProperty IsIntegratedProperty = DependencyProperty.Register(
        nameof(IsIntegrated), typeof(bool), typeof(GpuIllustration), new PropertyMetadata(false, (d, _) => ((GpuIllustration)d).Rebuild()));

    public static readonly DependencyProperty FanPercentProperty = DependencyProperty.Register(
        nameof(FanPercent), typeof(double?), typeof(GpuIllustration), new PropertyMetadata(null, (d, _) => ((GpuIllustration)d).UpdateFanSpeed()));

    public static readonly DependencyProperty UsageProperty = DependencyProperty.Register(
        nameof(Usage), typeof(double), typeof(GpuIllustration), new PropertyMetadata(0d, (d, e) => ((GpuIllustration)d).UpdateUsage()));

    public static readonly DependencyProperty UsageTextProperty = DependencyProperty.Register(
        nameof(UsageText), typeof(string), typeof(GpuIllustration), new PropertyMetadata("—", (d, e) => ((GpuIllustration)d).UpdateUsage()));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(GpuIllustration), new PropertyMetadata(Brushes.Red, (d, _) => ((GpuIllustration)d).Rebuild()));

    public int FanCount { get => (int)GetValue(FanCountProperty); set => SetValue(FanCountProperty, value); }
    public bool IsIntegrated { get => (bool)GetValue(IsIntegratedProperty); set => SetValue(IsIntegratedProperty, value); }
    public double? FanPercent { get => (double?)GetValue(FanPercentProperty); set => SetValue(FanPercentProperty, value); }
    public double Usage { get => (double)GetValue(UsageProperty); set => SetValue(UsageProperty, value); }
    public string UsageText { get => (string)GetValue(UsageTextProperty); set => SetValue(UsageTextProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private readonly List<RotateTransform> _rotors = new();
    private MeterBar? _bar;
    private TextBlock? _usageValue;
    private double _currentSeconds = -1;

    public GpuIllustration()
    {
        Loaded += (_, _) =>
        {
            if (Children.Count == 0) Rebuild();
            _currentSeconds = -1;
            UpdateFanSpeed();
        };
        Unloaded += (_, _) => StopFans();
    }

    private void Rebuild()
    {
        StopFans();
        Children.Clear();
        _rotors.Clear();
        _currentSeconds = -1;

        var accent = Accent is SolidColorBrush s ? s.Color : Colors.Red;
        RowDefinitions.Clear();
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── Card body ──
        var body = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38)),
            Background = new LinearGradientBrush(Color.FromRgb(0x28, 0x28, 0x28), Color.FromRgb(0x18, 0x18, 0x18), 90),
            Padding = new Thickness(14, 10, 14, 10),
            SnapsToDevicePixels = true,
        };

        var inner = new Grid();
        inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Child = inner;

        // Accent line on the top edge
        var stripe = new Border
        {
            Height = 3, Width = 54, CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(16, 0, 0, 0),
            Background = new SolidColorBrush(accent),
        };

        // ── Fans or integrated chip ──
        FrameworkElement center;
        if (IsIntegrated || FanCount <= 0)
        {
            center = BuildChip(accent);
        }
        else
        {
            var fans = new UniformGrid { Rows = 1, Columns = Math.Clamp(FanCount, 1, 3), Margin = new Thickness(0, 2, 0, 6) };
            for (int i = 0; i < Math.Clamp(FanCount, 1, 3); i++) fans.Children.Add(BuildFan(accent));
            // Single-fan cards are shorter: center the fan, keep the body narrow
            if (FanCount == 1) fans.HorizontalAlignment = HorizontalAlignment.Center;
            center = fans;
        }
        inner.Children.Add(center);

        // ── Usage bar (inside the card) ──
        var usage = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        usage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        usage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        usage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD4)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("[gpu_load]") { Source = Pcus.Core.Loc.Instance, Mode = System.Windows.Data.BindingMode.OneWay });
        _bar = new MeterBar { Height = 6, Fill = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center };
        _usageValue = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, MinWidth = 38, TextAlignment = TextAlignment.Right,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            FontFamily = TryFindResource("Font.Number") as FontFamily ?? new FontFamily("Segoe UI"),
        };
        SetColumn(_bar, 1);
        SetColumn(_usageValue, 2);
        usage.Children.Add(label);
        usage.Children.Add(_bar);
        usage.Children.Add(_usageValue);
        SetRow(usage, 1);
        inner.Children.Add(usage);

        var bodyHost = new Grid();
        bodyHost.Children.Add(body);
        bodyHost.Children.Add(stripe);

        // ── PCIe connector (under the body, near the left) ──
        var fingers = new Border
        {
            Height = 6, Width = 0, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(24, 0, 0, 0),
            CornerRadius = new CornerRadius(0, 0, 2, 2),
            Background = new LinearGradientBrush(Color.FromArgb(200, 0xC9, 0x9A, 0x3A), Color.FromArgb(120, 0x8A, 0x67, 0x22), 0),
        };
        bodyHost.SizeChanged += (_, e) => fingers.Width = Math.Max(0, e.NewSize.Width * 0.42);

        var card = new Grid();
        card.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.Children.Add(bodyHost);
        SetRow(fingers, 1);
        card.Children.Add(fingers);
        // Single-fan cards are physically shorter
        if (FanCount == 1 && !IsIntegrated) card.MaxWidth = 280;
        SetRowSpan(card, 2);
        Children.Add(card);

        UpdateUsage();
        UpdateFanSpeed();
    }

    private FrameworkElement BuildFan(Color accent)
    {
        var canvas = new Canvas { Width = 100, Height = 100 };

        canvas.Children.Add(new Ellipse
        {
            Width = 100, Height = 100,
            Fill = new RadialGradientBrush(Color.FromRgb(0x0D, 0x0D, 0x0D), Color.FromRgb(0x16, 0x16, 0x16)),
            Stroke = new SolidColorBrush(Color.FromRgb(0x3F, 0x3F, 0x3F)), StrokeThickness = 2.2,
        });
        var ring = new Ellipse { Width = 90, Height = 90, Stroke = new SolidColorBrush(Color.FromArgb(70, accent.R, accent.G, accent.B)), StrokeThickness = 1 };
        Canvas.SetLeft(ring, 5); Canvas.SetTop(ring, 5);
        canvas.Children.Add(ring);

        var rotor = new RotateTransform(0, 50, 50);
        var blades = new Path
        {
            Data = BladeGeometry,
            Fill = new LinearGradientBrush(Color.FromRgb(0x50, 0x50, 0x50), Color.FromRgb(0x29, 0x29, 0x29), 45),
            Stroke = new SolidColorBrush(Color.FromRgb(0x59, 0x59, 0x59)), StrokeThickness = 0.6,
            RenderTransform = rotor,
        };
        canvas.Children.Add(blades);
        _rotors.Add(rotor);

        var hub = new Ellipse
        {
            Width = 26, Height = 26,
            Fill = new RadialGradientBrush(Color.FromRgb(0x31, 0x31, 0x31), Color.FromRgb(0x18, 0x18, 0x18)),
            Stroke = new SolidColorBrush(accent), StrokeThickness = 1.4,
        };
        Canvas.SetLeft(hub, 37); Canvas.SetTop(hub, 37);
        canvas.Children.Add(hub);
        var dot = new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(accent) };
        Canvas.SetLeft(dot, 47); Canvas.SetTop(dot, 47);
        canvas.Children.Add(dot);

        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, Margin = new Thickness(5, 0, 5, 0) };
    }

    private static FrameworkElement BuildChip(Color accent)
    {
        var canvas = new Canvas { Width = 100, Height = 100 };
        var pins = new Path
        {
            Data = Geometry.Parse("M30,14 V24 M40,14 V24 M50,14 V24 M60,14 V24 M70,14 V24 M30,76 V86 M40,76 V86 M50,76 V86 M60,76 V86 M70,76 V86 M14,30 H24 M14,40 H24 M14,50 H24 M14,60 H24 M14,70 H24 M76,30 H86 M76,40 H86 M76,50 H86 M76,60 H86 M76,70 H86"),
            Stroke = new SolidColorBrush(Color.FromRgb(0x54, 0x54, 0x54)), StrokeThickness = 2.5,
        };
        canvas.Children.Add(pins);
        var die = new Rectangle
        {
            Width = 52, Height = 52, RadiusX = 6, RadiusY = 6,
            Fill = new LinearGradientBrush(Color.FromRgb(0x29, 0x29, 0x29), Color.FromRgb(0x18, 0x18, 0x18), 45),
            Stroke = new SolidColorBrush(accent), StrokeThickness = 1.5,
        };
        Canvas.SetLeft(die, 24); Canvas.SetTop(die, 24);
        canvas.Children.Add(die);
        var core = new Rectangle { Width = 26, Height = 26, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)) };
        Canvas.SetLeft(core, 37); Canvas.SetTop(core, 37);
        canvas.Children.Add(core);
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, Margin = new Thickness(0, 4, 0, 4) };
    }

    private static readonly Geometry BladeGeometry = CreateBlades(9);

    /// <summary>Curved fan blades (center 50,50).</summary>
    private static Geometry CreateBlades(int count)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i < count; i++)
            {
                double a = 2 * Math.PI * i / count;
                Point P(double r, double angle) => new(50 + r * Math.Cos(a + angle), 50 + r * Math.Sin(a + angle));
                ctx.BeginFigure(P(12, -0.10), true, true);
                ctx.BezierTo(P(26, 0.05), P(38, 0.12), P(44, 0.30), true, true);
                ctx.LineTo(P(44, 0.62), true, true);
                ctx.BezierTo(P(36, 0.48), P(24, 0.30), P(12, 0.22), true, true);
            }
        }
        g.Freeze();
        return g;
    }

    private void UpdateUsage()
    {
        if (_bar is not null) _bar.Value = Usage;
        if (_usageValue is not null)
            _usageValue.Text = UsageText == "—" ? "—" : Pcus.Core.Loc.IsTurkish ? "%" + UsageText : UsageText + "%";
    }

    /// <summary>
    /// Rotation period based on fan speed. If the fans are stopped (0 RPM mode) the drawing stops too.
    /// If the speed is unknown, a slow, neutral rotation is used.
    /// The animation is restarted only when the speed changes noticeably (no unnecessary load).
    /// </summary>
    private void UpdateFanSpeed()
    {
        if (_rotors.Count == 0) return;
        double? pct = FanPercent;
        if (pct is <= 0.5)
        {
            StopFans();
            _currentSeconds = 0;
            return;
        }

        double seconds = pct is double p ? 3.4 - 2.9 * Math.Clamp(p, 0, 100) / 100 : 3.0;
        if (_currentSeconds > 0 && Math.Abs(seconds - _currentSeconds) < 0.15) return;
        _currentSeconds = seconds;

        foreach (var rotor in _rotors)
        {
            double from = rotor.Angle % 360;
            var anim = new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(anim, 30); // low resource usage
            rotor.BeginAnimation(RotateTransform.AngleProperty, anim);
        }
    }

    private void StopFans()
    {
        foreach (var rotor in _rotors)
        {
            double angle = rotor.Angle;
            rotor.BeginAnimation(RotateTransform.AngleProperty, null);
            rotor.Angle = angle;
        }
    }
}
