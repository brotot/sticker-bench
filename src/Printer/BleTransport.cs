using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Radios;

namespace StickerBench.Printer;

public sealed record FoundPrinter(string Name, ulong Address);

public static partial class PrinterFinder
{
    private static readonly Guid Service = new("e7810a71-73ae-499d-8c15-faa9aef0c3f2");

    // The other names are short enough to match unrelated devices, so those need a serial number too.
    [GeneratedRegex(@"^(D1(1|10)([-_ SHMP]|$)|(D101|B1|B21|B3S|B4|M2|N1|H1S)(?=[-_ SPHC])[-_ A-Z0-9]*[0-9]{5}[A-Z0-9]*$)", RegexOptions.IgnoreCase)]
    private static partial Regex PrinterName();

    internal static bool LooksLikePrinter(string name) => PrinterName().IsMatch(name);

    public static async Task EnsureBluetoothOnAsync()
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync()
            ?? throw new PrinterException("This computer doesn't have Bluetooth.");
        if (await adapter.GetRadioAsync() is { State: not RadioState.On })
            throw new PrinterException("Bluetooth is off. Turn it on in Windows Settings, then try again.");
    }

    /// <summary>Listens for printers. Stops shortly after the first one so a second can also be seen.</summary>
    public static async Task<List<FoundPrinter>> ScanAsync(TimeSpan limit, CancellationToken cancel = default)
    {
        await EnsureBluetoothOnAsync();
        var found = new ConcurrentDictionary<ulong, FoundPrinter>();
        var first = new TaskCompletionSource();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, a) =>
        {
            var name = a.Advertisement.LocalName;
            if (!LooksLikePrinter(name) && (name.Length == 0 || !a.Advertisement.ServiceUuids.Contains(Service))) return;
            found.TryAdd(a.BluetoothAddress, new FoundPrinter(name, a.BluetoothAddress));
            first.TrySetResult();
        };
        watcher.Start();
        try
        {
            await Task.WhenAny(first.Task, Task.Delay(limit, cancel));
            if (first.Task.IsCompleted) await Task.Delay(1200, cancel);
            cancel.ThrowIfCancellationRequested();
        }
        finally { watcher.Stop(); }
        return [.. found.Values.OrderBy(p => p.Name)];
    }
}

public sealed class BleTransport : ITransport
{
    private readonly BluetoothLEDevice _device;
    private readonly List<GattDeviceService> _services;
    private readonly GattCharacteristic _channel;
    private int _disposed;

    public event Action<byte[]>? Received;
    public event Action? Closed;

    private BleTransport(BluetoothLEDevice device, List<GattDeviceService> services, GattCharacteristic channel)
    {
        (_device, _services, _channel) = (device, services, channel);
        _channel.ValueChanged += OnValue;
        _device.ConnectionStatusChanged += OnStatus;
    }

    public static async Task<BleTransport> OpenAsync(ulong address)
    {
        const string unreachable = "Couldn't connect to the printer. Make sure it's on, nearby, and not connected to the NIIMBOT phone app.";
        for (var attempt = 1; ; attempt++)
        {
            BluetoothLEDevice? device = null;
            var services = new List<GattDeviceService>();
            try
            {
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(address) ?? throw new PrinterException(unreachable);
                var result = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached);
                services.AddRange(result.Services);
                if (result.Status != GattCommunicationStatus.Success) throw new PrinterException(unreachable);
                var channel = await FindChannelAsync(services) ?? throw new PrinterException(unreachable);
                var transport = new BleTransport(device, services, channel);
                var status = await channel.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.Notify);
                if (status == GattCommunicationStatus.Success) return transport;
                await transport.DisposeAsync();
                throw new PrinterException(unreachable);
            }
            catch (Exception e)
            {
                services.ForEach(s => s.Dispose());
                device?.Dispose();
                if (attempt >= 3) throw e as PrinterException ?? new PrinterException(unreachable, e);
                await Task.Delay(500);
            }
        }
    }

    private static async Task<GattCharacteristic?> FindChannelAsync(IEnumerable<GattDeviceService> services)
    {
        const GattCharacteristicProperties need = GattCharacteristicProperties.Notify | GattCharacteristicProperties.WriteWithoutResponse;
        foreach (var s in services)
        {
            var result = await s.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
            if (result.Characteristics.FirstOrDefault(c => c.CharacteristicProperties.HasFlag(need)) is { } c) return c;
        }
        return null;
    }

    private void OnValue(GattCharacteristic _, GattValueChangedEventArgs e) => Received?.Invoke(e.CharacteristicValue.ToArray());

    private void OnStatus(BluetoothLEDevice d, object _)
    {
        if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Closed?.Invoke();
    }

    public async Task SendAsync(byte[] data)
    {
        var max = Math.Max(20, _channel.Service.Session.MaxPduSize - 3);
        for (var i = 0; i < data.Length; i += max)
        {
            var part = data.AsSpan(i, Math.Min(max, data.Length - i)).ToArray();
            var status = await _channel.WriteValueAsync(part.AsBuffer(), GattWriteOption.WriteWithoutResponse);
            if (status != GattCommunicationStatus.Success) throw new IOException($"Bluetooth write failed: {status}");
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return ValueTask.CompletedTask;
        _channel.ValueChanged -= OnValue;
        _device.ConnectionStatusChanged -= OnStatus;
        _services.ForEach(s => s.Dispose());
        _device.Dispose();
        return ValueTask.CompletedTask;
    }
}
