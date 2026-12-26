using System.IO;
using System.IO.Ports;
using ObdReader.Core.Transports;

namespace ObdReader.Desktop.Transports;

/// <summary>
/// Transporte por puerto serie. Sirve para:
/// <list type="bullet">
/// <item>Adaptadores Bluetooth clásico (SPP): al emparejarlos, Windows crea un puerto COM virtual.</item>
/// <item>Adaptadores USB (FTDI, CH340, CP210x, PL2303): el driver crea un puerto COM.</item>
/// </list>
/// En Bluetooth la velocidad (baud) se ignora; en USB normalmente es 38400 (a veces 9600 o 115200).
/// </summary>
public sealed class SerialPortTransport : IObdTransport
{
    private readonly SerialPort _port;

    public SerialPortTransport(string portName, int baudRate = 38400)
    {
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = 50,
            WriteTimeout = 3000,
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true,
        };
    }

    /// <summary>
    /// Tamaño máximo de cada escritura, el mismo en todos los transportes (spec §1). 0 = sin fragmentar.
    /// </summary>
    public int WriteChunkSize { get; init; } = 20;

    public string Description => $"{_port.PortName} @ {_port.BaudRate} baud";

    public bool IsOpen => _port.IsOpen;

    public static string[] GetPortNames() => SerialPort.GetPortNames().Distinct().OrderBy(p => p.Length).ThenBy(p => p).ToArray();

    // En Bluetooth, Open() establece el enlace RFCOMM y puede tardar varios segundos.
    public Task OpenAsync(CancellationToken ct = default) => Task.Run(() => _port.Open(), ct);

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        byte[] bytes = data.ToArray();
        int chunk = WriteChunkSize > 0 ? WriteChunkSize : bytes.Length;
        for (int offset = 0; offset < bytes.Length; offset += chunk)
        {
            int start = offset;
            int count = Math.Min(chunk, bytes.Length - offset);
            await Task.Run(() => _port.Write(bytes, start, count), ct).ConfigureAwait(false);
        }
    }

    public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var tmp = new byte[buffer.Length];
        try
        {
            int n = _port.Read(tmp, 0, tmp.Length);
            tmp.AsSpan(0, n).CopyTo(buffer.Span);
            return n;
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }, ct);

    public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
    {
        int count = _port.IsOpen ? _port.BytesToRead : 0;
        if (count == 0)
        {
            return Task.FromResult<byte[]>([]);
        }
        var pending = new byte[count];
        int read = _port.Read(pending, 0, count);
        return Task.FromResult(pending[..read]);
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            if (_port.IsOpen)
            {
                _port.Close();
            }
        }
        catch (IOException)
        {
            // El dispositivo Bluetooth pudo haberse desconectado: no hay nada que cerrar.
        }
        _port.Dispose();
        return ValueTask.CompletedTask;
    }
}
