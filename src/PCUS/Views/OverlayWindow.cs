using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.Views;

/// <summary>
/// Live usage overlay: one compact, icon-free line in a screen corner, e.g.
/// "CPU 55°C · %5  |  GPU 48°C · %12  |  RAM %42".
///
/// Design (in line with common OSDs such as RTSS / Xbox Game Bar's performance widget, but smaller):
/// semi-transparent black pill, small Segoe UI text, labels dimmer than values, no icons, no animation.
///
/// Behaviour:
///  • Always on top, never takes focus, not in the taskbar or Alt+Tab (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE).
///  • Click-through: the mouse goes to whatever is underneath (WS_EX_TRANSPARENT | WS_EX_LAYERED).
///  • Cheap: built in code (no XAML), redrawn only when the text actually changes, no timers of its own.
///  • Shows over normal and borderless-fullscreen windows. Games in exclusive fullscreen mode draw directly to the
///    screen and hide every normal window, including this one (Windows limitation).
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Border _border;
    private readonly TextBlock _text;
    private string? _lastText; // null = must redraw
    private IntPtr _hwnd;
    private DateTime _lastTopmost = DateTime.MinValue;

    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ValueBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xFA, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush SeparatorBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));

    public OverlayWindow()
    {
        Title = "PCUS Overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        _text = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        TextOptions.SetTextFormattingMode(_text, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(_text, TextRenderingMode.Grayscale); // ClearType isn't possible on a transparent window
        _border = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 4),
            Child = _text,
        };
        Content = _border;

        SourceInitialized += (_, _) => MakeClickThrough();
        SizeChanged += (_, _) => Reposition();
        ApplySettings();
    }

    /// <summary>Applies size, opacity and position from the settings.</summary>
    public void ApplySettings()
    {
        var st = AppSettings.Current;
        byte alpha = (byte)Math.Round(Math.Clamp(st.OverlayOpacity, 20, 95) / 100.0 * 255);
        _border.Background = Freeze(new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)));
        _text.FontSize = Math.Clamp(st.OverlayFontSize, 10, 16) * 96.0 / 72.0; // points → WPF units
        _lastText = null; // the content (which items are shown) may have changed
        Reposition();
    }

    /// <summary>Updates the text. Nothing is redrawn if the text is the same as last time.</summary>
    public void Update(SensorSnapshot s)
    {
        var parts = OverlayText.Build(s, AppSettings.Current);
        string flat = string.Join("|", parts.Select(p => p.Label + p.Value));
        if (flat != _lastText)
        {
            _lastText = flat;
            _text.Inlines.Clear();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) _text.Inlines.Add(new Run("  |  ") { Foreground = SeparatorBrush });
                _text.Inlines.Add(new Run(parts[i].Label + " ") { Foreground = LabelBrush });
                _text.Inlines.Add(new Run(parts[i].Value) { Foreground = ValueBrush, FontWeight = FontWeights.SemiBold });
            }
            Visibility = parts.Count == 0 ? Visibility.Hidden : Visibility.Visible;
        }

        // Some full-screen apps and the taskbar can push a topmost window down: re-assert every few seconds (one cheap call)
        if (_hwnd != IntPtr.Zero && DateTime.UtcNow - _lastTopmost > TimeSpan.FromSeconds(5))
        {
            _lastTopmost = DateTime.UtcNow;
            SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
        }
    }

    /// <summary>Places the overlay in the selected corner of the primary screen's work area (not over the taskbar).</summary>
    public void Reposition()
    {
        var area = SystemParameters.WorkArea;
        const double margin = 6;
        double w = ActualWidth > 0 ? ActualWidth : 0, h = ActualHeight > 0 ? ActualHeight : 0;
        switch (AppSettings.Current.OverlayPosition)
        {
            case "TopLeft": Left = area.Left + margin; Top = area.Top + margin; break;
            case "BottomLeft": Left = area.Left + margin; Top = area.Bottom - h - margin; break;
            case "BottomRight": Left = area.Right - w - margin; Top = area.Bottom - h - margin; break;
            default: Left = area.Right - w - margin; Top = area.Top + margin; break;
        }
    }

    private void MakeClickThrough()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        ex |= WsExTransparent | WsExLayered | WsExToolWindow | WsExNoActivate;
        ex &= ~WsExAppWindow;
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(ex));
    }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExAppWindow = 0x40000, WsExLayered = 0x80000, WsExNoActivate = 0x8000000;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10, SwpNoOwnerZOrder = 0x200;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
