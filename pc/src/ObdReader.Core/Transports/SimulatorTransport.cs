using System.Collections.Concurrent;
using System.Diagnostics;
using ObdReader.Core.Simulation;

namespace ObdReader.Core.Transports;

/// <summary>Transporte en memoria conectado a un <see cref="Elm327Simulator"/>. Útil para probar sin auto.</summary>
public sealed class SimulatorTransport : IObdTransport
{
    private readonly ConcurrentQueue<byte> _output = new();
    private long _lastWrite;

    public SimulatorTransport(Elm327Simulator? simulator = null)
    {
        Simulator = simulator ?? new Elm327Simulator();
    }

    public Elm327Simulator Simulator { get; }

    /// <summary>
    /// Cuánto tarda el adaptador simulado en contestar. Cero (por defecto) = al instante, para las pruebas.
    /// Un clon Bluetooth real tarda unos 60–200 ms: con un valor así la interfaz se comporta como con hardware
    /// (progreso de la búsqueda, Cancelar, ritmo de los datos en vivo).
    /// </summary>
    public TimeSpan ResponseDelay { get; init; }

    public string Description => "Simulador ELM327 (sin hardware)";

    public bool IsOpen { get; private set; }

    private bool HasOutput => !_output.IsEmpty && Stopwatch.GetElapsedTime(_lastWrite) >= ResponseDelay;

    public Task OpenAsync(CancellationToken ct = default)
    {
        IsOpen = true;
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        _lastWrite = Stopwatch.GetTimestamp();
        foreach (byte b in Simulator.Receive(data.Span))
        {
            _output.Enqueue(b);
        }
        return Task.CompletedTask;
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (!HasOutput)
        {
            await Task.Delay(5, ct).ConfigureAwait(false);
            if (!HasOutput)
            {
                return 0;
            }
        }
        var span = buffer.Span;
        int n = 0;
        while (n < span.Length && _output.TryDequeue(out byte b))
        {
            span[n++] = b;
        }
        return n;
    }

    public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
    {
        byte[] pending = [.. _output];
        _output.Clear();
        return Task.FromResult(pending);
    }

    public ValueTask DisposeAsync()
    {
        IsOpen = false;
        return ValueTask.CompletedTask;
    }
}
