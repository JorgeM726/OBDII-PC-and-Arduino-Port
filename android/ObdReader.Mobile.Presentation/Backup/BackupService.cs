using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.Backup;

/// <summary>Qué trae un respaldo.</summary>
public sealed record BackupInfo(DateTimeOffset Date, int Trips, int Fills, bool HasRoutes, int Services = 0);

/// <summary>
/// Un archivo .zip con todo lo del usuario: viajes, rutas, llenados, mantenimientos y ajustes. Recuperarlo se hace en dos pasos: aquí se comprueba y se deja preparado, y
/// al volver a abrir la app se pone en su lugar antes de que nadie use los datos. Si algo se corta a medias, se termina la próxima vez.
/// </summary>
public sealed class BackupService(AppSettings settings, TripStore trips, RouteStore routes, string folder, string appVersion, TimeProvider clock)
{
    private const string App = "obdreader";
    private const int Format = 1;
    private const string ManifestFile = "respaldo.json", SettingsFile = "ajustes.json";
    private const string PendingFolder = "por-recuperar", ReadyFile = "listo";
    private const long MaxBytes = 500_000_000;

    /// <summary>Los nombres con que la app guarda sus bases dentro de su carpeta.</summary>
    public const string TripsFile = "viajes.db", RoutesFile = "rutas.db";

    private string Pending => Path.Combine(folder, PendingFolder);

    public BackupInfo Create(Stream output)
    {
        string work = Path.Combine(folder, "respaldo");
        DeleteFolder(work);
        Directory.CreateDirectory(work);
        try
        {
            string tripsCopy = Path.Combine(work, TripsFile), routesCopy = Path.Combine(work, RoutesFile);
            trips.CopyTo(tripsCopy);
            routes.CopyTo(routesCopy);
            var info = new BackupInfo(clock.GetUtcNow(), trips.List().Count, settings.Fills.Count, routes.Any(), settings.Services.Count);
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            Write(zip, ManifestFile, JsonSerializer.SerializeToUtf8Bytes(new Manifest(App, Format, appVersion, info.Date, info.HasRoutes), BackupJson.Default.Manifest));
            Write(zip, SettingsFile, JsonSerializer.SerializeToUtf8Bytes(settings.Export(), BackupJson.Default.DictionaryStringString));
            zip.CreateEntryFromFile(tripsCopy, TripsFile);
            if (info.HasRoutes)
            {
                zip.CreateEntryFromFile(routesCopy, RoutesFile);
            }
            return info;
        }
        finally
        {
            DeleteFolder(work);
        }
    }

    private static void Write(ZipArchive zip, string name, byte[] content)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(content);
    }

    /// <summary>Comprueba un respaldo y lo deja preparado. Todavía no cambia nada: falta <see cref="Accept"/>.</summary>
    /// <returns>Qué trae, o por qué no sirve.</returns>
    public (BackupInfo? Info, string Problem) Prepare(Stream input)
    {
        Discard();
        Directory.CreateDirectory(Pending);
        try
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.GetEntry(ManifestFile) is not { } entry || Read(entry, BackupJson.Default.Manifest) is not { App: App } manifest)
            {
                return Refuse("Ese archivo no es un respaldo de esta app.");
            }
            if (manifest.Format > Format)
            {
                return Refuse($"Ese respaldo es de una versión más nueva ({manifest.Version}). Actualiza la app y vuelve a intentarlo.");
            }
            foreach (string name in new[] { ManifestFile, SettingsFile, TripsFile }.Concat(manifest.HasRoutes ? [RoutesFile] : []))
            {
                if (zip.GetEntry(name) is not { Length: < MaxBytes } part)
                {
                    return Refuse("El respaldo está incompleto. No se cambió nada.");
                }
                part.ExtractToFile(Path.Combine(Pending, name));  // con nombre fijo: el del archivo no decide dónde se escribe
            }
            var saved = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(Pending, SettingsFile)), BackupJson.Default.DictionaryStringString) ?? [];
            int? count = Check(Path.Combine(Pending, TripsFile), "trip", oldest: 1, TripStore.Version);
            if (count is null || (manifest.HasRoutes && Check(Path.Combine(Pending, RoutesFile), "route", oldest: 0, newest: 0) is null))
            {
                return Refuse("El respaldo está dañado, o es de una versión más nueva. No se cambió nada.");
            }
            return (new BackupInfo(manifest.Date, count.Value, AppSettings.CountFills(saved), manifest.HasRoutes, AppSettings.CountServices(saved)), string.Empty);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or NotSupportedException)
        {
            return Refuse("Ese archivo no se puede leer como respaldo. No se cambió nada.");
        }
    }

    private (BackupInfo?, string) Refuse(string why)
    {
        Discard();
        return (null, why);
    }

    /// <summary>El usuario dijo que sí: la próxima vez que se abra la app se pone en su lugar.</summary>
    public void Accept() => File.WriteAllText(Path.Combine(Pending, ReadyFile), string.Empty);

    public void Discard() => DeleteFolder(Pending);

    /// <summary>Al abrir la app y antes de usar ningún dato: pone en su lugar el respaldo aceptado. Se puede repetir si se cortó a medias.</summary>
    /// <returns>true si había uno.</returns>
    public static bool ApplyAccepted(string folder, ISettingsStore store)
    {
        string pending = Path.Combine(folder, PendingFolder);
        if (!File.Exists(Path.Combine(pending, ReadyFile)))
        {
            DeleteFolder(pending);  // se eligió, pero no se aceptó
            return false;
        }
        bool hasRoutes = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(pending, ManifestFile)), BackupJson.Default.Manifest) is { HasRoutes: true };
        foreach (string name in new[] { TripsFile, RoutesFile })
        {
            string source = Path.Combine(pending, name), target = Path.Combine(folder, name);
            bool isHere = File.Exists(source);
            if (isHere || (name == RoutesFile && !hasRoutes))
            {
                // El diario de la base vieja no debe aplicarse a la nueva.
                foreach (string suffix in new[] { "-wal", "-shm", "-journal", string.Empty })
                {
                    File.Delete(target + suffix);
                }
            }
            if (isHere)
            {
                File.Move(source, target);
            }
        }
        new AppSettings(store).Import(JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(pending, SettingsFile)), BackupJson.Default.DictionaryStringString) ?? []);
        DeleteFolder(pending);
        return true;
    }

    private static Manifest? Read(ZipArchiveEntry entry, System.Text.Json.Serialization.Metadata.JsonTypeInfo<Manifest> type)
    {
        using var stream = entry.Open();
        return JsonSerializer.Deserialize(stream, type);
    }

    /// <returns>Cuántas filas tiene esa tabla. null si la base está dañada o es más nueva que esta app.</returns>
    private static int? Check(string path, string table, int oldest, int newest)
    {
        try
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            db.Open();
            object? Ask(string sql)
            {
                using var command = db.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar();
            }

            return Ask("PRAGMA quick_check") is "ok" && Convert.ToInt32(Ask("PRAGMA user_version"), System.Globalization.CultureInfo.InvariantCulture) is var version && version >= oldest && version <= newest
                ? Convert.ToInt32(Ask($"SELECT COUNT(*) FROM {table}"), System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}

/// <param name="Format">Sube si cambia lo que hay adentro.</param>
internal sealed record Manifest(string App, int Format, string Version, DateTimeOffset Date, bool HasRoutes);

// Sin reflexión: en la versión final se quita lo que parece que nadie usa.
[System.Text.Json.Serialization.JsonSerializable(typeof(Manifest))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class BackupJson : System.Text.Json.Serialization.JsonSerializerContext;
