using System.Text;

namespace ObdReader.Core.Obd;

public enum DtcKind
{
    /// <summary>Modo 03: códigos confirmados (los que encienden la luz MIL).</summary>
    Confirmed,

    /// <summary>Modo 07: códigos pendientes (detectados en el ciclo actual o el último).</summary>
    Pending,

    /// <summary>Modo 0A: códigos permanentes (no se borran con el modo 04).</summary>
    Permanent,
}

public sealed record Dtc(string Code, DtcKind Kind, string Ecu, string Description);

/// <summary>Formato SAE J2012 / ISO 15031-6: 2 bytes → letra + 4 dígitos (p. ej. 01 33 → P0133).</summary>
public static class DtcDecoder
{
    private static readonly char[] Systems = ['P', 'C', 'B', 'U'];

    public static string Decode(byte a, byte b) =>
        $"{Systems[a >> 6]}{(a >> 4) & 0x03}{a & 0x0F:X}{b:X2}";

    public static (byte A, byte B) Encode(string code)
    {
        if (code.Length != 5)
        {
            throw new ArgumentException("Un DTC tiene 5 caracteres, p. ej. P0301.", nameof(code));
        }
        int system = Array.IndexOf(Systems, char.ToUpperInvariant(code[0]));
        if (system < 0)
        {
            throw new ArgumentException("La primera letra debe ser P, C, B o U.", nameof(code));
        }
        int d1 = code[1] - '0';
        int d2 = Convert.ToInt32(code[2].ToString(), 16);
        byte b = Convert.ToByte(code[3..], 16);
        return ((byte)((system << 6) | (d1 << 4) | d2), b);
    }
}

/// <summary>
/// Descripciones de códigos. Las incluidas vienen de spec/dtc-descriptions.csv (tabla generada) y permite cargar un CSV propio con más descripciones.
/// Para un código sin descripción, devuelve su categoría según la estructura estándar.
/// </summary>
public static class DtcDescriptions
{
    private static readonly Dictionary<string, string> Custom = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Carga descripciones adicionales desde un CSV con líneas "CODIGO;Descripción"
    /// (también acepta coma o tabulador). Devuelve cuántas se cargaron.
    /// </summary>
    public static int LoadCsv(string path)
    {
        int count = 0;
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            int sep = line.IndexOfAny([';', ',', '\t']);
            if (sep != 5)
            {
                continue;
            }
            string code = line[..5].Trim();
            string description = line[(sep + 1)..].Trim().Trim('"');
            if (description.Length > 0)
            {
                Custom[code] = description;
                count++;
            }
        }
        return count;
    }

    public static string Describe(string code)
    {
        if (Custom.TryGetValue(code, out var custom))
        {
            return custom;
        }
        if (SpecTables.DtcDescriptions.TryGetValue(code, out var builtIn))
        {
            return builtIn;
        }
        return Category(code);
    }

    /// <summary>Descripción genérica a partir de la estructura del código (letra, alcance y subsistema).</summary>
    public static string Category(string code)
    {
        if (code.Length != 5)
        {
            return "Código no estándar";
        }
        char letter = char.ToUpperInvariant(code[0]);
        string system = letter switch
        {
            'P' => "Tren motriz",
            'C' => "Chasis",
            'B' => "Carrocería",
            'U' => "Red / comunicación",
            _ => "Sistema desconocido",
        };
        string scope = code[1] switch
        {
            '0' => "genérico (SAE)",
            '1' => "específico del fabricante",
            '2' => letter == 'P' ? "genérico (SAE)" : "específico del fabricante",
            '3' => letter == 'P' ? "fabricante / reservado" : "reservado",
            _ => "alcance desconocido",
        };
        string subsystem = string.Empty;
        if (letter == 'P' && code[1] is '0' or '1' or '2')
        {
            subsystem = char.ToUpperInvariant(code[2]) switch
            {
                '0' => "aire/combustible y emisiones",
                '1' or '2' => "medición de aire y combustible",
                '3' => "encendido / fallas de combustión",
                '4' => "controles auxiliares de emisiones",
                '5' => "velocidad, ralentí y entradas auxiliares",
                '6' => "computadora y circuitos de salida",
                '7' or '8' or '9' => "transmisión",
                'A' or 'B' or 'C' => "propulsión híbrida",
                _ => string.Empty,
            };
        }
        return subsystem.Length > 0
            ? $"{system}, {scope} – {subsystem} (sin descripción específica)"
            : $"{system}, {scope} (sin descripción específica)";
    }
}
