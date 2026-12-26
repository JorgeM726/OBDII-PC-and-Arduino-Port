using System.Collections.Concurrent;
using System.IO;
using System.Text;
using ObdReader.Core.Transports;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace ObdReader.Desktop.Transports;

public sealed record BleDeviceInfo(ulong Address, string Name, short Rssi, bool LooksLikeObd)
{
    public string AddressText => string.Join(":", BitConverter.GetBytes(Address).Take(6).Reverse().Select(b => b.ToString("X2")));

    public string Display => $"{(string.IsNullOrEmpty(Name) ? "(sin nombre)" : Name)}  ·  {AddressText}  ·  {Rssi} dBm{(LooksLikeObd ? "  ·  OBD" : string.Empty)}";

    public override string ToString() => Display;
}

/// <summary>
/// Transporte Bluetooth LE (GATT) con las APIs de Windows. Mismo comportamiento que ObdBleTransport
/// de la librería Arduino (spec/PROTOCOL.md §1): perfiles FFF0/FFE0/18F0, autodetección con "ATZ",
/// escrituras de 20 bytes.
/// </summary>
public sealed class BleTransport : IObdTransport
{
    private const int Chunk = 20;

    private static readonly (Guid Service, Guid Notify, Guid Write, string Name)[] Profiles =
    [
        (Uuid16(0xFFF0), Uuid16(0xFFF1), Uuid16(0xFFF2), "FFF0"),
        (Uuid16(0xFFE0), Uuid16(0xFFE1), Uuid16(0xFFE1), "FFE0"),
        (Uuid16(0x18F0), Uuid16(0x2AF0), Uuid16(0x2AF1), "18F0"),
    ];

    private static readonly string[] ObdNameHints = ["OBD", "ELM", "VLINK", "V-LINK", "VEEPEAK", "VIECAR", "KIWI", "VGATE", "ICAR"];

    private readonly BleDeviceInfo _device;
    private readonly ConcurrentQueue<byte> _input = new();
    private BluetoothLEDevice? _ble;
    private GattCharacteristic? _rx;
    private GattCharacteristic? _tx;
    private GattWriteOption _writeOption = GattWriteOption.WriteWithResponse;
    private string _profile = string.Empty;

    public BleTransport(BleDeviceInfo device)
    {
        _device = device;
    }

    public string Description => $"BLE {_device.Name} ({_device.AddressText}) perfil {_profile}";

    public bool IsOpen => _ble?.ConnectionStatus == BluetoothConnectionStatus.Connected && _rx is not null;

    private static Guid Uuid16(ushort id) => new($"0000{id:x4}-0000-1000-8000-00805f9b34fb");

    /// <summary>Busca dispositivos BLE durante <paramref name="duration"/>. Los que parecen OBD van primero.</summary>
    public static async Task<List<BleDeviceInfo>> ScanAsync(TimeSpan duration, CancellationToken ct = default)
    {
        var found = new ConcurrentDictionary<ulong, BleDeviceInfo>();
        var knownServices = Profiles.Select(p => p.Service).ToHashSet();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            string name = e.Advertisement.LocalName ?? string.Empty;
            bool obdService = e.Advertisement.ServiceUuids.Any(knownServices.Contains);
            found.AddOrUpdate(
                e.BluetoothAddress,
                _ => new BleDeviceInfo(e.BluetoothAddress, name, e.RawSignalStrengthInDBm, obdService || HasObdName(name)),
                (_, old) => old with
                {
                    Name = name.Length > 0 ? name : old.Name,
                    Rssi = e.RawSignalStrengthInDBm,
                    LooksLikeObd = old.LooksLikeObd || obdService || HasObdName(name),
                });
        };
        watcher.Start();
        try
        {
            await Task.Delay(duration, ct);
        }
        finally
        {
            watcher.Stop();
        }
        return found.Values.OrderByDescending(d => d.LooksLikeObd).ThenByDescending(d => d.Rssi).ToList();
    }

    private static bool HasObdName(string name) =>
        ObdNameHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));

    public async Task OpenAsync(CancellationToken ct = default)
    {
        _ble = await BluetoothLEDevice.FromBluetoothAddressAsync(_device.Address).AsTask(ct)
            ?? throw new IOException("Windows no pudo abrir el dispositivo BLE. ¿Está encendido y cerca?");
        var servicesResult = await _ble.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(ct);
        if (servicesResult.Status != GattCommunicationStatus.Success)
        {
            throw new IOException($"No se pudieron leer los servicios BLE ({servicesResult.Status}).");
        }
        var services = servicesResult.Services;

        // 1) Perfiles conocidos.
        foreach (var profile in Profiles)
        {
            var service = services.FirstOrDefault(s => s.Uuid == profile.Service);
            if (service is null)
            {
                continue;
            }
            var characteristics = await GetCharacteristicsAsync(service, ct);
            var rx = characteristics.FirstOrDefault(c => c.Uuid == profile.Notify && CanNotify(c));
            var tx = characteristics.FirstOrDefault(c => c.Uuid == profile.Write && CanWrite(c));
            if (rx is not null && tx is not null && await UseAsync(rx, tx, ct))
            {
                _profile = profile.Name;
                return;
            }
        }

        // 2) Autodetección: cada par notify/write, probado con "ATZ".
        foreach (var service in services)
        {
            var characteristics = await GetCharacteristicsAsync(service, ct);
            foreach (var rx in characteristics.Where(CanNotify))
            {
                foreach (var tx in characteristics.Where(CanWrite))
                {
                    if (!await UseAsync(rx, tx, ct))
                    {
                        continue;
                    }
                    if (await ProbeElmAsync(ct))
                    {
                        _profile = $"autodetectado {service.Uuid}";
                        return;
                    }
                    await ReleaseAsync();
                }
            }
        }
        throw new IOException("El dispositivo BLE no expone un canal ELM327 reconocible.");
    }

    private static async Task<IReadOnlyList<GattCharacteristic>> GetCharacteristicsAsync(GattDeviceService service, CancellationToken ct)
    {
        var result = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(ct);
        return result.Status == GattCommunicationStatus.Success ? result.Characteristics : [];
    }

    private static bool CanNotify(GattCharacteristic c) =>
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify) ||
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate);

    private static bool CanWrite(GattCharacteristic c) =>
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write) ||
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);

    private async Task<bool> UseAsync(GattCharacteristic rx, GattCharacteristic tx, CancellationToken ct)
    {
        var descriptor = rx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify)
            ? GattClientCharacteristicConfigurationDescriptorValue.Notify
            : GattClientCharacteristicConfigurationDescriptorValue.Indicate;
        rx.ValueChanged += OnValueChanged;
        var status = await rx.WriteClientCharacteristicConfigurationDescriptorAsync(descriptor).AsTask(ct);
        if (status != GattCommunicationStatus.Success)
        {
            rx.ValueChanged -= OnValueChanged;
            return false;
        }
        _rx = rx;
        _tx = tx;
        _writeOption = tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse
            : GattWriteOption.WriteWithResponse;
        return true;
    }

    private async Task ReleaseAsync()
    {
        if (_rx is not null)
        {
            _rx.ValueChanged -= OnValueChanged;
            try
            {
                await _rx.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None);
            }
            catch (Exception)
            {
                // El dispositivo pudo desconectarse; no importa.
            }
        }
        _rx = null;
        _tx = null;
    }

    private async Task<bool> ProbeElmAsync(CancellationToken ct)
    {
        _input.Clear();
        await WriteAsync("ATZ\r"u8.ToArray(), ct);
        await Task.Delay(1000, ct);
        string seen = Encoding.ASCII.GetString(_input.ToArray()).ToUpperInvariant();
        _input.Clear();
        return seen.Contains("ELM", StringComparison.Ordinal) || seen.Contains('>');
    }

    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        var reader = DataReader.FromBuffer(args.CharacteristicValue);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        foreach (byte b in bytes)
        {
            _input.Enqueue(b);
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        var tx = _tx ?? throw new InvalidOperationException("La conexión BLE no está abierta.");
        for (int offset = 0; offset < data.Length; offset += Chunk)
        {
            var slice = data.Slice(offset, Math.Min(Chunk, data.Length - offset));
            var writer = new DataWriter();
            writer.WriteBytes(slice.ToArray());
            var status = await tx.WriteValueAsync(writer.DetachBuffer(), _writeOption).AsTask(ct);
            if (status != GattCommunicationStatus.Success)
            {
                throw new IOException($"Fallo al escribir por BLE ({status}).");
            }
        }
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_input.IsEmpty)
        {
            await Task.Delay(10, ct);
            if (_input.IsEmpty)
            {
                return 0;
            }
        }
        var span = buffer.Span;
        int n = 0;
        while (n < span.Length && _input.TryDequeue(out byte b))
        {
            span[n++] = b;
        }
        return n;
    }

    public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
    {
        var pending = new List<byte>();
        while (_input.TryDequeue(out byte b))
        {
            pending.Add(b);
        }
        return Task.FromResult(pending.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync();
        _ble?.Dispose();
        _ble = null;
    }
}
