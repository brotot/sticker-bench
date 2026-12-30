using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace StickerBench.Tests;

/// <summary>Runs drawing and window code with the app's real fonts and drawing, but without showing anything.</summary>
public static class Drawing
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(Drawing));

    public static void Sta(Action test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();
    public static Task StaAsync(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, CancellationToken.None);

    public static byte[] BlackPng(int width, int height)
    {
        using var image = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var to = image.Lock())
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++) System.Runtime.InteropServices.Marshal.WriteInt32(to.Address + y * to.RowBytes + x * 4, unchecked((int)0xFF000000));
        var png = new MemoryStream();
        image.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }
}
