using System.Threading.Channels;

namespace StickerBench.Printer;

public interface ITransport : IAsyncDisposable
{
    event Action<byte[]>? Received;
    event Action? Closed;
    Task SendAsync(byte[] data);
}

public sealed record PrinterState(PrinterModel Model, string Serial, int? BatteryPercent, RollInfo? Roll)
{
    /// <summary>Null when it isn't known. See <see cref="PowerWatcher"/>.</summary>
    public bool? PluggedIn { get; init; }
    /// <summary>Null when the printer doesn't say, or says it in a way that can't be told apart.</summary>
    public Version? Firmware { get; init; }
}

/// <summary>What the chip in a label roll says.</summary>
public sealed record RollInfo(string Code, int Total, int Used, byte LabelType)
{
    public int Left => Math.Max(0, Total - Used);
}

public sealed class NiimbotClient : IAsyncDisposable
{
    private readonly ITransport _transport;
    private readonly PacketReader _reader = new();
    private readonly Channel<Packet> _inbox = Channel.CreateUnbounded<Packet>();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closed = new();
    private readonly PowerWatcher _power = new();
    private int _lastPageIndex;

    public PrinterState? State { get; private set; }
    public bool IsOpen => !_closed.IsCancellationRequested;
    public event Action? Closed;

    /// <summary>Longest silence, without progress, before a print is reported as stuck.</summary>
    internal TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(15);
    internal TimeSpan? RowDelay { get; init; }
    internal TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public NiimbotClient(ITransport transport)
    {
        _transport = transport;
        transport.Received += OnReceived;
        transport.Closed += OnClosed;
    }

    private void OnReceived(byte[] bytes)
    {
        lock (_reader)
        {
            foreach (var p in _reader.Feed(bytes))
            {
                if (p.Command == Cmd.PageIndex && p.Data.Length >= 2) Volatile.Write(ref _lastPageIndex, U16(p.Data, 0));
                _inbox.Writer.TryWrite(p);
            }
        }
    }

    private void OnClosed()
    {
        if (_closed.IsCancellationRequested) return;
        _closed.Cancel();
        Closed?.Invoke();
    }

    public async Task<PrinterState> InitializeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var connect = await RequestAsync(Cmd.Connect, [1]);
            var protocol = connect.Data.FirstOrDefault() switch
            {
                2 => 1,
                3 => ProtocolFromStatus((await RequestAsync(Cmd.StatusData, [1])).Data),
                _ => 0,
            };
            var idData = (await RequestAsync(Cmd.PrinterInfo, [8])).Data;
            var id = idData.Length == 1 ? idData[0] << 8 : U16(idData, 0);
            var model = PrinterModel.Find(id, protocol)
                ?? throw new PrinterException($"This printer (model number {id}) isn't supported yet.");
            State = new PrinterState(model, "", null, null);

            var serial = await TryRequestAsync(Cmd.PrinterInfo, [11]);
            State = State with { Serial = serial is null ? "" : System.Text.Encoding.ASCII.GetString(serial.Data) };
            var firmware = await TryRequestAsync(Cmd.PrinterInfo, [9]);
            State = State with { Firmware = firmware is null ? null : Firmware.Read(firmware.Data, model.Majors) };
            await RefreshCoreAsync();
            return State;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Updates battery and roll information. Skipped while a print is running.</summary>
    public async Task RefreshAsync()
    {
        if (State is null || !await _gate.WaitAsync(ReplyTimeout)) return;
        try { await RefreshCoreAsync(); }
        finally { _gate.Release(); }
    }

    /// <summary>Checks whether the charger was connected or removed. Only the D11's voltage reading is known.</summary>
    public async Task RefreshPowerAsync()
    {
        if (State?.Model.Name != PrinterModel.D11.Name || !await _gate.WaitAsync(0)) return;
        try
        {
            if (await TryRequestAsync(Cmd.Heartbeat, [1]) is { Command: 0xDD, Data.Length: 10 } status && U16(status.Data, 0) is > 5000 and < 10000 and var millivolts)
                _power.Add(DateTime.UtcNow, millivolts);
            State = State with { PluggedIn = _power.PluggedIn };
        }
        finally { _gate.Release(); }
    }

    private async Task RefreshCoreAsync()
    {
        if (await TryRequestAsync(Cmd.PrinterInfo, [10]) is { Data.Length: > 0 } battery)
        {
            int b = battery.Data[0];
            State = State! with { BatteryPercent = b <= 4 ? b * 25 : Math.Min(b, 100) };
        }
        State = State! with { Roll = await TryRequestAsync(Cmd.RfidInfo, [1]) is { } roll ? ParseRoll(roll.Data) : null };
    }

    /// <summary>Null when the roll has no readable chip.</summary>
    internal static RollInfo? ParseRoll(byte[] d)
    {
        // 8-byte tag id, product code and serial (each with a length byte), capacity, used, label type
        if (d.Length < 9 || 9 + d[8] >= d.Length) return null;
        var code = System.Text.Encoding.ASCII.GetString(d, 9, d[8]);
        var i = 9 + d[8];
        i += 1 + d[i];
        if (i + 5 > d.Length) return null;
        // The chip allows a fifth more prints than the roll has labels: 72 for a roll of 60, 252 for 210.
        return new RollInfo(code, U16(d, i) * 5 / 6, U16(d, i + 2), d[i + 4]);
    }

    public async Task PrintAsync(Bitmap1 label, int copies, int density, IProgress<string>? progress = null, bool upright = false)
    {
        if (State is null) throw new PrinterException("The printer isn't connected.");
        if (copies is < 1 or > 999) throw new ArgumentOutOfRangeException(nameof(copies));
        await _gate.WaitAsync();
        var started = false;
        try
        {
            var model = State.Model;
            var byPage = model.Sequence is PrintSequence.B21V1 or PrintSequence.B21L2B; // these print one copy at a time
            var rows = upright ? label.Height : label.Width;
            var cols = (RasterEncoder.Columns(upright ? label.Width : label.Height, model.HeadDots) + 7) / 8 * 8;
            var image = RasterEncoder.Encode(label, model.HeadDots, upright, checks: byPage);
            byte[] copies16 = Be(copies), rows16 = Be(rows), cols16 = Be(cols);
            Volatile.Write(ref _lastPageIndex, 0);
            progress?.Report("Sending label…");

            await RequireAsync(Cmd.SetDensity, [(byte)Math.Clamp(density, 1, model.MaxDensity)]);
            await RequireAsync(Cmd.SetLabelType, [State.Roll?.LabelType is > 0 and var type ? type : (byte)1]); // 1 is die-cut with gaps
            started = true;
            switch (model.Sequence)
            {
                case PrintSequence.D11V1:
                case PrintSequence.D110:
                    await RequireAsync(Cmd.PrintStart, [1]);
                    await RequireAsync(Cmd.PrintClear, [1]);
                    await RequireAsync(Cmd.PageStart, [1]);
                    await RequireAsync(Cmd.SetPageSize, model.Sequence == PrintSequence.D110 ? [.. rows16, .. cols16] : rows16);
                    await RequireAsync(Cmd.PrintQuantity, copies16);
                    break;
                case PrintSequence.B1:
                    await RequireAsync(Cmd.PrintStart, [.. copies16, 0, 0, 0, 0, 0]);
                    await RequireAsync(Cmd.PageStart, [1]);
                    await RequireAsync(Cmd.SetPageSize, [.. rows16, .. cols16, .. copies16]);
                    break;
                case PrintSequence.H1S:
                    await RequireAsync(Cmd.PrintStart, copies16);
                    await RequireAsync(Cmd.PageStart, [1]);
                    await RequireAsync(Cmd.SetPageSize, [.. rows16, .. cols16, .. copies16, 0, 0, 0]);
                    break;
                case PrintSequence.B21V1:
                case PrintSequence.B21L2B:
                    await RequireAsync(Cmd.PrintStart, [1]);
                    break;
                case PrintSequence.V4:
                    await RequireAsync(Cmd.PrintStart, [.. copies16, 0, 0, 0, 0, 0, 1, 0]);
                    await RequireAsync(Cmd.SetPageSize, [.. rows16, .. cols16, .. copies16, 0, 0, 0, 0, 0, 0, 0]);
                    break;
            }
            if (byPage)
            {
                for (var copy = 1; copy <= copies; copy++)
                {
                    progress?.Report(copies == 1 ? "Printing…" : $"Printing {copy} of {copies}…");
                    await UntilReadyAsync(Cmd.PageStart); // refused until the copy before it is done
                    await RequireAsync(Cmd.SetPageSize, [.. rows16, .. cols16]);
                    await SendImageAsync(image, model);
                    if (model.Sequence == PrintSequence.B21L2B) await UntilReadyAsync(Cmd.PageEnd);
                    else await RequireAsync(Cmd.PageEnd, [1], TimeSpan.FromSeconds(10));
                }
            }
            else
            {
                await SendImageAsync(image, model);
                await RequireAsync(Cmd.PageEnd, [1], TimeSpan.FromSeconds(10));
                await WaitForCopiesAsync(copies, model.Sequence, progress);
            }
            await EndPrintAsync(StallTimeout);
            started = false;
            await RefreshCoreAsync();
        }
        finally
        {
            // Leave the printer ready for the next job even when this one failed.
            if (started && IsOpen)
            {
                try { await EndPrintAsync(TimeSpan.FromSeconds(1)); } catch (Exception e) when (e is PrinterException or TimeoutException) { }
            }
            _power.Printed(DateTime.UtcNow);
            _gate.Release();
        }
    }

    private async Task SendImageAsync(List<Packet> image, PrinterModel model)
    {
        foreach (var p in image)
        {
            if (p.Command == Cmd.CheckLine) { await TryRequestAsync(p.Command, p.Data); continue; }
            await SendAsync(p);
            await Task.Delay(RowDelay ?? TimeSpan.FromMilliseconds(model.HeadDots <= 144 ? 5 : 10)); // the printer's buffer is small
        }
    }

    /// <summary>Repeats a command until the printer accepts it.</summary>
    private async Task UntilReadyAsync(byte command)
    {
        var until = DateTime.UtcNow + StallTimeout;
        while ((await RequestAsync(command, [1], TimeSpan.FromSeconds(10))).Data.FirstOrDefault() == 0)
        {
            if (DateTime.UtcNow > until) throw new PrinterException("The printer stopped responding partway through. Check the labels and cover, then print again.");
            await Task.Delay(200);
        }
    }

    private async Task WaitForCopiesAsync(int copies, PrintSequence sequence, IProgress<string>? progress)
    {
        var last = (Page: -1, Fed: -1);
        var lastChange = DateTime.UtcNow;
        while (true)
        {
            (int Page, int Fed) now;
            if (sequence == PrintSequence.D11V1)
            {
                now = (Volatile.Read(ref _lastPageIndex), 0); // this firmware announces each page by itself
                ThrowIfErrorQueued();
            }
            else
            {
                var d = (await RequestAsync(Cmd.PrintStatus, [1], TimeSpan.FromSeconds(5))).Data;
                if (d.Length < 4) throw new PrinterException("The printer sent a status this app doesn't understand.");
                if (d.Length == 10 && d[6] != 0) throw PrinterException.FromCode(d[6]);
                now = (U16(d, 0), d[2] + d[3]);
            }
            if (now.Page >= copies) return;
            if (now != last)
            {
                last = now;
                lastChange = DateTime.UtcNow;
                progress?.Report(copies == 1 ? "Printing…" : $"Printing {Math.Min(now.Page + 1, copies)} of {copies}…");
            }
            else if (DateTime.UtcNow - lastChange > StallTimeout)
            {
                throw new PrinterException("The printer stopped responding partway through. Check the labels and cover, then print again.");
            }
            await Task.Delay(200, _closed.Token).ContinueWith(_ => { });
            ThrowIfClosed();
        }
    }

    /// <summary>The printer refuses PrintEnd until the paper has stopped, so ask until it agrees.</summary>
    private async Task EndPrintAsync(TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while ((await RequestAsync(Cmd.PrintEnd, [1])).Data.FirstOrDefault() != 1)
        {
            if (DateTime.UtcNow > until) throw new PrinterException("The printer didn't finish the job.");
            await Task.Delay(150);
        }
    }

    private void ThrowIfErrorQueued()
    {
        while (_inbox.Reader.TryRead(out var p))
            if (p.Command == Cmd.PrintError) throw PrinterException.FromCode(p.Data.FirstOrDefault());
    }

    private void ThrowIfClosed()
    {
        if (!IsOpen) throw new PrinterException("The printer disconnected. Check that it's on and nearby.");
    }

    private async Task SendAsync(Packet p)
    {
        ThrowIfClosed();
        try { await _transport.SendAsync(p.ToBytes()); }
        catch (Exception e) when (e is not PrinterException)
        {
            throw new PrinterException("Couldn't reach the printer. Check that it's on and nearby.", e);
        }
    }

    private async Task RequireAsync(byte command, byte[] data, TimeSpan? timeout = null)
    {
        var reply = await RequestAsync(command, data, timeout);
        if (reply.Data.FirstOrDefault() == 0 && (command is Cmd.PrintStart or Cmd.PageStart or Cmd.PageEnd))
            throw new PrinterException("The printer isn't ready. Check the labels and cover, then try again.");
    }

    private async Task<Packet?> TryRequestAsync(byte command, byte[] data)
    {
        try { return await RequestAsync(command, data); }
        catch (PrinterException) when (IsOpen) { return null; }
    }

    private async Task<Packet> RequestAsync(byte command, byte[] data, TimeSpan? timeout = null)
    {
        ThrowIfErrorQueued(); // also drops stale replies
        var expected = Cmd.Replies(command, data[0]);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        await SendAsync(new Packet(command, data));
        limit.CancelAfter(timeout ?? ReplyTimeout);
        try
        {
            while (true)
            {
                var p = await _inbox.Reader.ReadAsync(limit.Token);
                if (p.Command == Cmd.PrintError) throw PrinterException.FromCode(p.Data.FirstOrDefault());
                if (p.Command == Cmd.NotSupported) throw new PrinterException("The printer doesn't support this command.");
                if (expected.Contains(p.Command)) return p;
            }
        }
        catch (OperationCanceledException)
        {
            ThrowIfClosed();
            throw new PrinterException("The printer didn't answer. Turn it off and on, then try again.");
        }
    }

    private static int ProtocolFromStatus(byte[] d)
    {
        if (d.Length < 13) return 0;
        return (d[11] * 100 + d[12]) switch { >= 302 => 5, >= 300 => 4, >= 204 => 3, _ => 0 };
    }

    private static int U16(byte[] d, int i) => d[i] << 8 | d[i + 1];
    private static byte[] Be(int n) => [(byte)(n >> 8), (byte)n];

    public async ValueTask DisposeAsync()
    {
        _transport.Received -= OnReceived;
        _transport.Closed -= OnClosed;
        if (!_closed.IsCancellationRequested) _closed.Cancel();
        await _transport.DisposeAsync();
    }
}
