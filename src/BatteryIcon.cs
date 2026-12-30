using System.Windows;
using System.Windows.Media;

namespace StickerBench;

/// <summary>A small battery that fills to its level, with a bolt beside it while the charger is connected.</summary>
public sealed class BatteryIcon : FrameworkElement
{
    private const double Body = 22, Tall = 12, Bolt = 11;
    private static readonly Geometry BoltShape = Geometry.Parse("M5,0 L0,7 H3.4 L2.4,12 L7.6,4.8 H4.2 Z");

    private static DependencyProperty Drawn(string name, Type type, object? value) => DependencyProperty.Register(name, type, typeof(BatteryIcon),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty PercentProperty = Drawn(nameof(Percent), typeof(int), 0);
    public static readonly DependencyProperty PluggedInProperty = Drawn(nameof(PluggedIn), typeof(bool), false);
    public static readonly DependencyProperty ForegroundProperty = Drawn(nameof(Foreground), typeof(Brush), Brushes.Black);
    public static readonly DependencyProperty LowBrushProperty = Drawn(nameof(LowBrush), typeof(Brush), Brushes.Red);

    public int Percent { get => (int)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public bool PluggedIn { get => (bool)GetValue(PluggedInProperty); set => SetValue(PluggedInProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public Brush LowBrush { get => (Brush)GetValue(LowBrushProperty); set => SetValue(LowBrushProperty, value); }

    protected override Size MeasureOverride(Size available) => new(Body + 3 + (PluggedIn ? Bolt : 0), Tall);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the whole icon shows its tooltip
        dc.DrawRoundedRectangle(null, new Pen(Foreground, 1), new Rect(0.5, 0.5, Body - 1, Tall - 1), 3, 3);
        dc.DrawRoundedRectangle(Foreground, null, new Rect(Body + 1, 4, 2, Tall - 8), 1, 1);
        var level = Math.Clamp(Percent, 0, 100) / 100.0;
        dc.DrawRoundedRectangle(level <= 0.25 && !PluggedIn ? LowBrush : Foreground, null, new Rect(2.5, 2.5, Math.Max(2, (Body - 5) * level), Tall - 5), 1, 1);
        if (!PluggedIn) return;
        dc.PushTransform(new TranslateTransform(Body + 3 + Bolt - 7.6, 0));
        dc.DrawGeometry(Foreground, null, BoltShape);
        dc.Pop();
    }
}
