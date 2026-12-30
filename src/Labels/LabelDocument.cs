using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace StickerBench.Labels;

public enum ElementKind { Text, QrCode, Barcode, Image }
public enum HorizontalAlign { Left, Center, Right }
public enum VerticalAlign { Top, Middle, Bottom }

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }
}

/// <summary>One item on a label. Positions and sizes are millimetres from the label's top left.</summary>
public sealed class LabelElement : Observable
{
    private double _x, _y, _width = 10, _height = 10, _fontSize = 12;
    private string _text = "", _font = DefaultFont;
    private bool _bold, _italic, _fitText = true, _showText = true, _dither = true;
    private HorizontalAlign _align = HorizontalAlign.Center;
    private VerticalAlign _alignDown = VerticalAlign.Middle;
    private byte[]? _image;

    /// <summary>The font for new text. The Mac app sets its own.</summary>
    public static string DefaultFont { get; set; } = "Segoe UI";

    public ElementKind Kind { get; init; }
    public double X { get => _x; set => Set(ref _x, value); }
    public double Y { get => _y; set => Set(ref _y, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    public double Height { get => _height; set => Set(ref _height, value); }
    public string Text { get => _text; set => Set(ref _text, value ?? ""); }
    public string Font { get => _font; set { if (!string.IsNullOrEmpty(value)) Set(ref _font, value); } }
    /// <summary>Points; used only when <see cref="FitText"/> is off.</summary>
    public double FontSize { get => _fontSize; set => Set(ref _fontSize, double.IsFinite(value) ? Math.Clamp(value, 3, 120) : 12); }
    public bool FitText { get => _fitText; set => Set(ref _fitText, value); }
    public bool Bold { get => _bold; set => Set(ref _bold, value); }
    public bool Italic { get => _italic; set => Set(ref _italic, value); }
    public HorizontalAlign Align { get => _align; set => Set(ref _align, value); }
    /// <summary>Where text sits between the top and bottom of its box.</summary>
    public VerticalAlign AlignDown { get => _alignDown; set => Set(ref _alignDown, value); }
    /// <summary>Prints a barcode's value underneath it.</summary>
    public bool ShowText { get => _showText; set => Set(ref _showText, value); }
    /// <summary>Shades photos with dots; off gives clean edges for logos and line art.</summary>
    public bool Dither { get => _dither; set => Set(ref _dither, value); }
    public byte[]? Image { get => _image; set => Set(ref _image, value); }

    public LabelElement Copy() => new()
    {
        Kind = Kind, X = X, Y = Y, Width = Width, Height = Height, Text = Text, Font = Font, FontSize = FontSize, FitText = FitText,
        Bold = Bold, Italic = Italic, Align = Align, AlignDown = AlignDown, ShowText = ShowText, Dither = Dither, Image = Image,
    };
}

public sealed class LabelDocument : Observable
{
    public const double MinLength = 10, MaxLength = 200, MinWidth = 6, MaxWidth = 200;

    private double _length = 40, _width = 12, _tail, _spot, _pitch, _side;
    private string? _dataFile;
    private bool _folded, _upright, _sameOnBothSides = true;

    /// <summary>Millimetres from left to right as the label is read. This runs along the roll unless the label is upright.</summary>
    public double Length { get => _length; set => Set(ref _length, Limit(value, MinLength, MaxLength, _length)); }
    /// <summary>Millimetres from top to bottom as the label is read.</summary>
    public double Width { get => _width; set => Set(ref _width, Limit(value, MinWidth, MaxWidth, _width)); }
    /// <summary>The label leaves the printer top first, as on wide printers. Others leave it sideways.</summary>
    public bool Upright { get => _upright; set => Set(ref _upright, value); }
    /// <summary>The label folds across its middle, making two sides of half the length each.</summary>
    public bool Folded { get => _folded; set => Set(ref _folded, value); }
    /// <summary>Millimetres of unprinted tail after the label.</summary>
    public double Tail { get => _tail; set => Set(ref _tail, Limit(value, 0, 200, 0)); }
    /// <summary>Diameter of each sticker on a pair of round ones, which sit side by side along the length; 0 for other labels.</summary>
    public double Spot { get => _spot; set => Set(ref _spot, Limit(value, 0, MaxWidth, 0)); }
    /// <summary>Distance between the centres of a pair of round stickers; 0 puts them at the very ends of the label.</summary>
    public double Pitch { get => _pitch; set => Set(ref _pitch, Limit(value, 0, MaxLength, 0)); }
    /// <summary>Length of each end on jewelry tags, which have a thin strip between two ends; 0 for other labels.</summary>
    public double Side { get => _side; set => Set(ref _side, Limit(value, 0, MaxLength, 0)); }
    /// <summary>On labels with two sides, design the first side only and print it on both.</summary>
    public bool SameOnBothSides { get => _sameOnBothSides; set => Set(ref _sameOnBothSides, value); }
    /// <summary>A spreadsheet to print one label per row from. Its columns appear in items as {Column}.</summary>
    public string? DataFile { get => _dataFile; set => Set(ref _dataFile, string.IsNullOrWhiteSpace(value) ? null : value); }
    public ObservableCollection<LabelElement> Elements { get; init; } = [];

    [JsonIgnore] public bool Round => Spot > 0 && Spot <= Length / 2 && Spot <= Width && (Pitch == 0 || (Pitch >= Spot && Pitch + Spot <= Length));
    [JsonIgnore] public bool Strip => !Round && Side > 0 && Side < Length / 2;
    /// <summary>Two folding sides, two ends or two round stickers.</summary>
    [JsonIgnore] public bool Paired => Folded || Round || Strip;
    [JsonIgnore] public bool Repeats => Paired && SameOnBothSides;
    [JsonIgnore] public double SideLength => Round ? (Pitch > 0 ? Length - Pitch : Spot) : Strip ? Side : Length / 2;
    /// <summary>Where the second side starts.</summary>
    [JsonIgnore] public double SecondSide => Length - SideLength;
    /// <summary>The length items can be placed on: one side when both sides are the same.</summary>
    [JsonIgnore] public double DesignLength => Repeats ? SideLength : Length;
    [JsonIgnore] public LabelSize Size => new(Length, Width, Folded, Tail, Spot, Side, Pitch, Upright);
    /// <summary>Millimetres across the print head.</summary>
    [JsonIgnore] public double Across => Upright ? Length : Width;
    /// <summary>A good place for a new item: the largest square inside a round sticker, or the label less a small margin.</summary>
    [JsonIgnore] public Rect Place => Round ? Inside(0) : new(1, 1, DesignLength - 2, Width - 2);

    private Rect Inside(double start)
    {
        if (!Round) return new(0, 0, DesignLength, Width);
        var side = Spot / Math.Sqrt(2);
        return new(start + (SideLength - side) / 2, (Width - side) / 2, side, side);
    }

    /// <summary>The area an item is laid out in, so it can be carried over to another label shape.</summary>
    private Rect Area(bool second) => Repeats || !Paired ? Inside(0)
        : Round ? Inside(second ? SecondSide : 0)
        : new(second ? SecondSide : 0, 0, SideLength, Width);

    private Rect AreaOf(LabelElement e) => Area(Paired && !SameOnBothSides && e.X + e.Width / 2 >= Length / 2);

    /// <summary>
    /// Moves an item to the left, centre or right of the label, or of the side it's on. Edges keep a small margin,
    /// because prints land a little differently each time.
    /// </summary>
    /// <param name="drawnWidth">How much of the item's box is drawn in, when that's less than all of it.</param>
    /// <param name="headMm">How much of the label's middle the printer covers.</param>
    public void AlignAcross(LabelElement e, HorizontalAlign to, double? drawnWidth = null, double headMm = 12)
    {
        var area = AreaOf(e);
        e.X = PlaceAlong(area.X, area.Width, e.Width, drawnWidth, Round ? 0 : Upright && !Paired ? Math.Max(1, (area.Width - headMm) / 2) : 1, (int)to);
        if (e.Kind == ElementKind.Text) e.Align = to; // the words move too when their box already fills the label
    }

    /// <summary>Moves an item to the top, middle or bottom of what the printer can reach on the label.</summary>
    public void AlignDown(LabelElement e, VerticalAlign to, double? drawnHeight = null, double headMm = 12)
    {
        var area = AreaOf(e);
        e.Y = PlaceAlong(area.Y, area.Height, e.Height, drawnHeight, Round ? 0 : Upright ? 1 : Math.Max(1, (area.Height - headMm) / 2), (int)to);
        if (e.Kind == ElementKind.Text) e.AlignDown = to;
    }

    /// <param name="to">0 for the start, 1 for the centre, 2 for the end.</param>
    private static double PlaceAlong(double start, double length, double size, double? drawnSize, double margin, int to)
    {
        double drawn = Math.Min(drawnSize ?? size, size), room = length - drawn;
        margin = Math.Min(margin, room / 2); // an item that's too big is centred
        return Math.Round(start + to switch { 0 => margin, 2 => room - margin, _ => room / 2 } - (size - drawn) / 2, 2);
    }

    /// <summary>Changes the label and scales its items to keep the layout.</summary>
    public void Resize(LabelSize size)
    {
        if (size == Size) return;
        var middle = Length / 2;
        var wasPaired = Paired;
        Rect whole = new(0, 0, Length, Width), first = Area(false), other = Area(true);
        (Length, Width, Folded, Tail, Spot, Side, Pitch, Upright) = (size.Length, size.Width, size.Folded, size.Tail, size.Spot, size.Side, size.Pitch, size.Upright);
        if (!wasPaired) SameOnBothSides = true;
        var apart = wasPaired && !SameOnBothSides; // each side has its own items
        foreach (var e in Elements)
        {
            var second = apart && e.X + e.Width / 2 >= middle;
            var from = apart && !Paired ? whole : second ? other : first;
            var to = Area(second);
            double fx = to.Width / from.Width, fy = to.Height / from.Height;
            (e.X, e.Y) = (Math.Round(to.X + (e.X - from.X) * fx, 2), Math.Round(to.Y + (e.Y - from.Y) * fy, 2));
            (e.Width, e.Height) = (Math.Round(e.Width * fx, 2), Math.Round(e.Height * fy, 2));
            if (e.Kind != ElementKind.QrCode) continue;
            // Codes are square, so a stretched box would only waste space.
            e.Width = e.Height = Math.Min(e.Width, e.Height);
        }
    }

    /// <summary>Switches between one repeated design and separate sides without changing what prints.</summary>
    public void SetSameOnBothSides(bool same)
    {
        if (same == SameOnBothSides) return;
        var half = Length / 2;
        if (same)
        {
            foreach (var e in Elements.Where(e => e.X + e.Width / 2 >= half).ToList()) Elements.Remove(e);
        }
        else
        {
            foreach (var e in Elements.ToList())
            {
                var copy = e.Copy();
                copy.X = Math.Round(e.X + SecondSide, 2);
                Elements.Add(copy);
            }
        }
        SameOnBothSides = same;
    }

    private static double Limit(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static LabelDocument FromJson(string json)
    {
        try
        {
            var doc = JsonSerializer.Deserialize<LabelDocument>(json, Json);
            if (doc?.Elements is not null && doc.Elements.All(e => e is not null)) return doc;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("This file isn't a label, or it's damaged.", e);
        }
        throw new InvalidDataException("This file isn't a label, or it's damaged.");
    }

    public static LabelDocument Starter()
    {
        var doc = new LabelDocument();
        doc.Elements.Add(new LabelElement { Kind = ElementKind.Text, Text = "Label", X = 1, Y = 1, Width = 38, Height = 10, Bold = true });
        return doc;
    }
}
