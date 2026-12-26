namespace ObdReader.Core.Transports;

/// <summary>
/// Canal de bytes hacia el adaptador (puerto COM, socket TCP o simulador).
/// No sabe nada del protocolo ELM327: solo lee y escribe bytes.
/// </summary>
public interface IObdTransport : IAsyncDisposable
{
    /// <summary>Texto descriptivo para mostrar en la interfaz y el registro.</summary>
    string Description { get; }

    bool IsOpen { get; }

    Task OpenAsync(CancellationToken ct = default);

    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    /// <summary>
    /// Lee los bytes disponibles. Devuelve 0 si no llegó nada en un intervalo corto
    /// (no bloquea indefinidamente), para que el llamador pueda controlar sus timeouts.
    /// </summary>
    Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default);

    /// <summary>
    /// Saca, sin esperar, todo lo que ya llegó y nadie leyó. Suele ser basura de respuestas anteriores, pero también puede ser
    /// el aviso de que el adaptador se reinició: por eso se devuelve en lugar de descartarlo.
    /// </summary>
    Task<byte[]> TakePendingInputAsync(CancellationToken ct = default);
}
