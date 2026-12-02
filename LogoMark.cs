using System.Windows;
using System.Windows.Media;

namespace StorageAnalyzer;

/// <summary>
/// The app logo drawn as vectors so it follows the theme (same shapes as tools/make-icon.ps1, 256-unit grid).
/// Set Background to the brand gradient and Accent to the accent brush.
/// </summary>
public sealed class LogoMark : FrameworkElement
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background), typeof(Brush), typeof(LogoMark),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(LogoMark),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Background { get => (Brush)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    static readonly Brush Highlight = Freeze(new LinearGradientBrush(Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));
    static readonly Brush TileA = Freeze(new SolidColorBrush(Color.FromArgb(250, 255, 255, 255)));
    static readonly Brush TileB = Freeze(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)));
    static readonly Brush TileC = Freeze(new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)));

    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth, ActualHeight) / 256.0;
        if (s <= 0) return;
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawRoundedRectangle(Background, null, new Rect(8, 8, 240, 240), 56, 56);
        dc.DrawRoundedRectangle(Highlight, null, new Rect(8, 8, 240, 120), 56, 56);
        dc.DrawRoundedRectangle(TileA, null, new Rect(52, 52, 86, 152), 14, 14);
        dc.DrawRoundedRectangle(TileB, null, new Rect(148, 52, 56, 84), 14, 14);
        dc.DrawRoundedRectangle(TileC, null, new Rect(148, 146, 56, 58), 14, 14);
        dc.PushOpacity(0.6);
        dc.DrawRoundedRectangle(Accent, null, new Rect(68, 160, 54, 10), 5, 5);
        dc.DrawRoundedRectangle(Accent, null, new Rect(68, 178, 34, 10), 5, 5);
        dc.Pop();
        dc.Pop();
    }

    static Brush Freeze(Brush b) { b.Freeze(); return b; }
}
