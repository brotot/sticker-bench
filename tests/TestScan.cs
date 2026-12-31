using StickerBench.Printer;

namespace StickerBench.Tests;

static class TestScan
{
    public static string? Read(Bitmap1 b)
    {
        const int quiet = 40;
        int w = b.Width + 2 * quiet, h = b.Height + 2 * quiet;
        var lum = Enumerable.Repeat((byte)255, w * h).ToArray();
        for (var y = 0; y < b.Height; y++) for (var x = 0; x < b.Width; x++) if (b[x, y]) lum[(y + quiet) * w + x + quiet] = 0;
        var reader = new ZXing.BarcodeReaderGeneric { Options = { TryHarder = true } };
        return reader.Decode(new ZXing.RGBLuminanceSource(lum, w, h, ZXing.RGBLuminanceSource.BitmapFormat.Gray8))?.Text;
    }
}
