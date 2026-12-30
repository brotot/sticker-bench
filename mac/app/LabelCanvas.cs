using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StickerBench.Printer;

namespace StickerBench.Labels;

/// <summary>Shows the label dot for dot and lets items be moved and resized.</summary>
public sealed class LabelCanvas : Control
{
    private const double Pad = 36, Handle = 9, MinSize = 2;
    private enum Grip { None, Move, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

    private LabelDocument _doc = new();
    private LabelElement? _selected;
    private RenderedLabel? _rendered;
    private WriteableBitmap? _image;
    private double _headMm = 12;
    private Grip _grip;
    private Point _from;
    private Rect _start;
    private bool _editOnRelease, _dragging;

    public event Action? SelectionChanged;
    public event Action? EditRequested;

    public LabelCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        FocusAdorner = null;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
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
        var image = new WriteableBitmap(new PixelSize(d.Width, d.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var to = image.Lock())
        {
            var line = new int[d.Width];
            for (var y = 0; y < d.Height; y++)
            {
                for (var x = 0; x < d.Width; x++) line[x] = d[x, y] ? unchecked((int)0xFF000000) : -1;
                System.Runtime.InteropServices.Marshal.Copy(line, 0, to.Address + y * to.RowBytes, d.Width);
            }
        }
        _image = image;
        InvalidateVisual();
    }

    private double PxPerMm => Math.Max(1, Math.Min((Bounds.Width - 2 * Pad) / (_doc.Length + _doc.Tail), Math.Min((Bounds.Height - 2 * Pad) / _doc.Width, 22)));
    private Point Origin => new((Bounds.Width - (_doc.Length + _doc.Tail) * PxPerMm) / 2, (Bounds.Height - _doc.Width * PxPerMm) / 2);

    private Rect Box(LabelElement e)
    {
        var (o, s) = (Origin, PxPerMm);
        return new Rect(o.X + e.X * s, o.Y + e.Y * s, e.Width * s, e.Height * s);
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (_image is null) return;
        var (o, s) = (Origin, PxPerMm);
        var label = new Rect(o.X, o.Y, _doc.Length * s, _doc.Width * s);
        if (_doc.Tail > 0)
        {
            var tail = new Rect(label.Right - 6, label.Y + label.Height * 0.25, _doc.Tail * s + 6, label.Height * 0.5);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(110, 200, 200, 200)), null, tail, 4, 4);
        }
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1);
        Geometry shape = Rounded(label);
        if (_doc.Round)
        {
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(50, 160, 160, 160)), outline, shape); // the backing
            var r = _doc.Spot / 2 * s;
            var cy = label.Y + label.Height / 2;
            var cx = _doc.SideLength / 2 * s;
            shape = new GeometryGroup { Children = { Circle(label.X + cx, cy, r), Circle(label.Right - cx, cy, r) } };
        }
        else if (_doc.Strip)
        {
            var side = _doc.Side * s;
            shape = new CombinedGeometry(GeometryCombineMode.Union, Rounded(new(label.X, label.Y, side, label.Height)), Rounded(new(label.Right - side, label.Y, side, label.Height)));
            shape = new CombinedGeometry(GeometryCombineMode.Union, shape, new RectangleGeometry(new(label.X + side - 6, label.Y + label.Height / 3, label.Width - 2 * side + 12, label.Height / 3)));
        }
        dc.DrawGeometry(Brushes.White, outline, shape);
        var clip = dc.PushGeometryClip(shape);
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
            dc.DrawLine(new Pen(Brushes.Gray, 1, DashStyle.Dash), new Point(x, label.Y), new Point(x, label.Bottom));
        }
        clip.Dispose();

        if (_selected is null) return;
        var accent = new SolidColorBrush(Application.Current?.PlatformSettings?.GetColorValues().AccentColor1 ?? Colors.DodgerBlue);
        var box = Box(_selected);
        dc.DrawRectangle(null, new Pen(accent, 1.5), box);
        foreach (var (_, p) in Handles(box))
            dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(p.X - Handle / 2, p.Y - Handle / 2, Handle, Handle));
    }

    private static RectangleGeometry Rounded(Rect r) => new(r, 6, 6);
    private static EllipseGeometry Circle(double x, double y, double r) => new(new Rect(x - r, y - r, 2 * r, 2 * r));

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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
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
        _dragging = true;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (!_dragging || Selected is null)
        {
            Cursor = new Cursor(HitGrip(p) switch
            {
                Grip.TopLeft or Grip.BottomRight => StandardCursorType.TopLeftCorner,
                Grip.TopRight or Grip.BottomLeft => StandardCursorType.TopRightCorner,
                Grip.Left or Grip.Right => StandardCursorType.SizeWestEast,
                Grip.Top or Grip.Bottom => StandardCursorType.SizeNorthSouth,
                Grip.Move => StandardCursorType.SizeAll,
                _ => StandardCursorType.Arrow,
            });
            return;
        }
        if (_editOnRelease && Point.Distance(p, _from) < 4) return;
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

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        (_grip, _dragging) = (Grip.None, false);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        (_grip, _dragging) = (Grip.None, false);
        e.Pointer.Capture(null);
        if (!_editOnRelease) return;
        _editOnRelease = false;
        EditRequested?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Selected is null || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        var step = e.KeyModifiers == KeyModifiers.Shift ? 1 : 0.25;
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

    protected override Size MeasureOverride(Size s) => default;
}
