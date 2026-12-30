using StickerBench.Labels;
using Xunit;

namespace StickerBench.Tests;

public class AlignTests
{
    private static LabelElement Item(double x, double width, ElementKind kind = ElementKind.QrCode) => new() { Kind = kind, Text = "a", X = x, Y = 0.5, Width = width, Height = 10 };

    private static double[] Places(LabelDocument doc, LabelElement e, double? drawn = null) =>
        [.. new[] { HorizontalAlign.Left, HorizontalAlign.Center, HorizontalAlign.Right }.Select(a => { doc.AlignAcross(e, a, drawn); return e.X; })];

    [Fact]
    public void Plain_labels_use_the_whole_length()
    {
        var doc = new LabelDocument { Length = 40, Width = 12 };
        Assert.Equal([1, 15, 29], Places(doc, Item(3, 10)));
        Assert.Equal([0.5, 0.5, 0.5], Places(doc, Item(3, 39)));
        Assert.Equal([-2, -2, -2], Places(doc, Item(3, 44)));
        Assert.Equal([-4, 10, 24], Places(doc, Item(3, 20), drawn: 10)); // a square code in a wide box
        var e = Item(3, 10);
        doc.AlignDown(e, VerticalAlign.Middle);
        Assert.Equal((3, 1), (e.X, e.Y));
    }

    [Fact]
    public void Each_side_of_a_two_sided_label_is_its_own_page()
    {
        var doc = new LabelDocument { Length = 74, Width = 12.5, Folded = true };
        Assert.Equal([1, 13.5, 26], Places(doc, Item(3, 10)));
        doc.SameOnBothSides = false;
        Assert.Equal([1, 13.5, 26], Places(doc, Item(3, 10)));
        Assert.Equal([38, 50.5, 63], Places(doc, Item(40, 10)));
    }

    [Fact]
    public void Round_stickers_centre_in_their_circle_and_stay_inside_it()
    {
        var doc = new LabelDocument();
        doc.Resize(LabelSize.RoundPair);
        doc.SameOnBothSides = false;
        foreach (var (x, centre) in new[] { (1.0, 7.2), (18.0, 20.8) })
        {
            var e = Item(x, 5);
            var p = Places(doc, e);
            Assert.Equal(centre, p[1] + 2.5, 2);
            Assert.Equal(centre - p[0], p[2] + 5 - centre, 1);
            Assert.InRange(centre - p[0], 4, 6.5);
        }
    }

    [Fact]
    public void Top_and_bottom_stay_where_the_printer_reaches()
    {
        double[] Down(double width, double height, double? drawn = null)
        {
            var doc = new LabelDocument { Width = width };
            var e = new LabelElement { Kind = ElementKind.Barcode, Width = 10, Height = height };
            return [.. Enum.GetValues<VerticalAlign>().Select(a => { doc.AlignDown(e, a, drawn); return e.Y; })];
        }
        Assert.Equal([1, 4, 7], Down(12, 4));
        Assert.Equal([1.5, 5.5, 9.5], Down(15, 4));
        Assert.Equal([0.5, 0.5, 0.5], Down(12, 11));
        Assert.Equal([-1, 2, 5], Down(12, 8, drawn: 4));
    }

    [Fact]
    public void Every_kind_of_item_moves_all_six_ways() => TestScan.Sta(() =>
    {
        var pixels = new byte[40 * 10];
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(40, 10, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, pixels, 40)));
        var png = new System.IO.MemoryStream();
        encoder.Save(png);
        foreach (var kind in Enum.GetValues<ElementKind>())
        {
            // The box covers most of the label, and what's drawn in it is smaller. Text only moves inside its box here.
            var e = new LabelElement { Kind = kind, Text = "Hi", Image = png.ToArray(), Dither = false, ShowText = false, FitText = false, FontSize = 10,
                X = 1, Y = 1, Width = kind is ElementKind.Text ? 38 : 20, Height = kind is ElementKind.Text ? 10 : 7 };
            var doc = new LabelDocument { Elements = { e } };
            (double X, double Y) Ink()
            {
                var d = LabelRenderer.Render(doc, 8).Dots;
                var on = (from y in Enumerable.Range(0, d.Height) from x in Enumerable.Range(0, d.Width) where d[x, y] select (x, y)).ToList();
                return (on.Average(p => p.x), on.Average(p => p.y));
            }
            var across = Enum.GetValues<HorizontalAlign>().Select(a => { doc.AlignAcross(e, a, LabelRenderer.DrawnSize(e).Width); return Ink().X; }).ToList();
            var down = Enum.GetValues<VerticalAlign>().Select(a => { doc.AlignDown(e, a, LabelRenderer.DrawnSize(e).Height); return Ink().Y; }).ToList();
            Assert.True(across[0] < across[1] - 20 && across[1] < across[2] - 20, $"{kind} across {string.Join(' ', across)}");
            Assert.True(down[0] < down[1] - 5 && down[1] < down[2] - 5, $"{kind} down {string.Join(' ', down)}");
        }
    });

    [Fact]
    public void Text_moves_inside_a_box_that_fills_the_label()
    {
        var doc = LabelDocument.Starter();
        var e = doc.Elements[0];
        doc.AlignAcross(e, HorizontalAlign.Right);
        Assert.Equal((1, HorizontalAlign.Right), (e.X, e.Align));
    }
}
