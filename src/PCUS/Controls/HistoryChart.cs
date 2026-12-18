using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Pcus.Controls;

/// <summary>
/// Scaled history chart for detail pages (e.g. the last 5 minutes).
/// Draws a value axis on the left, horizontal grid lines and a filled area. Moments with no data (NaN) stay as gaps.
/// Draws itself directly: no template or visual tree, so redrawing once per second is very cheap.
/// </summary>
public sealed class HistoryChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IList<double>), typeof(HistoryChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(HistoryChart),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(HistoryChart),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(HistoryChart),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(
        nameof(Capacity), typeof(int), typeof(HistoryChart),
        new FrameworkPropertyMetadata(300, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(HistoryChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IList<double> Values { get => (IList<double>)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    /// <summary>Fixed minimum (NaN: based on the data).</summary>
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    /// <summary>Fixed maximum (NaN: based on the data). The axis grows if the data exceeds it.</summary>
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
    /// <summary>Unit written after the number in axis labels (e.g. "°C", "%").</summary>
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xA3, 0xA3, 0xA3)));
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) });
    private static readonly Pen BasePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 30) return;

        IList<double> values = Values ?? Array.Empty<double>();
        var valid = values.Where(v => !double.IsNaN(v)).ToArray();

        double min = double.IsNaN(Minimum) ? (valid.Length > 0 ? valid.Min() : 0) : Math.Min(Minimum, valid.Length > 0 ? valid.Min() : Minimum);
        double max = double.IsNaN(Maximum) ? (valid.Length > 0 ? valid.Max() : 100) : Math.Max(Maximum, valid.Length > 0 ? valid.Max() : Maximum);
        if (max - min < 1) { max += 1; min -= 1; }
        // Readable axis: round the maximum up
        double step = NiceStep((max - min) / 4);
        min = Math.Floor(min / step) * step;
        max = Math.Ceiling(max / step) * step;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        const double labelWidth = 44, top = 6, bottom = 6;
        double plotX = labelWidth, plotW = w - labelWidth, plotH = h - top - bottom;
        double Y(double v) => top + plotH * (1 - (v - min) / (max - min));

        // Grid lines and labels
        for (double v = min; v <= max + step / 2; v += step)
        {
            double y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(v == min ? BasePen : GridPen, new Point(plotX, y), new Point(w, y));
            var text = new FormattedText(v.ToString("0.#", CultureInfo.CurrentCulture) + Unit, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Face, 10.5, LabelBrush, dpi);
            dc.DrawText(text, new Point(labelWidth - 8 - text.Width, y - text.Height / 2));
        }

        if (values.Count < 2) return;

        int cap = Math.Max(Capacity, values.Count);
        double dx = plotW / (cap - 1);
        double x0 = plotX + plotW - dx * (values.Count - 1);

        var color = Stroke is SolidColorBrush s ? s.Color : Colors.White;
        var fill = new LinearGradientBrush(Color.FromArgb(80, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        var pen = new Pen(Stroke, 1.8) { LineJoin = PenLineJoin.Round };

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
                    var first = new Point(x0 + start * dx, Y(values[start]));
                    lc.BeginFigure(first, false, false);
                    ac.BeginFigure(new Point(first.X, top + plotH), true, true);
                    ac.LineTo(first, false, false);
                    for (int i = start + 1; i < end; i++)
                    {
                        var p = new Point(x0 + i * dx, Y(values[i]));
                        lc.LineTo(p, true, true);
                        ac.LineTo(p, false, false);
                    }
                    ac.LineTo(new Point(x0 + (end - 1) * dx, top + plotH), false, false);
                }
                dc.DrawGeometry(fill, null, area);
                dc.DrawGeometry(null, pen, line);
            }
            start = end;
        }

        var last = values[values.Count - 1];
        if (!double.IsNaN(last))
        {
            var p = new Point(x0 + (values.Count - 1) * dx, Y(last));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B)), null, p, 6, 6);
            dc.DrawEllipse(Stroke, null, p, 3, 3);
        }
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / mag;
        double nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return nice * mag;
    }
}
