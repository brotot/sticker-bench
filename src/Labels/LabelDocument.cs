using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LabelMaker.Labels;

public enum ElementKind { Text, QrCode, Barcode, Image }
public enum HorizontalAlign { Left, Center, Right }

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
    private string _text = "", _font = "Segoe UI";
    private bool _bold, _italic, _fitText = true, _showText = true, _dither = true;
    private HorizontalAlign _align = HorizontalAlign.Center;
    private byte[]? _image;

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
    /// <summary>Prints a barcode's value underneath it.</summary>
    public bool ShowText { get => _showText; set => Set(ref _showText, value); }
    /// <summary>Shades photos with dots; off gives clean edges for logos and line art.</summary>
    public bool Dither { get => _dither; set => Set(ref _dither, value); }
    public byte[]? Image { get => _image; set => Set(ref _image, value); }

    public LabelElement Copy() => new()
    {
        Kind = Kind, X = X, Y = Y, Width = Width, Height = Height, Text = Text, Font = Font, FontSize = FontSize, FitText = FitText,
        Bold = Bold, Italic = Italic, Align = Align, ShowText = ShowText, Dither = Dither, Image = Image,
    };
}

public sealed class LabelDocument : Observable
{
    public const double MinLength = 10, MaxLength = 200, MinWidth = 6, MaxWidth = 15;

    private double _length = 40, _width = 12, _tail;
    private bool _folded, _sameOnBothSides = true;

    /// <summary>Millimetres along the feed direction (the long side, read left to right).</summary>
    public double Length { get => _length; set => Set(ref _length, Limit(value, MinLength, MaxLength, _length)); }
    /// <summary>Millimetres across the roll.</summary>
    public double Width { get => _width; set => Set(ref _width, Limit(value, MinWidth, MaxWidth, _width)); }
    /// <summary>The label folds across its middle, making two sides of half the length each.</summary>
    public bool Folded { get => _folded; set => Set(ref _folded, value); }
    /// <summary>Millimetres of unprinted tail after the label.</summary>
    public double Tail { get => _tail; set => Set(ref _tail, Limit(value, 0, 200, 0)); }
    /// <summary>On folded labels, design the first side only and print it on both.</summary>
    public bool SameOnBothSides { get => _sameOnBothSides; set => Set(ref _sameOnBothSides, value); }
    public ObservableCollection<LabelElement> Elements { get; init; } = [];

    [JsonIgnore] public bool Repeats => Folded && SameOnBothSides;
    /// <summary>The length items can be placed on: one side when both sides are the same.</summary>
    [JsonIgnore] public double DesignLength => Repeats ? Length / 2 : Length;
    [JsonIgnore] public LabelSize Size => new(Length, Width, Folded, Tail);

    /// <summary>Changes the label and scales its items to keep the layout.</summary>
    public void Resize(LabelSize size)
    {
        double oldL = DesignLength, oldW = Width;
        (Length, Width, Folded, Tail) = (size.Length, size.Width, size.Folded, size.Tail);
        double fx = DesignLength / oldL, fy = Width / oldW;
        if (fx == 1 && fy == 1) return;
        foreach (var e in Elements)
        {
            (e.X, e.Y) = (Math.Round(e.X * fx, 2), Math.Round(e.Y * fy, 2));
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
                copy.X = Math.Round(e.X + half, 2);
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
