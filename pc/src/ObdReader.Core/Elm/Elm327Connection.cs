using System.Diagnostics;
using System.Text;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Elm;

public enum TrafficDirection
{
    Sent,
    Received,
    Info,
}

public class ElmException : Exception
{
    public ElmException(string message) : base(message)
    {
    }
}

/// <summary>El adaptador no terminó su respuesta con el prompt '&gt;' dentro del tiempo límite.</summary>
public sealed class ElmTimeoutException : ElmException
{
    public ElmTimeoutException(string command, string partial)
        : base($"Sin respuesta completa del adaptador al comando '{command}' (no llegó el prompt '>').")
    {
        Command = command;
        Partial = partial;
    }

    public string Command { get; }

    public string Partial { get; }
}

/// <summary>El adaptador se reinició solo y perdió su configuración: hay que volver a conectar antes de consultar al vehículo.</summary>
public sealed class AdapterResetException : ElmException
{
    public AdapterResetException()
        : base("El adaptador se reinició solo (suele pasar al dar marcha). Hay que volver a conectar.")
    {
    }
}

/// <summary>
/// Conversación de bajo nivel con un chip ELM327 (o clon):
/// <list type="bullet">
/// <item>Cada comando es texto ASCII terminado en '\r'.</item>
/// <item>La respuesta termina cuando llega el prompt '&gt;'.</item>
/// <item>Es half-duplex: nunca se envía un comando nuevo sin haber leído completa la respuesta anterior.</item>
/// </list>
/// </summary>
public sealed class Elm327Connection : IAsyncDisposable
{
    private readonly IObdTransport _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly byte[] _readBuffer = new byte[2048];

    // Cambian solo con el semáforo tomado.
    private bool _answerPending;
    private bool _needsSetup;
    private bool _echoOff;

    public Elm327Connection(IObdTransport transport)
    {
        _transport = transport;
    }

    public IObdTransport Transport => _transport;

    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Solo deja pasar los comandos de <see cref="ReadOnlyCommands"/> (spec §2b). Todo lo que llega al adaptador sale de
    /// esta clase, así que lo demás no puede salir. Se fija al crear la conexión y no se puede quitar.
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>Se dispara con cada comando enviado y cada respuesta recibida (para el registro).</summary>
    public event Action<TrafficDirection, string>? Traffic;

    public Task OpenAsync(CancellationToken ct = default)
    {
        Traffic?.Invoke(TrafficDirection.Info, $"Abriendo {_transport.Description}");
        return _transport.OpenAsync(ct);
    }

    /// <summary>
    /// Envía un comando y devuelve las líneas de respuesta ya limpias: sin eco, sin prompt,
    /// sin líneas vacías ni avisos como "SEARCHING...".
    /// </summary>
    public Task<IReadOnlyList<string>> SendAsync(string command, TimeSpan? timeout = null, CancellationToken ct = default) =>
        SendAsync(command, connecting: false, timeout, ct);

    /// <summary>Como <see cref="SendAsync(string, TimeSpan?, CancellationToken)"/>, y además permite la configuración del adaptador en solo lectura.</summary>
    internal Task<IReadOnlyList<string>> SendSetupAsync(string command, TimeSpan? timeout = null, CancellationToken ct = default) =>
        SendAsync(command, connecting: true, timeout, ct);

    private async Task<IReadOnlyList<string>> SendAsync(string command, bool connecting, TimeSpan? timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (ReadOnly && !(connecting ? ReadOnlyCommands.IsAllowedWhileConnecting(command) : ReadOnlyCommands.IsAllowed(command)))
        {
            Traffic?.Invoke(TrafficDirection.Info, $"BLOQUEADO (solo lectura), no se envió: {Visible(command)}");
            throw new ReadOnlyException(Visible(command));
        }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string name = Normalize(command);
            bool resets = name == "ATZ";  // es justo lo que resuelve un reinicio
            if (_needsSetup && !name.StartsWith("AT", StringComparison.Ordinal))
            {
                throw new AdapterResetException();
            }
            bool wasRestarted = _answerPending && await ResyncAsync(connecting, ct).ConfigureAwait(false);
            string pending = Encoding.ASCII.GetString(await _transport.TakePendingInputAsync(ct).ConfigureAwait(false));
            if (!resets && (wasRestarted || HasResetNotice(pending, connecting)))
            {
                _needsSetup = true;
                throw new AdapterResetException();
            }
            Traffic?.Invoke(TrafficDirection.Sent, command);
            _needsSetup &= !(resets || (connecting && name == "ATD"));
            bool turnsEchoOn = name is "ATZ" or "ATD" or "ATWS" or "ATE1";
            _echoOff &= !turnsEchoOn;
            _answerPending = true;
            await _transport.WriteAsync(Encoding.ASCII.GetBytes(command + "\r"), ct).ConfigureAwait(false);
            string raw;
            try
            {
                raw = await ReadUntilPromptAsync(command, timeout ?? DefaultTimeout, ct).ConfigureAwait(false);
            }
            catch (ElmTimeoutException ex)
            {
                Traffic?.Invoke(TrafficDirection.Info, $"TIMEOUT. Recibido parcialmente: {Visible(ex.Partial)}");
                throw;
            }
            Traffic?.Invoke(TrafficDirection.Received, Visible(raw));
            var lines = CleanResponse(raw, command);
            if (lines.Any(IsStopped))
            {
                // Atendía otra cosa (p. ej. la búsqueda de una conexión anterior): falta la respuesta a lo que entendió.
                await ReadLateAsync(finished: true, TimeSpan.Zero, ct).ConfigureAwait(false);
            }
            _answerPending = false;
            bool echoed = HasEcho(raw, name);
            bool restarted = echoed && _echoOff && !connecting;
            _echoOff |= !echoed && !connecting && !turnsEchoOn;
            if (restarted || (name is not ("ATZ" or "ATWS" or "ATI") && lines.Any(l => IsResetNotice(l, connecting))))
            {
                _needsSetup = true;
                throw new AdapterResetException();
            }
            return lines;
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static bool IsStopped(string line) => line.StartsWith("STOPPED", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Se reinició solo: por voltaje bajo ("LV RESET") o sin aviso, y entonces manda su saludo. Al conectar, el saludo no
    /// cuenta: hay clones que lo mandan tarde, después de haber contestado al ATZ.
    /// </summary>
    private static bool IsResetNotice(string line, bool connecting) =>
        line.StartsWith("LV RESET", StringComparison.OrdinalIgnoreCase) ||
        (!connecting && line.StartsWith("ELM327", StringComparison.OrdinalIgnoreCase));

    /// <summary>El aviso puede haber llegado mientras nadie esperaba nada: al dar marcha, por ejemplo.</summary>
    private static bool HasResetNotice(string text, bool connecting) =>
        CleanResponse(text.Replace('>', '\r'), string.Empty).Any(l => IsResetNotice(l, connecting));

    /// <summary>
    /// El eco se apaga al conectar y vuelve encendido con cada reinicio. Si reaparece, el adaptador se reinició sin que llegara
    /// su aviso.
    /// </summary>
    private static bool HasEcho(string raw, string name) =>
        raw.Replace("\0", string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(l => l.Trim().Length > 0) is { } first &&
        Normalize(first) == name;

    private static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(200);

    /// <summary>Cuánto se espera la respuesta tardía antes de interrumpir. Solo las pruebas la acortan.</summary>
    internal TimeSpan LateAnswerWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Cuánto se espera al adaptador después de interrumpirlo. Solo las pruebas la acortan.</summary>
    internal TimeSpan ResyncTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// El comando anterior no terminó (venció su tiempo o se canceló) y el adaptador puede seguir ocupado. Si se le escribe
    /// así, pierde el primer carácter: "0111" llegaría como "111", que es otro servicio (spec §2). Por eso primero se
    /// espera el prompt y, si no llega, se interrumpe con ATI: aunque pierda caracteres, lo que quede no es una petición al
    /// vehículo. Lo que llega tarde se descarta sin anotarlo: podría ser el VIN, y en el registro parecería la respuesta a
    /// otra cosa.
    /// </summary>
    /// <returns>true si mientras tanto avisó que se reinició.</returns>
    private async Task<bool> ResyncAsync(bool connecting, CancellationToken ct)
    {
        Traffic?.Invoke(TrafficDirection.Info, "Esperando a que el adaptador termine el comando anterior…");
        var (finished, late) = await ReadLateAsync(finished: false, LateAnswerWait, ct).ConfigureAwait(false);
        bool restarted = HasResetNotice(late, connecting);
        if (!finished)
        {
            restarted |= HasResetNotice(await AskAsync("ATI").ConfigureAwait(false), connecting: true);
            if (_echoOff)
            {
                // ATI contesta con el mismo saludo que un reinicio, así que no los distingue. El eco sí.
                string voltage = await AskAsync("ATRV").ConfigureAwait(false);
                restarted |= HasResetNotice(voltage, connecting) || voltage.Split('\r', '\n', '>').Any(l => Normalize(l) == "ATRV");
            }
        }
        _answerPending = false;
        return restarted;

        async Task<string> AskAsync(string query)
        {
            Traffic?.Invoke(TrafficDirection.Sent, query);
            await _transport.WriteAsync(Encoding.ASCII.GetBytes(query + "\r"), ct).ConfigureAwait(false);
            var (answered, text) = await ReadLateAsync(finished: false, ResyncTimeout, ct).ConfigureAwait(false);
            return answered ? text : throw new ElmTimeoutException(query, string.Empty);
        }
    }

    /// <summary>
    /// Lee hasta el prompt y luego hasta que el adaptador calle: interrumpido, contesta dos veces ("STOPPED>" y la
    /// respuesta a lo que entendió).
    /// </summary>
    /// <param name="finished">El prompt ya llegó: solo falta que calle.</param>
    private async Task<(bool Finished, string Text)> ReadLateAsync(bool finished, TimeSpan timeout, CancellationToken ct)
    {
        var text = new StringBuilder();
        long since = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(since) < (finished ? QuietTime : timeout))
        {
            int n = await _transport.ReadAsync(_readBuffer, ct).ConfigureAwait(false);
            if (n > 0)
            {
                string part = Encoding.ASCII.GetString(_readBuffer, 0, n);
                text.Append(part);
                if (finished |= part.Contains('>'))
                {
                    since = Stopwatch.GetTimestamp();
                }
            }
        }
        return (finished, text.ToString());
    }

    private async Task<string> ReadUntilPromptAsync(string command, TimeSpan timeout, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int n = await _transport.ReadAsync(_readBuffer, ct).ConfigureAwait(false);
            if (n > 0)
            {
                sb.Append(Encoding.ASCII.GetString(_readBuffer, 0, n));
                string text = sb.ToString();
                int prompt = text.IndexOf('>');
                if (prompt >= 0)
                {
                    return text[..prompt];
                }
            }
            if (DateTime.UtcNow > deadline)
            {
                throw new ElmTimeoutException(command, sb.ToString());
            }
        }
    }

    internal static IReadOnlyList<string> CleanResponse(string raw, string command)
    {
        var lines = new List<string>();
        string commandNorm = Normalize(command);
        foreach (string part in raw.Replace("\0", string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = part.Trim();
            if (line.Length == 0)
            {
                continue;
            }
            // Eco del propio comando (si el adaptador aún tiene ATE1).
            if (lines.Count == 0 && Normalize(line) == commandNorm)
            {
                continue;
            }
            if (line.StartsWith("SEARCHING", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (line.StartsWith("BUS INIT", StringComparison.OrdinalIgnoreCase))
            {
                // "BUS INIT: ...OK" (a veces con datos detrás en la misma línea).
                int ok = line.IndexOf("OK", StringComparison.OrdinalIgnoreCase);
                int dots = line.LastIndexOf("...", StringComparison.Ordinal);
                string rest = ok >= 0 ? line[(ok + 2)..] : dots >= 0 ? line[(dots + 3)..] : string.Empty;
                rest = rest.Trim();
                if (rest.Length == 0)
                {
                    continue;
                }
                line = rest;
            }
            lines.Add(line);
        }
        return lines;
    }

    private static string Normalize(string s) => s.Replace(" ", string.Empty).Trim().ToUpperInvariant();

    private static string Visible(string s) =>
        string.Join(" ⏎ ", s.Replace("\0", string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0));

    public async ValueTask DisposeAsync()
    {
        await _transport.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
