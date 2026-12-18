using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pcus.Controls;

/// <summary>
/// Hardware card on the dashboard. Each card has its own identity color (Accent);
/// when the color changes (e.g. the CPU heats up) the border, icon and glow fade smoothly to the new color.
/// The look is defined by the style in Themes/Controls.xaml.
/// </summary>
public class HardwareCard : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(HardwareCard), new PropertyMetadata(""));

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(HardwareCard), new PropertyMetadata(""));

    public static readonly DependencyProperty IconKeyProperty = DependencyProperty.Register(
        nameof(IconKey), typeof(string), typeof(HardwareCard), new PropertyMetadata(null));

    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(
        nameof(Badge), typeof(object), typeof(HardwareCard), new PropertyMetadata(null));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Color), typeof(HardwareCard),
        new PropertyMetadata(Colors.White, OnAccentChanged));

    public static readonly DependencyProperty AnimatedAccentProperty = DependencyProperty.Register(
        nameof(AnimatedAccent), typeof(Color), typeof(HardwareCard),
        new PropertyMetadata(Colors.White, OnAnimatedAccentChanged));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(HardwareCard), new PropertyMetadata(Brushes.White));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string? IconKey { get => (string?)GetValue(IconKeyProperty); set => SetValue(IconKeyProperty, value); }
    /// <summary>Status pill to the right of the title.</summary>
    public object? Badge { get => GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }
    public Color Accent { get => (Color)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    /// <summary>Current color during the transition animation (used by the template).</summary>
    public Color AnimatedAccent { get => (Color)GetValue(AnimatedAccentProperty); set => SetValue(AnimatedAccentProperty, value); }
    /// <summary>Brush the card content can use: {Binding AccentBrush, RelativeSource={RelativeSource AncestorType=c:HardwareCard}}</summary>
    public Brush AccentBrush { get => (Brush)GetValue(AccentBrushProperty); private set => SetValue(AccentBrushProperty, value); }

    private bool _initialized;

    private static void OnAccentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var card = (HardwareCard)d;
        var color = (Color)e.NewValue;
        if (!card._initialized || !card.IsLoaded)
        {
            // First value: apply without animation
            card._initialized = true;
            card.BeginAnimation(AnimatedAccentProperty, null);
            card.AnimatedAccent = color;
            return;
        }
        var anim = new ColorAnimation(color, TimeSpan.FromMilliseconds(700))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        card.BeginAnimation(AnimatedAccentProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnAnimatedAccentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var brush = new SolidColorBrush((Color)e.NewValue);
        brush.Freeze();
        ((HardwareCard)d).AccentBrush = brush;
    }
}

/// <summary>Plays a soft slide-in animation when the content changes (page navigation).</summary>
public sealed class TransitionContentControl : ContentControl
{
    private readonly TranslateTransform _offset = new();

    public TransitionContentControl()
    {
        RenderTransform = _offset;
        Focusable = false;
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (oldContent is null) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(320);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        _offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, duration) { EasingFunction = ease });
    }
}
