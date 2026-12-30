using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StickerBench.Tests;

/// <summary>What the shared tests need from Windows. The Mac's version is in mac/tests.</summary>
static class Drawing
{
    /// <summary>Runs drawing code on the kind of thread it needs.</summary>
    public static void Sta(Action test)
    {
        Exception? error = null;
        var t = new Thread(() => { try { test(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    public static byte[] BlackPng(int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width)));
        var png = new MemoryStream();
        encoder.Save(png);
        return png.ToArray();
    }
}
