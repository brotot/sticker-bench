using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StickerBench.Printer;

namespace StickerBench.Labels;

/// <summary>Shows the label dot for dot and lets items be moved and resized.</summary>
public sealed class LabelCanvas : FrameworkElement
{
    private const double Pad = 36, Handle = 9, MinSize = 2;
    private enum Grip { None, Move, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

    private LabelDocument _doc = new();
    private LabelElement? _selected;
    private RenderedLabel? _rendered;
    private BitmapSource? _image;
    private double _headMm = 12;
    private Grip _grip;
    private Point _from;
    private Rect _start;
    private bool _editOnRelease;

    public event Action? SelectionChanged;
    public event Action? EditRequested;

    public LabelCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public LabelElement? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }
    }

    public string? SelectedProblem => _selected is not null && _rendered?.Problems.TryGetValue(_selected, out var p) == true ? p : null;
    public RenderedLabel? Rendered => _rendered;

    public void Show(LabelDocument doc, PrinterModel model, DataRow? row = null)
    {
        _doc = doc;
        _headMm = model.HeadMm;
        _rendered = LabelRenderer.Render(doc, model.DotsPerMm, row);
        var d = _rendered.Dots;
        var px = new byte[d.Width * d.Height];
        for (var i = 0; i < px.Length; i++) px[i] = d[i % d.Width, i / d.Width] ? (byte)0 : (byte)255;
        _image = BitmapSource.Create(d.Width, d.Height, 96, 96, PixelFormats.Gray8, null, px, d.Width);
        InvalidateVisual();
    }

    private double PxPerMm => Math.Max(1, Math.Min((ActualWidth - 2 * Pad) / (_doc.Length + _doc.Tail), Math.Min((ActualHeight - 2 * Pad) / _doc.Width, 22)));
    private Point Origin => new((ActualWidth - (_doc.Length + _doc.Tail) * PxPerMm) / 2, (ActualHeight - _doc.Width * PxPerMm) / 2);

    private Rect Box(LabelElement e)
    {
        var (o, s) = (Origin, PxPerMm);
        return new Rect(o.X + e.X * s, o.Y + e.Y * s, e.Width * s, e.Height * s);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_image is null) return;
        var (o, s) = (Origin, PxPerMm);
        var label = new Rect(o.X, o.Y, _doc.Length * s, _doc.Width * s);
        if (_doc.Tail > 0)
        {
            var tail = new Rect(label.Right - 6, label.Y + label.Height * 0.25, _doc.Tail * s + 6, label.Height * 0.5);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(110, 200, 200, 200)), null, tail, 4, 4);
        }
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1);
        Geometry shape = new RectangleGeometry(label, 6, 6);
        if (_doc.Round)
        {
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(50, 160, 160, 160)), outline, shape); // the backing
            var r = _doc.Spot / 2 * s;
            var cy = label.Y + label.Height / 2;
            var cx = _doc.SideLength / 2 * s;
            shape = new GeometryGroup { Children = { new EllipseGeometry(new(label.X + cx, cy), r, r), new EllipseGeometry(new(label.Right - cx, cy), r, r) } };
        }
        else if (_doc.Strip)
        {
            var side = _doc.Side * s;
            shape = Geometry.Combine(new RectangleGeometry(new(label.X, label.Y, side, label.Height), 6, 6),
                new RectangleGeometry(new(label.Right - side, label.Y, side, label.Height), 6, 6), GeometryCombineMode.Union, null);
            shape = Geometry.Combine(shape, new RectangleGeometry(new(label.X + side - 6, label.Y + label.Height / 3, label.Width - 2 * side + 12, label.Height / 3)), GeometryCombineMode.Union, null);
        }
        dc.DrawGeometry(Brushes.White, outline, shape);
        dc.PushClip(shape);
        dc.DrawImage(_image, label);
        var edge = (_doc.Across - _headMm) / 2 * s;
        if (edge > 0.5 * s)
        {
            var shade = new SolidColorBrush(Color.FromArgb(60, 200, 80, 40));
            var size = _doc.Upright ? new Size(edge, label.Height) : new Size(label.Width, edge);
            dc.DrawRectangle(shade, null, new Rect(label.TopLeft, size));
            dc.DrawRectangle(shade, null, new Rect(new Point(label.Right - size.Width, label.Bottom - size.Height), size));
        }
        if (_doc.Folded)
        {
            var x = label.X + label.Width / 2;
            dc.DrawLine(new Pen(Brushes.Gray, 1) { DashStyle = DashStyles.Dash }, new Point(x, label.Y), new Point(x, label.Bottom));
        }
        dc.Pop();

        if (_selected is null) return;
        var accent = SystemColors.AccentColorBrush;
        var box = Box(_selected);
        dc.DrawRectangle(null, new Pen(accent, 1.5), box);
        foreach (var (_, p) in Handles(box))
            dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(p.X - Handle / 2, p.Y - Handle / 2, Handle, Handle));
    }

    private static IEnumerable<(Grip, Point)> Handles(Rect b)
    {
        double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
        yield return (Grip.TopLeft, b.TopLeft);
        yield return (Grip.TopRight, b.TopRight);
        yield return (Grip.BottomRight, b.BottomRight);
        yield return (Grip.BottomLeft, b.BottomLeft);
        if (b.Width > 40) { yield return (Grip.Top, new(cx, b.Top)); yield return (Grip.Bottom, new(cx, b.Bottom)); }
        if (b.Height > 40) { yield return (Grip.Left, new(b.Left, cy)); yield return (Grip.Right, new(b.Right, cy)); }
    }

    private Grip HitGrip(Point p)
    {
        if (_selected is null) return Grip.None;
        var box = Box(_selected);
        foreach (var (g, at) in Handles(box))
            if (Math.Abs(p.X - at.X) <= Handle && Math.Abs(p.Y - at.Y) <= Handle) return g;
        return box.Contains(p) ? Grip.Move : Grip.None;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var p = e.GetPosition(this);
        _grip = HitGrip(p);
        if (_grip is Grip.None or Grip.Move)
        {
            var hit = _doc.Elements.LastOrDefault(x => Box(x).Contains(p));
            if (_grip == Grip.None || hit is null) Selected = hit;
            _grip = Selected is null ? Grip.None : Grip.Move;
        }
        if (Selected is null) return;
        _editOnRelease = e.ClickCount == 2; // a quick click then drag still drags
        _from = p;
        _start = new Rect(Selected.X, Selected.Y, Selected.Width, Selected.Height);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!IsMouseCaptured || Selected is null)
        {
            Cursor = HitGrip(p) switch
            {
                Grip.TopLeft or Grip.BottomRight => Cursors.SizeNWSE,
                Grip.TopRight or Grip.BottomLeft => Cursors.SizeNESW,
                Grip.Left or Grip.Right => Cursors.SizeWE,
                Grip.Top or Grip.Bottom => Cursors.SizeNS,
                Grip.Move => Cursors.SizeAll,
                _ => null,
            };
            return;
        }
        if (_editOnRelease && (p - _from).Length < 4) return;
        _editOnRelease = false;
        double dx = (p.X - _from.X) / PxPerMm, dy = (p.Y - _from.Y) / PxPerMm;
        double left = _start.Left, top = _start.Top, right = _start.Right, bottom = _start.Bottom;
        if (_grip == Grip.Move)
        {
            // Keep at least part of the item on the label so it can't be lost.
            left = Math.Clamp(Snap(left + dx, _start.Width, _doc.DesignLength), 1 - _start.Width, _doc.DesignLength - 1);
            top = Math.Clamp(Snap(top + dy, _start.Height, _doc.Width), 1 - _start.Height, _doc.Width - 1);
            (Selected.X, Selected.Y) = (Round(left), Round(top));
            return;
        }
        if (_grip is Grip.Left or Grip.TopLeft or Grip.BottomLeft) left = Math.Min(Math.Max(left + dx, 0), right - MinSize);
        if (_grip is Grip.Right or Grip.TopRight or Grip.BottomRight) right = Math.Max(Math.Min(right + dx, _doc.DesignLength), left + MinSize);
        if (_grip is Grip.Top or Grip.TopLeft or Grip.TopRight) top = Math.Min(Math.Max(top + dy, 0), bottom - MinSize);
        if (_grip is Grip.Bottom or Grip.BottomLeft or Grip.BottomRight) bottom = Math.Max(Math.Min(bottom + dy, _doc.Width), top + MinSize);
        (Selected.X, Selected.Y, Selected.Width, Selected.Height) = (Round(left), Round(top), Round(right - left), Round(bottom - top));
    }

    /// <summary>Sticks to the label's edges and centre when close.</summary>
    private static double Snap(double at, double size, double page)
    {
        foreach (var target in new[] { (page - size) / 2, 0, page - size })
            if (Math.Abs(at - target) < 0.4) return target;
        return at;
    }

    private static double Round(double mm) => Math.Round(mm, 2);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _grip = Grip.None;
        ReleaseMouseCapture();
        if (!_editOnRelease) return;
        _editOnRelease = false;
        EditRequested?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Selected is null) return;
        var step = Keyboard.Modifiers == ModifierKeys.Shift ? 1 : 0.25;
        switch (e.Key)
        {
            case Key.Left: Selected.X = Round(Selected.X - step); break;
            case Key.Right: Selected.X = Round(Selected.X + step); break;
            case Key.Up: Selected.Y = Round(Selected.Y - step); break;
            case Key.Down: Selected.Y = Round(Selected.Y + step); break;
            case Key.Escape: Selected = null; break;
            default: return;
        }
        e.Handled = true;
    }

    protected override Size MeasureOverride(Size s) => new(0, 0);
}
