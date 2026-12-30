using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace StickerBench;

/// <summary>A small battery that fills to its level, with a bolt beside it while the charger is connected.</summary>
public sealed class BatteryIcon : Control
{
    private const double Body = 22, Tall = 12, Bolt = 11;
    private static readonly Geometry BoltShape = Geometry.Parse("M5,0 L0,7 H3.4 L2.4,12 L7.6,4.8 H4.2 Z");

    public static readonly StyledProperty<int> PercentProperty = AvaloniaProperty.Register<BatteryIcon, int>(nameof(Percent));
    public static readonly StyledProperty<bool> PluggedInProperty = AvaloniaProperty.Register<BatteryIcon, bool>(nameof(PluggedIn));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<BatteryIcon, IBrush?>(nameof(Foreground), Brushes.Black);
    public static readonly StyledProperty<IBrush?> LowBrushProperty = AvaloniaProperty.Register<BatteryIcon, IBrush?>(nameof(LowBrush), Brushes.Red);

    static BatteryIcon()
    {
        AffectsRender<BatteryIcon>(PercentProperty, PluggedInProperty, ForegroundProperty, LowBrushProperty);
        AffectsMeasure<BatteryIcon>(PluggedInProperty);
    }

    public int Percent { get => GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public bool PluggedIn { get => GetValue(PluggedInProperty); set => SetValue(PluggedInProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public IBrush? LowBrush { get => GetValue(LowBrushProperty); set => SetValue(LowBrushProperty, value); }

    protected override Size MeasureOverride(Size available) => new(Body + 3 + (PluggedIn ? Bolt : 0), Tall);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // so the whole icon shows its tooltip
        dc.DrawRectangle(null, new Pen(Foreground, 1), new Rect(0.5, 0.5, Body - 1, Tall - 1), 3, 3);
        dc.DrawRectangle(Foreground, null, new Rect(Body + 1, 4, 2, Tall - 8), 1, 1);
        var level = Math.Clamp(Percent, 0, 100) / 100.0;
        dc.DrawRectangle(level <= 0.25 && !PluggedIn ? LowBrush : Foreground, null, new Rect(2.5, 2.5, Math.Max(2, (Body - 5) * level), Tall - 5), 1, 1);
        if (!PluggedIn) return;
        using (dc.PushTransform(Matrix.CreateTranslation(Body + 3 + Bolt - 7.6, 0))) dc.DrawGeometry(Foreground, null, BoltShape);
    }
}
