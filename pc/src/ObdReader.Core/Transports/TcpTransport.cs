using System.Net.Sockets;

namespace ObdReader.Core.Transports;

/// <summary>
/// Transporte TCP para adaptadores WiFi. La mayoría crea su propia red y escucha en
/// 192.168.0.10:35000 (algunos en 192.168.1.10:35000).
/// </summary>
public sealed class TcpTransport : IObdTransport
{
    private readonly string _host;
    private readonly int _port;
    private TcpClient? _client;
    private NetworkStream? _stream;

    public TcpTransport(string host = "192.168.0.10", int port = 35000)
    {
        _host = host;
        _port = port;
    }

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public string Description => $"{_host}:{_port}";

    public bool IsOpen => _client?.Connected == true;

    public async Task OpenAsync(CancellationToken ct = default)
    {
        _client = new TcpClient { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            await _client.ConnectAsync(_host, _port, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"No se pudo conectar a {_host}:{_port} en {ConnectTimeout.TotalSeconds:0} s. ¿Estás conectado a la red WiFi del adaptador?");
        }
        _stream = _client.GetStream();
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("La conexión TCP no está abierta.");
        await stream.WriteAsync(data, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("La conexión TCP no está abierta.");
        if (!stream.DataAvailable)
        {
            await Task.Delay(20, ct).ConfigureAwait(false);
            if (!stream.DataAvailable)
            {
                return 0;
            }
        }
        return await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
    }

    public async Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
    {
        var pending = new MemoryStream();
        var scratch = new byte[512];
        while (_stream is { DataAvailable: true } stream)
        {
            pending.Write(scratch, 0, await stream.ReadAsync(scratch, ct).ConfigureAwait(false));
        }
        return pending.ToArray();
    }

    public ValueTask DisposeAsync()
    {
        _stream?.Dispose();
        _client?.Dispose();
        return ValueTask.CompletedTask;
    }
}
