// Bluetooth and picture reading for the Mac app, called from C# (see mac/app/BleTransport.cs).
import CoreBluetooth
import Foundation
import ImageIO

/// kind, connection number, bytes, length. Called on the Bluetooth queue.
public typealias EventFn = @convention(c) (Int32, Int32, UnsafePointer<UInt8>?, Int32) -> Void

private enum Event: Int32 { case state = 1, found, ready, closed, data, sent }

private final class Bluetooth: NSObject, CBCentralManagerDelegate, CBPeripheralDelegate {
    static let shared = Bluetooth()
    static let service = CBUUID(string: "E7810A71-73AE-499D-8C15-FAA9AEF0C3F2")

    let queue = DispatchQueue(label: "StickerBench.Bluetooth")
    var emitTo: EventFn?
    private var central: CBCentralManager?
    private var scanning = false
    private var seen: [UUID: CBPeripheral] = [:]

    private var number: Int32 = 0
    private var peripheral: CBPeripheral?
    private var channel: CBCharacteristic?
    private var servicesLeft = 0
    private var waiting: [Data] = []
    private var sending = false
    private var activity: NSObjectProtocol?

    private func emit(_ event: Event, _ data: Data = Data()) {
        data.withUnsafeBytes { emitTo?(event.rawValue, number, $0.bindMemory(to: UInt8.self).baseAddress, Int32($0.count)) }
    }

    /// Creating the manager is what makes macOS ask for permission the first time.
    func start() {
        if central == nil { central = CBCentralManager(delegate: self, queue: queue, options: [CBCentralManagerOptionShowPowerAlertKey: false]) }
    }

    var state: Int32 { Int32(central?.state.rawValue ?? 0) }

    func centralManagerDidUpdateState(_ c: CBCentralManager) {
        if c.state != .poweredOn { scanning = false; close() }
        emit(.state)
    }

    // ---- Finding printers

    func scan(_ on: Bool) {
        guard let central, central.state == .poweredOn, on != scanning else { return }
        scanning = on
        if on { central.scanForPeripherals(withServices: nil) } else { central.stopScan() }
    }

    func centralManager(_ c: CBCentralManager, didDiscover p: CBPeripheral, advertisementData ad: [String: Any], rssi: NSNumber) {
        let name = ad[CBAdvertisementDataLocalNameKey] as? String ?? p.name ?? ""
        if name.isEmpty { return }
        seen[p.identifier] = p // it has to be kept to be connected to later
        let hasService = (ad[CBAdvertisementDataServiceUUIDsKey] as? [CBUUID])?.contains(Self.service) == true
        emit(.found, Data("\(p.identifier.uuidString)\t\(hasService ? 1 : 0)\t\(name)".utf8))
    }

    // ---- One connection at a time

    func connect(_ id: UUID, number n: Int32) {
        close()
        number = n
        guard let central, central.state == .poweredOn, let p = seen[id] ?? central.retrievePeripherals(withIdentifiers: [id]).first else { emit(.closed); return }
        peripheral = p
        p.delegate = self
        // Keeps macOS from slowing the app down behind other windows during a long run.
        activity = ProcessInfo.processInfo.beginActivity(options: .userInitiatedAllowingIdleSystemSleep, reason: "Connected to a label printer")
        central.connect(p)
    }

    func disconnect(_ n: Int32) { if n == number { close() } }

    private func close() {
        guard let p = peripheral else { return }
        peripheral = nil
        channel = nil
        waiting = []
        sending = false
        p.delegate = nil
        if let central, central.state == .poweredOn { central.cancelPeripheralConnection(p) }
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = nil
        emit(.closed)
    }

    func centralManager(_ c: CBCentralManager, didConnect p: CBPeripheral) { if p == peripheral { p.discoverServices(nil) } }
    func centralManager(_ c: CBCentralManager, didFailToConnect p: CBPeripheral, error: Error?) { if p == peripheral { close() } }
    func centralManager(_ c: CBCentralManager, didDisconnectPeripheral p: CBPeripheral, error: Error?) { if p == peripheral { close() } }

    func peripheral(_ p: CBPeripheral, didDiscoverServices error: Error?) {
        guard error == nil, let services = p.services, !services.isEmpty else { close(); return }
        servicesLeft = services.count
        for s in services { p.discoverCharacteristics(nil, for: s) }
    }

    func peripheral(_ p: CBPeripheral, didDiscoverCharacteristicsFor s: CBService, error: Error?) {
        servicesLeft -= 1
        if servicesLeft > 0 { return }
        let all = (p.services ?? []).flatMap { $0.characteristics ?? [] }
        guard let c = all.first(where: { $0.properties.isSuperset(of: [.notify, .writeWithoutResponse]) }) else { close(); return }
        channel = c
        p.setNotifyValue(true, for: c)
    }

    func peripheral(_ p: CBPeripheral, didUpdateNotificationStateFor c: CBCharacteristic, error: Error?) {
        guard c == channel else { return }
        if error != nil || !c.isNotifying { close() } else { emit(.ready) }
    }

    func peripheral(_ p: CBPeripheral, didUpdateValueFor c: CBCharacteristic, error: Error?) {
        if c == channel, let value = c.value { emit(.data, value) }
    }

    func send(_ data: Data, _ n: Int32) {
        guard n == number, let p = peripheral, channel != nil else { return } // .closed was already sent
        let most = max(20, p.maximumWriteValueLength(for: .withoutResponse))
        for at in stride(from: 0, to: data.count, by: most) { waiting.append(data.subdata(in: at..<min(at + most, data.count))) }
        sending = true
        pump()
    }

    /// macOS drops writes that are made while it isn't ready for them, so the rest waits for its call.
    private func pump() {
        guard sending, let p = peripheral, let c = channel else { return }
        while !waiting.isEmpty {
            if !p.canSendWriteWithoutResponse { return }
            p.writeValue(waiting.removeFirst(), for: c, type: .withoutResponse)
        }
        sending = false
        emit(.sent)
    }

    func peripheralIsReady(toSendWriteWithoutResponse p: CBPeripheral) { if p == peripheral { pump() } }
}

/// 0 not asked yet, 1 restricted, 2 denied, 3 allowed; -1 when the app isn't running from its bundle, where asking would end it.
@_cdecl("sb_permission") public func permission() -> Int32 {
    if Bundle.main.object(forInfoDictionaryKey: "NSBluetoothAlwaysUsageDescription") == nil { return -1 }
    return Int32(CBCentralManager.authorization.rawValue)
}

@_cdecl("sb_start") public func start(_ events: @escaping EventFn) {
    Bluetooth.shared.queue.sync { Bluetooth.shared.emitTo = events; Bluetooth.shared.start() }
}

/// CBManagerState: 0 unknown, 1 resetting, 2 unsupported, 3 unauthorized, 4 off, 5 on.
@_cdecl("sb_state") public func state() -> Int32 { Bluetooth.shared.queue.sync { Bluetooth.shared.state } }

@_cdecl("sb_scan") public func scan(_ on: Int32) { Bluetooth.shared.queue.async { Bluetooth.shared.scan(on != 0) } }

@_cdecl("sb_connect") public func connect(_ id: UnsafePointer<CChar>, _ number: Int32) {
    let id = UUID(uuidString: String(cString: id)) ?? UUID()
    Bluetooth.shared.queue.async { Bluetooth.shared.connect(id, number: number) }
}

@_cdecl("sb_disconnect") public func disconnect(_ number: Int32) { Bluetooth.shared.queue.async { Bluetooth.shared.disconnect(number) } }

@_cdecl("sb_send") public func send(_ bytes: UnsafePointer<UInt8>, _ count: Int32, _ number: Int32) {
    let data = Data(bytes: bytes, count: Int(count))
    Bluetooth.shared.queue.async { Bluetooth.shared.send(data, number) }
}

/// Turns any picture macOS can read, such as HEIC or TIFF, into a PNG of at most 2000 pixels a side. Free it with sb_free.
@_cdecl("sb_to_png") public func toPng(_ bytes: UnsafePointer<UInt8>, _ count: Int32, _ size: UnsafeMutablePointer<Int32>) -> UnsafeMutableRawPointer? {
    let options = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true, kCGImageSourceThumbnailMaxPixelSize: 2000] as CFDictionary
    let out = NSMutableData()
    guard let source = CGImageSourceCreateWithData(Data(bytes: bytes, count: Int(count)) as CFData, nil),
          let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options),
          let png = CGImageDestinationCreateWithData(out, "public.png" as CFString, 1, nil) else { return nil }
    CGImageDestinationAddImage(png, image, nil)
    guard CGImageDestinationFinalize(png), let copy = malloc(out.length) else { return nil }
    memcpy(copy, out.bytes, out.length)
    size.pointee = Int32(out.length)
    return copy
}

@_cdecl("sb_free") public func release(_ p: UnsafeMutableRawPointer?) { free(p) }
