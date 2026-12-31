using System.Runtime.InteropServices;

namespace StickerBench;

/// <summary>The Swift library in mac/native.</summary>
internal static unsafe partial class Native
{
    private const string Lib = "libStickerBenchNative.dylib";

    [LibraryImport(Lib)] internal static partial int sb_permission();
    [LibraryImport(Lib)] internal static partial void sb_start(delegate* unmanaged[Cdecl]<int, int, byte*, int, void> events);
    [LibraryImport(Lib)] internal static partial int sb_state();
    [LibraryImport(Lib)] internal static partial void sb_scan(int on);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial void sb_connect(string id, int number);
    [LibraryImport(Lib)] internal static partial void sb_disconnect(int number);
    [LibraryImport(Lib)] internal static partial void sb_send(byte* bytes, int count, int number);
    [LibraryImport(Lib)] private static partial byte* sb_to_png(byte* bytes, int count, int* size);
    [LibraryImport(Lib)] private static partial void sb_free(byte* p);

    /// <summary>Converts any picture macOS can read, such as HEIC or TIFF. Null when it can't.</summary>
    internal static byte[]? ToPng(byte[] picture)
    {
        if (picture.Length == 0) return null;
        int size;
        byte* png;
        fixed (byte* p = picture) png = sb_to_png(p, picture.Length, &size);
        if (png is null) return null;
        try { return new ReadOnlySpan<byte>(png, size).ToArray(); }
        finally { sb_free(png); }
    }
}
