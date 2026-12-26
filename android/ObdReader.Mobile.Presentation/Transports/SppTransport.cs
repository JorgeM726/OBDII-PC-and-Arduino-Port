using System.Collections.Concurrent;
using ObdReader.Core.Transports;

namespace ObdReader.Mobile.Presentation.Transports;

/// <summary>
/// Un enlace serie Bluetooth (RFCOMM) de la plataforma. <see cref="Connect"/> y las lecturas bloquean;
/// <see cref="Close"/> se puede llamar desde otro hilo y las interrumpe.
/// </summary>
public interface ISppSocket
{
    Stream Input { get; }

    Stream Output { get; }

    void Connect();

    void Close();
}

/// <summary>Una forma de abrir el enlace. Los clones no anuncian bien el servicio, así que hay varias.</summary>
public sealed record SppMethod(string Name, Func<ISppSocket> CreateSocket);

/// <summary>
/// Adaptador Bluetooth clásico (docs/ANDROID.md §4.1). Aquí está lo que no depende de Android: probar los métodos en
/// orden, límites de tiempo, cancelación, lectura en segundo plano y detección de la desconexión.
/// </summary>
public sealed class SppTransport : IObdTransport
{
    /// <summary>El mismo límite en todos los transportes (spec §1).</summary>
    private const int WriteChunk = 20;

    private static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(2);

    private readonly string _deviceName;
    private readonly IReadOnlyList<SppMethod> _methods;
    private readonly TimeSpan _connectTimeout;
    private readonly ConcurrentQueue<byte> _input = new();
    private ISppSocket? _socket;
    private string? _methodName;
    private volatile bool _lost;

    /// <param name="connectTimeout">Límite de cada intento. Cada método tiene el suyo.</param>
    public SppTransport(string deviceName, IReadOnlyList<SppMethod> methods, TimeSpan connectTimeout)
    {
        _deviceName = deviceName;
        _methods = methods;
        _connectTimeout = connectTimeout;
    }

    /// <summary>Una escritura que no termina en este tiempo es un enlace caído que Android aún no detecta.</summary>
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(5);

    // Sin la dirección MAC: este texto va al registro, que se puede compartir.
    public string Description => _methodName is null ? $"Bluetooth {_deviceName}" : $"Bluetooth {_deviceName} ({_methodName})";

    public bool IsOpen => _socket is not null && !_lost;

    public async Task OpenAsync(CancellationToken ct = default)
    {
        var failures = new List<string>();
        foreach (var method in _methods)
        {
            ISppSocket? socket = null;
            try
            {
                ct.ThrowIfCancellationRequested();
                socket = method.CreateSocket();
                await ConnectAsync(socket, ct).ConfigureAwait(false);
                StartReading(socket);
                _socket = socket;
                _methodName = method.Name;
                return;
            }
            catch (Exception ex)
            {
                Close(socket);
                if (ex is OperationCanceledException && ct.IsCancellationRequested)
                {
                    throw;
                }
                failures.Add($"{method.Name}: {(ex is TimeoutException ? "sin respuesta" : ex.Message)}");
            }
        }
        // El detalle va aparte: al usuario no le sirve en pantalla, y queda en el registro.
        throw new IOException(
            $"No se pudo conectar con {_deviceName}. Revisa que esté encendido, cerca y que otra app no lo esté usando.",
            new IOException($"Detalle: {string.Join("; ", failures)}"));
    }

    private async Task ConnectAsync(ISppSocket socket, CancellationToken ct)
    {
        var connecting = Task.Factory.StartNew(socket.Connect, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await connecting.WaitAsync(_connectTimeout, ct).ConfigureAwait(false);
        }
        catch (Exception) when (!connecting.IsCompleted)
        {
            // Cerrar el socket interrumpe Connect. Se espera a que suelte la radio antes de probar otro método.
            Close(socket);
            await Task.WhenAny(connecting, Task.Delay(CloseGrace, CancellationToken.None)).ConfigureAwait(false);
            _ = connecting.ContinueWith(t => t.Exception, TaskScheduler.Default);  // su error ya no le importa a nadie
            throw;
        }
    }

    /// <summary>La lectura de Bluetooth bloquea sin límite de tiempo: un hilo aparte va dejando los bytes en una cola.</summary>
    private void StartReading(ISppSocket socket)
    {
        var input = socket.Input;
        var thread = new Thread(() =>
        {
            var buffer = new byte[1024];
            try
            {
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        _input.Enqueue(buffer[i]);
                    }
                }
            }
            catch (Exception)
            {
                // Se cerró el socket o se cayó el enlace. Para quien lee es lo mismo.
            }
            _lost = true;
        })
        {
            IsBackground = true,
            Name = "Lectura Bluetooth",
        };
        thread.Start();
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        var socket = _socket;
        if (socket is null || _lost)
        {
            throw Disconnected();
        }
        byte[] bytes = data.ToArray();
        try
        {
            await Task.Run(() =>
            {
                for (int offset = 0; offset < bytes.Length; offset += WriteChunk)
                {
                    socket.Output.Write(bytes, offset, Math.Min(WriteChunk, bytes.Length - offset));
                    socket.Output.Flush();
                }
            }, ct).WaitAsync(WriteTimeout, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lost = true;
            Close(socket);
            throw Disconnected(ex);
        }
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_input.IsEmpty)
        {
            // Primero se entrega lo que alcanzó a llegar; la desconexión se avisa después.
            if (_lost && _input.IsEmpty)
            {
                throw Disconnected();
            }
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
        int n = 0;
        while (n < buffer.Length && _input.TryDequeue(out byte b))
        {
            buffer.Span[n++] = b;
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
        var socket = Interlocked.Exchange(ref _socket, null);
        _lost = true;
        await Task.Run(() => Close(socket)).ConfigureAwait(false);
    }

    private static IOException Disconnected(Exception? inner = null) => new("Bluetooth desconectado.", inner);

    private static void Close(ISppSocket? socket)
    {
        try
        {
            socket?.Close();
        }
        catch (Exception)
        {
            // Ya estaba cerrado o el enlace se cayó: no hay nada más que hacer.
        }
    }
}
