using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace StickerBench.Printer;

/// <param name="Id">macOS gives each device an identifier of its own instead of its Bluetooth address.</param>
public sealed record FoundPrinter(string Name, string Id);

/// <summary>Passes what the Swift library reports on to whoever is waiting for it.</summary>
internal static class MacBluetooth
{
    private const int StateChanged = 1, Found = 2, Ready = 3, Closed = 4, Data = 5, Sent = 6;
    private const int Unsupported = 2, Unauthorized = 3, Off = 4, On = 5;
    private static readonly Lock Starting = new();
    private static bool _started;
    private static int _last;
    private static readonly ConcurrentDictionary<int, BleTransport> Connections = [];

    private static event Action? StateMoved;
    internal static event Action<string, string, bool>? DeviceSeen;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnEvent(int kind, int number, byte* bytes, int count)
    {
        try
        {
            var data = count > 0 ? new ReadOnlySpan<byte>(bytes, count).ToArray() : [];
            switch (kind)
            {
                case StateChanged: StateMoved?.Invoke(); break;
                case Found when Encoding.UTF8.GetString(data).Split('\t', 3) is [var id, var service, var name]: DeviceSeen?.Invoke(id, name, service == "1"); break;
                case Ready when Connections.TryGetValue(number, out var t): t.OnReady(); break;
                case Data when Connections.TryGetValue(number, out var t): t.OnData(data); break;
                case Sent when Connections.TryGetValue(number, out var t): t.OnSent(); break;
                case Closed when Connections.TryRemove(number, out var t): t.OnClosed(); break;
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e); } // an exception must not cross into Swift
    }

    private static unsafe void Start() => Native.sb_start(&OnEvent);

    /// <summary>Waits for Bluetooth to be ready. The first time, that includes the person answering macOS's question.</summary>
    internal static async Task EnsureOnAsync(CancellationToken cancel = default)
    {
        var permission = Native.sb_permission();
        if (permission == -1) throw new PrinterException("Bluetooth only works from the finished app. Build it with mac/build.sh and open that.");
        var moved = new SemaphoreSlim(0);
        void Moved() => moved.Release();
        StateMoved += Moved;
        try
        {
            lock (Starting)
            {
                if (!_started) Start();
                _started = true;
            }
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(permission == 0 ? 120 : 5);
            while (true)
            {
                switch (Native.sb_state())
                {
                    case On: return;
                    case Off: throw new PrinterException("Bluetooth is off. Turn it on in System Settings, then try again.");
                    case Unauthorized: throw new PrinterException("Sticker Bench isn't allowed to use Bluetooth. Turn it on in System Settings, under Privacy & Security, Bluetooth.");
                    case Unsupported: throw new PrinterException("This Mac doesn't have Bluetooth.");
                }
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) throw new PrinterException("Bluetooth didn't start. Try again in a moment.");
                await moved.WaitAsync(left, cancel);
            }
        }
        finally { StateMoved -= Moved; }
    }

    internal static int Register(BleTransport t)
    {
        var number = Interlocked.Increment(ref _last);
        Connections[number] = t;
        return number;
    }

    internal static void Forget(int number) => Connections.TryRemove(number, out _);
}

public static partial class PrinterFinder
{
    /// <summary>Listens for printers. Stops shortly after the first one so a second can also be seen.</summary>
    public static async Task<List<FoundPrinter>> ScanAsync(TimeSpan limit, CancellationToken cancel = default)
    {
        await MacBluetooth.EnsureOnAsync(cancel);
        var found = new ConcurrentDictionary<string, FoundPrinter>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Seen(string id, string name, bool service)
        {
            if (!service && !LooksLikePrinter(name)) return;
            found.TryAdd(id, new(name, id));
            first.TrySetResult();
        }
        MacBluetooth.DeviceSeen += Seen;
        Native.sb_scan(1);
        try
        {
            await Task.WhenAny(first.Task, Task.Delay(limit, cancel));
            if (first.Task.IsCompleted) await Task.Delay(1200, cancel);
            cancel.ThrowIfCancellationRequested();
        }
        finally
        {
            Native.sb_scan(0);
            MacBluetooth.DeviceSeen -= Seen;
        }
        return [.. found.Values.OrderBy(p => p.Name)];
    }
}

public sealed class BleTransport : ITransport
{
    private readonly int _number;
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lock _lock = new();
    private TaskCompletionSource<bool>? _sent;
    private bool _closed;

    public event Action<byte[]>? Received;
    public event Action? Closed;

    private BleTransport() => _number = MacBluetooth.Register(this);

    public static async Task<BleTransport> OpenAsync(string id)
    {
        await MacBluetooth.EnsureOnAsync();
        for (var attempt = 1; ; attempt++)
        {
            var t = new BleTransport();
            Native.sb_connect(id, t._number);
            // macOS itself never gives up on connecting.
            if (await Task.WhenAny(t._ready.Task, Task.Delay(8000)) == t._ready.Task && await t._ready.Task) return t;
            await t.DisposeAsync();
            if (attempt >= 3) throw new PrinterException("Couldn't connect to the printer. Make sure it's on, nearby, and not connected to the NIIMBOT phone app.");
            await Task.Delay(500);
        }
    }

    internal void OnReady() => _ready.TrySetResult(true);
    internal void OnData(byte[] data) => Received?.Invoke(data);
    internal void OnSent() { lock (_lock) _sent?.TrySetResult(true); }

    internal void OnClosed()
    {
        lock (_lock)
        {
            _closed = true;
            _sent?.TrySetResult(false);
        }
        _ready.TrySetResult(false);
        Closed?.Invoke();
    }

    public async Task SendAsync(byte[] data)
    {
        await _one.WaitAsync();
        try
        {
            TaskCompletionSource<bool> sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_lock)
            {
                if (_closed) throw new IOException("The Bluetooth connection is closed.");
                _sent = sent;
            }
            Write(data);
            bool ok;
            try { ok = await sent.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException e)
            {
                Native.sb_disconnect(_number); // part of it may have gone out, so nothing sent after it would make sense
                throw new IOException("The printer stopped taking data.", e);
            }
            if (!ok) throw new IOException("The Bluetooth connection closed.");
        }
        finally { _one.Release(); }
    }

    private unsafe void Write(byte[] data) { fixed (byte* p = data) Native.sb_send(p, data.Length, _number); }

    public ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            _closed = true;
            _sent?.TrySetResult(false);
        }
        MacBluetooth.Forget(_number);
        Native.sb_disconnect(_number);
        return ValueTask.CompletedTask;
    }
}
