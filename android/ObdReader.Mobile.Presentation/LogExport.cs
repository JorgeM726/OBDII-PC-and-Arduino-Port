using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation;

/// <summary>El registro como archivo de texto para compartir. Por defecto no incluye el VIN, que es un dato personal.</summary>
public static partial class LogExport
{
    private const string Sent = ">>";

    /// <summary>Tres bytes seguidos o más: una respuesta con datos. "NO DATA" o "BUS INIT: ...ERROR" no lo son.</summary>
    [GeneratedRegex("(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{2} ?){3,}")]
    private static partial Regex Bytes();

    /// <summary>"7E8 03 7F 09 78": la ECU no dio el VIN, y el último byte dice por qué. No hay nada que ocultar.</summary>
    [GeneratedRegex("(?:[0-9A-F]{3}|(?:[0-9A-F]{2} ){3}[0-9A-F]{2}) 03 7F 09 [0-9A-F]{2}")]
    private static partial Regex Refusal();

    private static bool MayHaveVin(string text) => Bytes().IsMatch(Refusal().Replace(text, string.Empty));

    public static string FileName(DateTime now) => $"registro-obd-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt";

    public static string Build(ObdSession session, IReadOnlyList<string> lines, bool includeVin, AppDetails app, DateTime now)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Lector OBD2 {app.AppVersion} · {app.System}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Exportado: {now:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Adaptador: {session.AdapterInfo}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Protocolo: {session.ProtocolInfo.Replace("\n", "  ·  ")}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Comandos AT no soportados: {session.Unsupported}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Estado: {(includeVin || !MayHaveVin(session.Status) ? session.Status : "(oculto: puede contener el VIN)")}");
        text.AppendLine();
        foreach (string line in includeVin ? lines : HideVin(lines))
        {
            text.AppendLine(line);
        }
        return text.ToString();
    }

    public static bool ContainsVin(IReadOnlyList<string> lines) => !HideVin(lines).SequenceEqual(lines);

    /// <summary>
    /// Tapa los datos que siguen a la petición del VIN (0902): la respuesta, completa o a medias, y los errores que la citan.
    /// Lo que no trae datos se deja, porque dice por qué no se pudo leer.
    /// </summary>
    private static IEnumerable<string> HideVin(IReadOnlyList<string> lines)
    {
        // El registro guarda las últimas líneas: si la primera es una respuesta, no se sabe a qué contestaba.
        bool mayHaveVin = true;
        foreach (string line in lines)
        {
            // "HH:mm:ss.fff >> 0902"
            string[] parts = line.Split(' ', 3);
            string prefix = parts.Length > 1 ? parts[1] : string.Empty;
            string text = parts.Length > 2 ? parts[2] : string.Empty;
            if (prefix == Sent)
            {
                mayHaveVin = text.Replace(" ", string.Empty).StartsWith("0902", StringComparison.Ordinal);
            }
            else if (mayHaveVin && MayHaveVin(text))
            {
                yield return $"{parts[0]} {prefix} (oculto: puede contener el VIN)";
                continue;
            }
            yield return line;
        }
    }
}
