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
        doc.AlignMiddle(e);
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
    public void Text_moves_inside_a_box_that_fills_the_label()
    {
        var doc = LabelDocument.Starter();
        var e = doc.Elements[0];
        doc.AlignAcross(e, HorizontalAlign.Right);
        Assert.Equal((1, HorizontalAlign.Right), (e.X, e.Align));
    }
}
