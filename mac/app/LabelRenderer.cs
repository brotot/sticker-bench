using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StickerBench.Printer;
using ZXing;
using ZXing.Common;
using ZXing.OneD;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace StickerBench.Labels;

public sealed record RenderedLabel(Bitmap1 Dots, IReadOnlyDictionary<LabelElement, string> Problems);

/// <summary>Draws a label to the exact dots that will be printed. The editor shows this same image.</summary>
public static class LabelRenderer
{
    public static RenderedLabel Render(LabelDocument doc, double dotsPerMm, DataRow? row = null)
    {
        var page = new Bitmap1(Dots(doc.Length, dotsPerMm), Dots(doc.Width, dotsPerMm));
        var problems = new Dictionary<LabelElement, string>();
        foreach (var item in doc.Elements)
        {
            var e = item;
            if (row is not null && item.Kind != ElementKind.Image)
            {
                e = item.Copy();
                e.Text = DataSheet.Fill(item.Text, row);
            }
            int w = Dots(e.Width, dotsPerMm), h = Dots(e.Height, dotsPerMm);
            int left = (int)Math.Round(e.X * dotsPerMm), top = (int)Math.Round(e.Y * dotsPerMm);
            string? problem = null;
            var dots = e.Kind switch
            {
                ElementKind.Text => DrawText(e, w, h, dotsPerMm),
                ElementKind.QrCode => DrawQr(e, w, h, out problem),
                ElementKind.Barcode => DrawBarcode(e, w, h, dotsPerMm, out problem),
                _ => DrawImage(e, w, h, out problem),
            };
            if (problem is not null) problems[item] = problem;
            if (dots is not null) Stamp(page, dots, left, top);
        }
        if (doc.Repeats)
        {
            int start = (int)Math.Round(doc.SecondSide * dotsPerMm), side = Math.Min(start, Dots(doc.SideLength, dotsPerMm));
            for (var y = 0; y < page.Height; y++)
                for (var x = side; x < page.Width; x++) page[x, y] = x >= start && x - start < side && page[x - start, y];
        }
        if (doc.Round)
        {
            // Nothing prints on the backing around the stickers.
            double r = doc.Spot / 2 * dotsPerMm, cy = page.Height / 2.0, left = doc.SideLength / 2 * dotsPerMm, right = page.Width - left;
            for (var y = 0; y < page.Height; y++)
                for (var x = 0; x < page.Width; x++)
                {
                    double dx = x + 0.5 - (x < page.Width / 2 ? left : right), dy = y + 0.5 - cy;
                    if (dx * dx + dy * dy > r * r) page[x, y] = false;
                }
        }
        return new(page, problems);
    }

    private static int Dots(double mm, double perMm) => Math.Max(1, (int)Math.Round(mm * perMm));

    private static void Stamp(Bitmap1 page, Bitmap1 part, int left, int top)
    {
        for (var y = Math.Max(0, -top); y < part.Height && y + top < page.Height; y++)
            for (var x = Math.Max(0, -left); x < part.Width && x + left < page.Width; x++)
                if (part[x, y]) page[x + left, y + top] = true;
    }

    /// <summary>The size a code or picture takes up in its box, where it's drawn centred at its own proportions.</summary>
    public static Size DrawnSize(LabelElement e)
    {
        var box = new Size(e.Width, e.Height);
        if (e.Kind == ElementKind.QrCode) return new(Math.Min(box.Width, box.Height), Math.Min(box.Width, box.Height));
        if (e.Kind != ElementKind.Image || e.Image is null) return box;
        try
        {
            var i = LoadImage(e.Image);
            var scale = Math.Min(box.Width / i.PixelSize.Width, box.Height / i.PixelSize.Height);
            return new(i.PixelSize.Width * scale, i.PixelSize.Height * scale);
        }
        catch (Exception ex) when (Unreadable(ex)) { return box; }
    }

    private static bool Unreadable(Exception ex) => ex is NotSupportedException or IOException or InvalidDataException or ArgumentException or InvalidOperationException;

    // ---- Text

    private static Bitmap1? DrawText(LabelElement e, int w, int h, double dotsPerMm)
    {
        if (string.IsNullOrWhiteSpace(e.Text)) return null;
        var size = e.FitText ? FitSize(e, w, h) : e.FontSize / 72 * 25.4 * dotsPerMm;
        var text = Layout(e, e.Text, size, w);
        var y = Math.Max(0, (h - text.Height) * e.AlignDown switch { VerticalAlign.Top => 0, VerticalAlign.Bottom => 1, _ => 0.5 });
        return Threshold(Gray(w, h, dc => dc.DrawText(text, new Point(0, y))), w, h);
    }

    private const string Substitute = "Helvetica Neue";
    private static readonly Lazy<HashSet<string>> Installed = new(() => FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>The Mac's fonts, in the order to list them.</summary>
    public static IEnumerable<string> Fonts => Installed.Value.Where(f => !f.StartsWith('.')).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>What a font is drawn with. Labels made on Windows may use fonts that macOS doesn't have.</summary>
    public static string FontFor(string name) => Installed.Value.Contains(name) ? name : Substitute;

    private static FormattedText Layout(LabelElement e, string value, double size, double width)
    {
        var face = new Typeface(new FontFamily(FontFor(e.Font)), e.Italic ? FontStyle.Italic : FontStyle.Normal, e.Bold ? FontWeight.Bold : FontWeight.Normal);
        return new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.Black)
        {
            MaxTextWidth = width,
            TextAlignment = e.Align switch
            {
                HorizontalAlign.Left => TextAlignment.Left,
                HorizontalAlign.Right => TextAlignment.Right,
                _ => TextAlignment.Center,
            },
        };
    }

    /// <summary>The largest size at which the text fits its box without breaking a word.</summary>
    private static double FitSize(LabelElement e, int w, int h)
    {
        const double sample = 100;
        var widest = Words(e.Text).Distinct().Select(word => Layout(e, word, sample, 1e6).WidthIncludingTrailingWhitespace).DefaultIfEmpty(0).Max() / sample;
        double low = 4, high = Math.Max(5, h * 1.5);
        for (var i = 0; i < 14; i++)
        {
            var mid = (low + high) / 2;
            if (widest * mid <= w && Layout(e, e.Text, mid, w).Height <= h) low = mid; else high = mid;
        }
        return low;
    }

    /// <summary>The pieces a line can't be broken inside. Chinese and Japanese can break after any character.</summary>
    private static IEnumerable<string> Words(string text)
    {
        var word = new System.Text.StringBuilder();
        foreach (var c in text.EnumerateRunes())
        {
            var space = System.Text.Rune.IsWhiteSpace(c);
            var alone = c.Value is >= 0x2E80 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFF00 and <= 0xFFEF or >= 0x20000 and <= 0x3FFFF;
            if ((space || alone) && word.Length > 0) { yield return word.ToString(); word.Clear(); }
            if (space) continue;
            word.Append(c.ToString());
            if (alone || c.Value == '-') { yield return word.ToString(); word.Clear(); }
        }
        if (word.Length > 0) yield return word.ToString();
    }

    // ---- Codes

    private static Bitmap1? DrawQr(LabelElement e, int w, int h, out string? problem)
    {
        problem = null;
        if (e.Text.Length == 0) { problem = "Enter a link or text for the QR code."; return null; }
        BitMatrix m;
        try
        {
            m = new QRCodeWriter().encode(e.Text, BarcodeFormat.QR_CODE, 0, 0, new Dictionary<EncodeHintType, object>
            {
                [EncodeHintType.MARGIN] = 0,
                [EncodeHintType.CHARACTER_SET] = "UTF-8",
                [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.L,
            });
        }
        catch (Exception ex) when (ex is WriterException or ArgumentException)
        {
            problem = "That's too much text for a QR code.";
            return null;
        }
        var module = Math.Min(w, h) / m.Width;
        if (module == 0) { problem = "This box is too small for the QR code. Make it bigger or shorten the text."; return null; }
        if (module < 2) problem = "This QR code may be too fine to scan. Make it bigger or shorten the text.";
        var page = new Bitmap1(w, h);
        int left = (w - m.Width * module) / 2, top = (h - m.Height * module) / 2;
        for (var y = 0; y < m.Height * module; y++)
            for (var x = 0; x < m.Width * module; x++)
                if (m[x / module, y / module]) page[left + x, top + y] = true;
        return page;
    }

    private static Bitmap1? DrawBarcode(LabelElement e, int w, int h, double dotsPerMm, out string? problem)
    {
        problem = null;
        if (e.Text.Length == 0) { problem = "Enter a value for the barcode."; return null; }
        BitMatrix m;
        try
        {
            m = new Code128Writer().encode(e.Text, BarcodeFormat.CODE_128, 0, 1, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 });
        }
        catch (Exception ex) when (ex is WriterException or ArgumentException)
        {
            problem = "Barcodes hold up to 80 plain letters, numbers and symbols, without accents or emoji.";
            return null;
        }
        var module = w / m.Width;
        if (module == 0) { problem = "This box is too narrow for the barcode. Widen it or shorten the value."; return null; }
        if (module < 2) problem = "This barcode may be too fine to scan. Widen it or shorten the value.";
        var textHeight = e.ShowText ? Math.Min(h / 3, (int)(3 * dotsPerMm)) : 0;
        var page = new Bitmap1(w, h);
        var left = (w - m.Width * module) / 2;
        for (var x = 0; x < m.Width * module; x++)
            if (m[x / module, 0])
                for (var y = 0; y < h - textHeight; y++) page[left + x, y] = true;
        if (textHeight > 0)
        {
            var caption = new LabelElement { Kind = ElementKind.Text, Text = e.Text, Font = e.Font };
            if (DrawText(caption, w, textHeight, dotsPerMm) is { } dots) Stamp(page, dots, 0, h - textHeight);
        }
        return page;
    }

    // ---- Pictures

    private static Bitmap1? DrawImage(LabelElement e, int w, int h, out string? problem)
    {
        problem = null;
        if (e.Image is null) { problem = "This picture is missing."; return null; }
        Bitmap source;
        try { source = LoadImage(e.Image); }
        catch (Exception ex) when (Unreadable(ex))
        {
            problem = "This picture can't be read.";
            return null;
        }
        var scale = Math.Min((double)w / source.PixelSize.Width, (double)h / source.PixelSize.Height);
        double iw = source.PixelSize.Width * scale, ih = source.PixelSize.Height * scale;
        var gray = Gray(w, h, dc => dc.DrawImage(source, new Rect((w - iw) / 2, (h - ih) / 2, iw, ih)));
        return e.Dither ? DitherDots(gray, w, h) : Threshold(gray, w, h);
    }

    private static byte[]? _cachedBytes;
    private static Bitmap? _cachedImage;

    public static Bitmap LoadImage(byte[] bytes)
    {
        if (ReferenceEquals(bytes, _cachedBytes)) return _cachedImage!;
        Bitmap image;
        try { image = new Bitmap(new MemoryStream(bytes)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Such as TIFF pictures on labels made on Windows.
            image = new Bitmap(new MemoryStream(Native.ToPng(bytes) ?? throw new InvalidDataException("This picture can't be read.", e)));
        }
        (_cachedBytes, _cachedImage) = (bytes, image);
        return image;
    }

    /// <summary>The picture as it should be kept in a label, so both the Mac and the Windows app can open it.</summary>
    public static byte[] Portable(byte[] bytes)
    {
        ReadOnlySpan<byte> b = bytes;
        var common = b.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) || b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || b.StartsWith("GIF8"u8) || b.StartsWith("BM"u8);
        return common ? bytes : Native.ToPng(bytes) ?? throw new InvalidDataException("This picture can't be read.");
    }

    private static byte[] Gray(int w, int h, Action<DrawingContext> draw)
    {
        var box = new Rect(0, 0, w, h);
        using var target = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        using (var dc = target.CreateDrawingContext())
        {
            dc.FillRectangle(Brushes.White, box);
            using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            using (dc.PushClip(box)) draw(dc);
        }
        var px = new byte[w * h * 4];
        unsafe { fixed (byte* p = px) target.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, px.Length, w * 4); }
        int blue = target.Format == PixelFormat.Rgba8888 ? 2 : 0, red = 2 - blue;
        var gray = new byte[w * h];
        for (var i = 0; i < gray.Length; i++)
            gray[i] = (byte)((px[i * 4 + blue] * 114 + px[i * 4 + 1] * 587 + px[i * 4 + red] * 299) / 1000);
        return gray;
    }

    private static Bitmap1 Threshold(byte[] gray, int w, int h)
    {
        var page = new Bitmap1(w, h);
        for (var i = 0; i < gray.Length; i++) if (gray[i] < 140) page[i % w, i / w] = true;
        return page;
    }

    private static Bitmap1 DitherDots(byte[] gray, int w, int h)
    {
        var v = Array.ConvertAll(gray, g => (float)g);
        var page = new Bitmap1(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var black = v[i] < 128;
                page[x, y] = black;
                var error = v[i] - (black ? 0 : 255);
                if (x + 1 < w) v[i + 1] += error * 7 / 16;
                if (y + 1 >= h) continue;
                if (x > 0) v[i + w - 1] += error * 3 / 16;
                v[i + w] += error * 5 / 16;
                if (x + 1 < w) v[i + w + 1] += error / 16;
            }
        return page;
    }
}
