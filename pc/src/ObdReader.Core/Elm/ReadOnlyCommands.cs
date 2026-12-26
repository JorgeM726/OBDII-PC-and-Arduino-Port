namespace ObdReader.Core.Elm;

/// <summary>
/// Lo único que se puede enviar en modo de solo lectura (spec §2b). Es una lista de lo permitido: lo que no está aquí
/// se rechaza, aunque sea inofensivo. Ningún comando de la lista borra, escribe ni activa nada en el vehículo.
/// </summary>
public static class ReadOnlyCommands
{
    /// <summary>Con espacios incluidos. Más largo que cualquier comando permitido y menor que el búfer de cualquier adaptador.</summary>
    private const int MaxLength = 32;

    /// <summary>Consultas al adaptador. Ninguna cambia cómo se envían las peticiones al vehículo.</summary>
    private static readonly HashSet<string> Queries = ["ATI", "AT@1", "ATDP", "ATDPN", "ATRV", "ATKW", "ATCS", "ATIGN", "ATPPS"];

    /// <summary>
    /// Configuración del adaptador. Solo la envía <see cref="Obd.ObdClient"/>: al conectar, siempre como secuencia completa,
    /// y al esperar una respuesta lenta (ATAT0, ATSTFF y ATST32 solo cambian cuánto espera el adaptador).
    /// Suelta sería peligrosa: una cabecera de K-line usada en CAN saldría con un identificador que no es de diagnóstico.
    /// </summary>
    private static readonly HashSet<string> Setup =
    [
        "ATZ", "ATD", "ATPC", "ATE0", "ATL0", "ATS1", "ATH1", "ATAT1", "ATCAF1",
        "ATAT0", "ATSTFF", "ATST32",
        .. Enumerable.Range(0, 10).Select(n => $"ATSP{n}"),
        .. ObdProtocols.Variants.SelectMany(v => v.Sequence),
    ];

    /// <summary>¿Se puede enviar en cualquier momento, también desde la terminal?</summary>
    public static bool IsAllowed(string command) =>
        Normalize(command) is { } text && (text.StartsWith("AT", StringComparison.Ordinal) ? Queries.Contains(text) : IsReadRequest(text));

    /// <summary>¿Lo puede enviar el núcleo por su cuenta? Es lo anterior más la configuración del adaptador.</summary>
    internal static bool IsAllowedWhileConnecting(string command) =>
        IsAllowed(command) || (Normalize(command) is { } text && Setup.Contains(text));

    // null si trae algo que no debe. Un '\r' en medio metería un segundo comando, que nadie habría revisado.
    private static string? Normalize(string command) =>
        command.Length <= MaxLength && command.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '@')
            ? command.Replace(" ", string.Empty).ToUpperInvariant()
            : null;

    /// <summary>
    /// Servicios de lectura de SAE J1979, con la cantidad exacta de bytes de cada uno. Faltan a propósito el 04 (borra
    /// códigos) y el 08 (activa sistemas), y todos los de UDS y KWP2000: algunos leen, pero otros escriben, codifican o
    /// mueven actuadores. Siempre en pares de dígitos: uno suelto al final es, para el ELM327, un límite de respuestas.
    /// </summary>
    private static bool IsReadRequest(string text)
    {
        if (text.Length < 2 || text.Length % 2 != 0 || !text.All(char.IsAsciiHexDigitUpper))
        {
            return false;
        }
        int data = text.Length / 2 - 1;
        return text[..2] switch
        {
            "01" => data is >= 1 and <= 6,
            "02" => data == 2,
            "03" or "07" or "0A" => data == 0,
            "05" => data is 1 or 2,
            "06" or "09" => data == 1,
            _ => false,
        };
    }
}

/// <summary>El comando no es de lectura y la conexión es de solo lectura: no se envió nada al adaptador.</summary>
public sealed class ReadOnlyException : ElmException
{
    public ReadOnlyException(string command)
        : base($"Bloqueado por seguridad: '{command}' no es un comando de lectura y no se envió al vehículo.")
    {
        Command = command;
    }

    public string Command { get; }
}
