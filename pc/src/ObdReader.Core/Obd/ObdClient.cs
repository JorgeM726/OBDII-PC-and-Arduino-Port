using ObdReader.Core.Elm;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Obd;

public class ObdException : Exception
{
    public ObdException(string message) : base(message)
    {
    }
}

/// <summary>
/// Cliente OBD-II de alto nivel sobre un adaptador ELM327: inicialización, detección de protocolo,
/// códigos de falla, datos en vivo, VIN, monitores y freeze frame.
/// </summary>
/// <param name="Protocol">0 = automático; 1-9 = forzar.</param>
/// <param name="DeepSearch">Si la búsqueda estándar falla, probar las variantes de spec/protocol-variants.csv.</param>
/// <param name="VariantId">Forzar directamente una variante (ignora Protocol y DeepSearch).</param>
public sealed record ConnectOptions(int Protocol = 0, bool DeepSearch = false, string? VariantId = null);

public sealed class ObdClient : IAsyncDisposable
{
    private readonly List<string> _unsupported = [];

    /// <param name="readOnly">Rechaza todo lo que no sea lectura, incluido borrar códigos (spec §2b).</param>
    public ObdClient(IObdTransport transport, bool readOnly = false)
    {
        Elm = new Elm327Connection(transport) { ReadOnly = readOnly };
    }

    public Elm327Connection Elm { get; }

    /// <summary>Protocolo activo (1-9). 0 mientras no se ha detectado.</summary>
    public int ProtocolNumber { get; private set; }

    public ProtocolFamily Family => ObdProtocols.GetFamily(ProtocolNumber);

    public bool IsCan => Family is ProtocolFamily.Can11 or ProtocolFamily.Can29;

    public string AdapterVersion { get; private set; } = string.Empty;

    public string ProtocolDescription { get; private set; } = string.Empty;

    /// <summary>Comandos AT que el adaptador respondió con '?' (típico de clones baratos).</summary>
    public IReadOnlyList<string> UnsupportedAtCommands => _unsupported;

    // ------------------------------------------------------------------ conexión

    /// <summary>Variante activa si se conectó por búsqueda profunda o forzando una variante (spec §3b).</summary>
    public ProtocolVariant? ActiveVariant { get; private set; }

    /// <param name="requestedProtocol">0 = automático; 1-9 = forzar ese protocolo.</param>
    public Task ConnectAsync(int requestedProtocol = 0, IProgress<string>? progress = null, CancellationToken ct = default) =>
        ConnectAsync(new ConnectOptions(requestedProtocol), progress, ct);

    public async Task ConnectAsync(ConnectOptions options, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        ActiveVariant = null;
        progress?.Report("Abriendo conexión con el adaptador…");
        await Elm.OpenAsync(ct).ConfigureAwait(false);

        progress?.Report("Reiniciando el adaptador (ATZ)…");
        await ResetAdapterAsync(ct).ConfigureAwait(false);

        // Dos veces: varios clones ignoran el primer comando tras el reinicio.
        await Elm.SendSetupAsync("ATE0", ct: ct).ConfigureAwait(false);
        await Elm.SendSetupAsync("ATE0", ct: ct).ConfigureAwait(false);

        AdapterVersion = string.Join(" ", await Elm.SendSetupAsync("ATI", ct: ct).ConfigureAwait(false));

        progress?.Report("Configurando el adaptador…");
        foreach (string cmd in BaseSetup)
        {
            await SendAtAsync(cmd, ct).ConfigureAwait(false);
        }

        if (options.VariantId is { } variantId)
        {
            var variant = ObdProtocols.FindVariant(variantId) ?? throw new ObdException($"No existe la variante '{variantId}'.");
            progress?.Report($"Probando la variante {variant.Name}…");
            if (!await TryVariantAsync(variant, ct).ConfigureAwait(false))
            {
                throw new ObdException($"El vehículo no respondió con la variante {variant.Name}.");
            }
            ActiveVariant = variant;
            ProtocolNumber = variant.BaseProtocol;
        }
        else
        {
            progress?.Report("Buscando el protocolo del vehículo (puede tardar hasta 30 s)…");
            ProtocolNumber = await DetectProtocolAsync(options.Protocol, options.DeepSearch, progress, ct).ConfigureAwait(false);
        }
        ProtocolDescription = string.Join(" ", await Elm.SendAsync("ATDP", ct: ct).ConfigureAwait(false));
    }

    // ATCAF1 parece de más porque es lo normal, pero otra app pudo dejar lo contrario grabado en el adaptador. Sin él,
    // "0104" saldría al bus como la petición 04 (borrar códigos).
    private static readonly string[] BaseSetup = ["ATL0", "ATS1", "ATH1", "ATAT1", "ATCAF1"];

    /// <summary>
    /// Reinicia el adaptador y comprueba que reinició. Otra app pudo dejarlo monitoreando: entonces el primer ATZ solo
    /// detiene el monitoreo y contesta '?', y quedarían puestas las cabeceras y el formato de esa app.
    /// </summary>
    private async Task ResetAdapterAsync(CancellationToken ct)
    {
        bool confirmed = false;
        for (int attempt = 0; attempt < 2 && !confirmed; attempt++)
        {
            try
            {
                var response = await Elm.SendSetupAsync("ATZ", TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                confirmed = response.Count > 0 && !response.Any(l => l.Contains('?') || Elm327Connection.IsStopped(l));
            }
            catch (ElmTimeoutException)
            {
                break;  // algunos clones no devuelven el prompt tras ATZ
            }
        }
        await Task.Delay(300, ct).ConfigureAwait(false);
        if (confirmed)
        {
            return;
        }
        // Sin confirmación, ATD deja todo por defecto igual, y un saludo tardío prueba que el ATZ sí reinició. Si no llega
        // ninguno de los dos, no se sabe qué enviaría el adaptador al vehículo.
        var restored = await Elm.SendSetupAsync("ATD", ct: ct).ConfigureAwait(false);
        if (!restored.Any(l => l.Contains("OK", StringComparison.OrdinalIgnoreCase) || l.StartsWith("ELM327", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ObdException("El adaptador no se pudo reiniciar. Desconéctalo unos segundos del vehículo y vuelve a intentar.");
        }
    }

    private async Task<bool> SendAtAsync(string command, CancellationToken ct)
    {
        var response = await Elm.SendSetupAsync(command, ct: ct).ConfigureAwait(false);
        if (response.Any(Elm327Connection.IsStopped))
        {
            response = await Elm.SendSetupAsync(command, ct: ct).ConfigureAwait(false);  // lo interrumpió: no lo ejecutó
        }
        if (response.Any(l => l.Contains('?')))
        {
            if (!_unsupported.Contains(command))
            {
                _unsupported.Add(command);
            }
            return false;
        }
        return true;
    }

    private async Task<int> DetectProtocolAsync(int requested, bool deepSearch, IProgress<string>? progress, CancellationToken ct)
    {
        if (requested != 0)
        {
            progress?.Report($"Probando {ObdProtocols.GetName(requested)}…");
            if (await TryProtocolAsync(requested, ct).ConfigureAwait(false))
            {
                return requested;
            }
            throw new ObdException($"El vehículo no respondió usando {ObdProtocols.GetName(requested)}.");
        }

        // 1) Dejar que el chip busque solo (ATSP0).
        await SendAtAsync("ATSP0", ct).ConfigureAwait(false);
        ProtocolNumber = 0;
        if (await ProbeAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false))
        {
            var dpn = await Elm.SendAsync("ATDPN", ct: ct).ConfigureAwait(false);
            int detected = ObdProtocols.ParseDpn(dpn.FirstOrDefault());
            // Otra sonda, ya con el protocolo elegido: confirma que las peticiones salen con el formato correcto.
            if (detected > 0 && await ProbeAsync(ProbeTimeout(detected), ct).ConfigureAwait(false))
            {
                return detected;
            }
        }

        // 2) Algunos clones fallan con la búsqueda automática: probar uno por uno.
        foreach (int protocol in ObdProtocols.SearchOrder)
        {
            progress?.Report($"Probando {ObdProtocols.GetName(protocol)}…");
            if (await TryProtocolAsync(protocol, ct).ConfigureAwait(false))
            {
                return protocol;
            }
        }

        // 3) Búsqueda profunda (spec §3b).
        if (deepSearch)
        {
            var variants = ObdProtocols.Variants;
            for (int i = 0; i < variants.Count; i++)
            {
                progress?.Report($"Búsqueda profunda {i + 1}/{variants.Count}: {variants[i].Name}…");
                if (await TryVariantAsync(variants[i], ct).ConfigureAwait(false))
                {
                    ActiveVariant = variants[i];
                    return variants[i].BaseProtocol;
                }
            }
            throw new ObdException(
                "El vehículo no respondió ni con la búsqueda profunda. Revisa la pestaña Registro: si todas las variantes de " +
                "K-line dicen 'BUS INIT: ...ERROR', es probable que el adaptador no tenga el circuito de K-line.");
        }
        throw new ObdException(
            "El vehículo no respondió con ningún protocolo estándar. Verifica que la llave esté en ON y que el adaptador esté " +
            "bien conectado; si sigue igual, prueba la 'Búsqueda profunda'.");
    }

    private async Task<bool> TryProtocolAsync(int protocol, CancellationToken ct)
    {
        await SendAtAsync($"ATSP{protocol:X}", ct).ConfigureAwait(false);
        ProtocolNumber = protocol;
        return await ProbeAsync(ProbeTimeout(protocol), ct).ConfigureAwait(false);
    }

    /// <summary>Restablece el adaptador y aplica una variante (spec §3b). true si el vehículo responde.</summary>
    private async Task<bool> TryVariantAsync(ProtocolVariant variant, CancellationToken ct)
    {
        await Elm.SendSetupAsync("ATPC", ct: ct).ConfigureAwait(false);  // cierra la sesión anterior (puede responder '?')
        if (!await SendAtAsync("ATD", ct).ConfigureAwait(false))
        {
            return false;  // seguiría puesta la cabecera de la variante anterior
        }
        await Elm.SendSetupAsync("ATE0", ct: ct).ConfigureAwait(false);
        foreach (string cmd in BaseSetup)
        {
            await SendAtAsync(cmd, ct).ConfigureAwait(false);
        }
        foreach (string cmd in variant.Sequence)
        {
            if (!await SendAtAsync(cmd, ct).ConfigureAwait(false))
            {
                return false;  // el adaptador no soporta este comando: no se puede probar esta variante
            }
        }
        ProtocolNumber = variant.BaseProtocol;
        return await ProbeAsync(ProbeTimeout(variant.BaseProtocol), ct).ConfigureAwait(false);
    }

    // ISO 9141 / KWP con inicialización a 5 baudios tardan varios segundos en despertar la ECU.
    private static TimeSpan ProbeTimeout(int protocol) =>
        protocol is >= 3 and <= 5 ? TimeSpan.FromSeconds(15) : TimeSpan.FromSeconds(8);

    /// <summary>"0100" es la consulta que toda ECU OBD-II debe contestar (PIDs soportados 01-20).</summary>
    private async Task<bool> ProbeAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var lines = await Elm.SendAsync("0100", timeout, ct).ConfigureAwait(false);
            return lines.Any(l => l.Replace(" ", string.Empty).Contains("4100", StringComparison.OrdinalIgnoreCase));
        }
        catch (ElmTimeoutException)
        {
            return false;
        }
    }
    // ------------------------------------------------------------------ peticiones

    /// <summary>
    /// Envía una petición OBD en hexadecimal (p. ej. "010C") y devuelve los mensajes por ECU. Si una ECU pide esperar, se
    /// espera su respuesta.
    /// </summary>
    public async Task<List<ObdMessage>> RequestAsync(string command, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var messages = await RequestOnceAsync(command, timeout, ct).ConfigureAwait(false);
        return messages.Any(AsksToWait) ? await RequestPatientlyAsync(command, messages, ct).ConfigureAwait(false) : messages;
    }

    /// <summary>"7F xx 78": estoy preparando la respuesta. "7F xx 21": estoy ocupada, vuelve a preguntar.</summary>
    private static bool AsksToWait(ObdMessage m) => m.Payload is [0x7F, _, 0x78 or 0x21, ..];

    /// <summary>
    /// Un ELM327 genuino sigue esperando cuando la ECU pide tiempo, pero hay clones que dan la respuesta por terminada. La
    /// verdadera llega después, y mientras tanto la ECU no contesta nada más (visto en una D-Max con el VIN). Se le da al
    /// adaptador su espera más larga, cerca de 1 s, y se vuelve a preguntar.
    /// </summary>
    private async Task<List<ObdMessage>> RequestPatientlyAsync(string command, List<ObdMessage> first, CancellationToken ct)
    {
        const int Attempts = 5;
        await SendAtAsync("ATAT0", ct).ConfigureAwait(false);
        await SendAtAsync("ATSTFF", ct).ConfigureAwait(false);
        try
        {
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                var messages = await RequestOnceAsync(command, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                // Vacía significa que sigue ocupada con la petición anterior.
                if (messages.Any(m => !AsksToWait(m)))
                {
                    return messages;
                }
            }
            return first;
        }
        finally
        {
            // Lo normal del ELM327. Si el enlace se cayó no importa: lo dirá el siguiente comando.
            try
            {
                await SendAtAsync("ATST32", CancellationToken.None).ConfigureAwait(false);
                await SendAtAsync("ATAT1", CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ElmException or IOException)
            {
            }
        }
    }

    private async Task<List<ObdMessage>> RequestOnceAsync(string command, TimeSpan? timeout, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var lines = await Elm.SendAsync(command, timeout, ct).ConfigureAwait(false);
            bool stopped = false;
            foreach (string line in lines)
            {
                string u = line.ToUpperInvariant();
                if (u.StartsWith("NO DATA", StringComparison.Ordinal))
                {
                    return [];
                }
                if (u == "?")
                {
                    throw new ObdException($"El adaptador no reconoce el comando '{command}'.");
                }
                if (u.StartsWith("STOPPED", StringComparison.Ordinal))
                {
                    stopped = true;
                }
                else if (IsBusError(u))
                {
                    // Solo el aviso, sin los datos de la línea: podrían ser el VIN, y este texto se muestra y se registra.
                    throw new ObdException($"Error del adaptador: {line[Math.Max(0, line.IndexOf('<'))..]}");
                }
            }
            if (!stopped)
            {
                return ResponseParser.Parse(lines, Family);
            }
            await Task.Delay(200, ct).ConfigureAwait(false);
        }
        throw new ObdException($"El adaptador interrumpió la respuesta a '{command}' (STOPPED).");
    }

    private static bool IsBusError(string u) =>
        u.StartsWith("UNABLE TO CONNECT", StringComparison.Ordinal) ||
        u.StartsWith("CAN ERROR", StringComparison.Ordinal) ||
        u.StartsWith("BUS ERROR", StringComparison.Ordinal) ||
        u.StartsWith("BUS BUSY", StringComparison.Ordinal) ||
        u.StartsWith("FB ERROR", StringComparison.Ordinal) ||
        u.StartsWith("DATA ERROR", StringComparison.Ordinal) ||
        u.StartsWith("BUFFER FULL", StringComparison.Ordinal) ||
        u.StartsWith("LV RESET", StringComparison.Ordinal) ||
        u.StartsWith("ERR", StringComparison.Ordinal) ||
        // Al final de una línea dañada. Sin esto se descartaría en silencio, y faltarían datos sin que se note.
        u.Contains("<DATA ERROR", StringComparison.Ordinal) ||
        u.Contains("<RX ERROR", StringComparison.Ordinal);

    private static IEnumerable<ObdMessage> Positive(IEnumerable<ObdMessage> messages, byte service, int minLength = 1) =>
        messages.Where(m => m.Payload.Length >= minLength && m.Payload[0] == service + 0x40);

    // ------------------------------------------------------------------ PIDs

    /// <summary>Consulta los mapas de PIDs soportados (0100, 0120, 0140, …) de todas las ECUs.</summary>
    public async Task<SortedSet<int>> GetSupportedPidsAsync(CancellationToken ct = default)
    {
        var supported = new SortedSet<int>();
        for (int basePid = 0; basePid <= 0xE0; basePid += 0x20)
        {
            var messages = await RequestAsync($"01{basePid:X2}", ct: ct).ConfigureAwait(false);
            bool hasNext = false;
            foreach (var m in Positive(messages, 0x01, 6).Where(m => m.Payload[1] == basePid))
            {
                AddSupportBits(supported, basePid, m.Payload.AsSpan(2, 4));
                hasNext |= supported.Contains(basePid + 0x20);
            }
            if (!hasNext)
            {
                break;
            }
        }
        return supported;
    }

    internal static void AddSupportBits(SortedSet<int> set, int basePid, ReadOnlySpan<byte> bits)
    {
        for (int i = 0; i < 32; i++)
        {
            if ((bits[i / 8] & (0x80 >> (i % 8))) != 0)
            {
                set.Add(basePid + i + 1);
            }
        }
    }

    /// <summary>Lee un PID del modo 01. Puede devolver una lectura por cada ECU que conteste.</summary>
    public async Task<List<PidReading>> ReadPidAsync(int pid, CancellationToken ct = default)
    {
        var messages = await RequestAsync($"01{pid:X2}", ct: ct).ConfigureAwait(false);
        return Positive(messages, 0x01, 2)
            .Where(m => m.Payload[1] == pid)
            .Select(m => PidDefinitions.Decode(m.Ecu, pid, m.Payload.AsSpan(2)))
            .ToList();
    }

    // ------------------------------------------------------------------ códigos de falla

    /// <summary>Lee códigos confirmados (03), pendientes (07) y permanentes (0A).</summary>
    public async Task<List<Dtc>> ReadDtcsAsync(CancellationToken ct = default)
    {
        var all = new List<Dtc>();
        all.AddRange(await ReadDtcServiceAsync(0x03, DtcKind.Confirmed, ct).ConfigureAwait(false));
        all.AddRange(await ReadDtcServiceAsync(0x07, DtcKind.Pending, ct).ConfigureAwait(false));
        try
        {
            all.AddRange(await ReadDtcServiceAsync(0x0A, DtcKind.Permanent, ct).ConfigureAwait(false));
        }
        catch (ObdException)
        {
            // El modo 0A no existe en vehículos anteriores a ~2010.
        }
        return all;
    }

    private async Task<List<Dtc>> ReadDtcServiceAsync(byte service, DtcKind kind, CancellationToken ct)
    {
        var messages = await RequestAsync(service.ToString("X2"), TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        return ObdDecoders.ExtractDtcs(messages, service, kind, IsCan);
    }

    /// <summary>
    /// Modo 04: borra códigos, apaga la MIL, borra el freeze frame y reinicia los monitores.
    /// Los códigos permanentes (0A) solo se borran solos cuando la ECU confirma la reparación.
    /// En una conexión de solo lectura lanza <see cref="ReadOnlyException"/> sin enviar nada.
    /// </summary>
    public async Task<bool> ClearDtcsAsync(CancellationToken ct = default)
    {
        var messages = await RequestAsync("04", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        return Positive(messages, 0x04).Any();
    }

    // ------------------------------------------------------------------ información del vehículo

    /// <summary>Modo 09 PID 02: número de identificación vehicular (17 caracteres).</summary>
    public async Task<string?> ReadVinAsync(CancellationToken ct = default)
    {
        var messages = await RequestAsync("0902", TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        return ObdDecoders.ExtractVin(messages, IsCan);
    }

    /// <summary>Estado de la MIL y de los monitores de readiness (prioriza la ECU con la MIL encendida).</summary>
    public async Task<MonitorStatus?> ReadMonitorStatusAsync(CancellationToken ct = default)
    {
        var messages = await RequestAsync("0101", ct: ct).ConfigureAwait(false);
        var statuses = Positive(messages, 0x01, 6)
            .Where(m => m.Payload[1] == 0x01)
            .Select(m => MonitorStatus.Parse(m.Ecu, m.Payload.AsSpan(2, 4)))
            .ToList();
        return statuses.OrderByDescending(s => s.MilOn).ThenByDescending(s => s.DtcCount).FirstOrDefault();
    }

    /// <summary>
    /// Modo 02 (freeze frame): datos guardados en el instante en que se registró el código
    /// que encendió la MIL.
    /// </summary>
    public async Task<FreezeFrame?> ReadFreezeFrameAsync(CancellationToken ct = default)
    {
        var dtcMessages = await RequestAsync("020200", ct: ct).ConfigureAwait(false);
        var dtcMessage = Positive(dtcMessages, 0x02, 5).FirstOrDefault(m => m.Payload[1] == 0x02);
        if (dtcMessage is null)
        {
            return null;
        }
        string ecu = dtcMessage.Ecu;
        if (dtcMessage.Payload[3] == 0 && dtcMessage.Payload[4] == 0)
        {
            return new FreezeFrame(ecu, null, string.Empty, []);
        }
        string code = DtcDecoder.Decode(dtcMessage.Payload[3], dtcMessage.Payload[4]);

        var supported = new SortedSet<int>();
        for (int basePid = 0; basePid <= 0xE0; basePid += 0x20)
        {
            var messages = await RequestAsync($"02{basePid:X2}00", ct: ct).ConfigureAwait(false);
            var bitmap = Positive(messages, 0x02, 7).FirstOrDefault(m => m.Ecu == ecu && m.Payload[1] == basePid);
            if (bitmap is null)
            {
                break;
            }
            AddSupportBits(supported, basePid, bitmap.Payload.AsSpan(3, 4));
            if (!supported.Contains(basePid + 0x20))
            {
                break;
            }
        }

        var readings = new List<PidReading>();
        foreach (int pid in supported.Where(p => p % 0x20 != 0 && p != 0x02))
        {
            var messages = await RequestAsync($"02{pid:X2}00", ct: ct).ConfigureAwait(false);
            var reading = Positive(messages, 0x02, 3).FirstOrDefault(m => m.Ecu == ecu && m.Payload[1] == pid);
            if (reading is not null)
            {
                readings.Add(PidDefinitions.Decode(ecu, pid, reading.Payload.AsSpan(3)));
            }
        }
        return new FreezeFrame(ecu, code, DtcDescriptions.Describe(code), readings);
    }

    /// <summary>Voltaje en el pin 16 del conector OBD, medido por el propio adaptador (ATRV).</summary>
    public async Task<string> ReadBatteryVoltageAsync(CancellationToken ct = default) =>
        string.Join(" ", await Elm.SendAsync("ATRV", ct: ct).ConfigureAwait(false));

    public ValueTask DisposeAsync() => Elm.DisposeAsync();
}
