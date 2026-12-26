using Microsoft.Data.Sqlite;
using ObdReader.Core.Calc;

namespace ObdReader.Mobile.Presentation.Trips;

/// <summary>Un viaje guardado.</summary>
/// <param name="Id">0 = todavía no está en la base.</param>
/// <param name="Totals">Los litros van sin calibrar: así, un llenado corrige también los viajes de antes.</param>
/// <param name="PricePerGallon">El precio de ese día. null si no había.</param>
public sealed record SavedTrip(long Id, DateTimeOffset Start, DateTimeOffset End, TripTotals Totals, double? MaxCoolant, double? PricePerGallon)
{
    /// <summary>false en los que guardó una versión que todavía no buscaba frenazos ni acelerones: no se sabe si los hubo.</summary>
    public bool KnowsEvents { get; init; } = true;
}

/// <summary>Un momento del viaje, como mucho uno por segundo.</summary>
/// <param name="Second">Desde el inicio del viaje, por el reloj de la pared: una parada se ve como un hueco.</param>
/// <param name="LitersPerHour">Sin calibrar.</param>
/// <param name="Volts">Como los que siguen, solo está en la muestra en que se leyó: cambia despacio y se pregunta cada varios segundos.</param>
/// <param name="Rail">Presión del riel de combustible, en kPa.</param>
/// <param name="Air">Flujo de aire, en g/s.</param>
/// <param name="Intake">Temperatura del aire de admisión, en °C.</param>
public sealed record TripSample(
    int Second, double Speed, double Rpm, double Load, double LitersPerHour, double? Coolant, double? Volts = null, double? Rail = null, double? Air = null, double? Intake = null);

/// <summary>Un frenazo o un acelerón del viaje (spec §10.6).</summary>
/// <param name="Second">Desde el inicio del viaje, como las muestras.</param>
/// <param name="Peak">En m/s². Negativo al frenar.</param>
public sealed record TripEvent(int Second, double Peak, double SpeedBefore, double SpeedAfter)
{
    public bool IsBraking => Peak < 0;
}

/// <summary>
/// Los viajes, en un archivo SQLite dentro de la app. Los números de cada muestra se guardan como enteros: una hora de manejo ocupa unos 100 KB.
/// No lleva ubicación ni VIN.
/// </summary>
public sealed class TripStore : IDisposable
{
    /// <summary>De la forma del archivo.</summary>
    internal const int Version = 3;

    private readonly string _path;
    private SqliteConnection? _db;

    /// <param name="path">Se crea si no existe, la primera vez que hace falta. ":memory:" en las pruebas.</param>
    public TripStore(string path) => _path = path;

    private SqliteConnection Db
    {
        get
        {
            if (_db is null)
            {
                var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path }.ToString());
                try
                {
                    db.Open();
                    Prepare(db);
                }
                catch
                {
                    db.Dispose();
                    throw;
                }
                _db = db;
            }
            return _db;
        }
    }

    private static void Prepare(SqliteConnection db)
    {
        // WAL y NORMAL: si se apaga el teléfono se pueden perder los últimos segundos, nunca el archivo.
        Run(db, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
        using var version = db.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        int current = Convert.ToInt32(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (current >= Version)
        {
            return;
        }
        // De una versión a la siguiente, sin tocar lo que ya hay.
        Run(db, $"""
            BEGIN;
            {(current < 1 ? Trips : string.Empty)}
            {(current < 2 ? EventTable : string.Empty)}
            ALTER TABLE sample ADD COLUMN volts INTEGER;
            ALTER TABLE sample ADD COLUMN rail INTEGER;
            ALTER TABLE sample ADD COLUMN air INTEGER;
            ALTER TABLE sample ADD COLUMN intake INTEGER;
            CREATE TABLE gone(end INTEGER NOT NULL, km REAL NOT NULL, liters REAL NOT NULL);
            PRAGMA user_version={Version};
            COMMIT;
            """);
    }

    private const string Trips = """
            CREATE TABLE trip(
                id INTEGER PRIMARY KEY AUTOINCREMENT, start INTEGER NOT NULL, end INTEGER NOT NULL,
                km REAL NOT NULL, liters REAL NOT NULL, seconds REAL NOT NULL, idle REAL NOT NULL, max_speed REAL NOT NULL, max_rpm REAL NOT NULL,
                max_coolant REAL, price REAL);
            CREATE INDEX trip_start ON trip(start);
            CREATE TABLE sample(
                trip INTEGER NOT NULL REFERENCES trip(id) ON DELETE CASCADE, second INTEGER NOT NULL,
                speed INTEGER NOT NULL, rpm INTEGER NOT NULL, load INTEGER NOT NULL, fuel INTEGER NOT NULL, coolant INTEGER,
                PRIMARY KEY(trip, second)) WITHOUT ROWID;
            """;

    private const string EventTable = """
            ALTER TABLE trip ADD COLUMN events INTEGER NOT NULL DEFAULT 0;
            CREATE TABLE event(
                trip INTEGER NOT NULL REFERENCES trip(id) ON DELETE CASCADE, second INTEGER NOT NULL,
                peak INTEGER NOT NULL, before INTEGER NOT NULL, after INTEGER NOT NULL,
                PRIMARY KEY(trip, second)) WITHOUT ROWID;
            """;

    /// <summary>Guarda el viaje como está ahora y agrega sus muestras nuevas, todo o nada. Sin precio, conserva el que ya tenía.</summary>
    /// <returns>Su número, para seguir actualizándolo.</returns>
    public long Save(SavedTrip trip, IReadOnlyCollection<TripSample> samples, IReadOnlyCollection<TripEvent>? events = null)
    {
        using var transaction = Db.BeginTransaction();
        using var save = Db.CreateCommand();
        save.Transaction = transaction;
        save.CommandText = """
            INSERT INTO trip(id, start, end, km, liters, seconds, idle, max_speed, max_rpm, max_coolant, price, events)
            VALUES($id, $start, $end, $km, $liters, $seconds, $idle, $speed, $rpm, $coolant, $price, $events)
            ON CONFLICT(id) DO UPDATE SET end=excluded.end, km=excluded.km, liters=excluded.liters, seconds=excluded.seconds, idle=excluded.idle,
                max_speed=excluded.max_speed, max_rpm=excluded.max_rpm, max_coolant=excluded.max_coolant, price=COALESCE(excluded.price, price)
            RETURNING id
            """;
        Bind(save, "$id", trip.Id > 0 ? trip.Id : null);
        Bind(save, "$start", trip.Start.ToUnixTimeSeconds());
        Bind(save, "$end", trip.End.ToUnixTimeSeconds());
        Bind(save, "$km", trip.Totals.Kilometers);
        Bind(save, "$liters", trip.Totals.Liters);
        Bind(save, "$seconds", trip.Totals.Seconds);
        Bind(save, "$idle", trip.Totals.IdleSeconds);
        Bind(save, "$speed", trip.Totals.MaxSpeed);
        Bind(save, "$rpm", trip.Totals.MaxRpm);
        Bind(save, "$coolant", trip.MaxCoolant);
        Bind(save, "$price", trip.PricePerGallon);
        Bind(save, "$events", trip.KnowsEvents ? 1 : 0);
        long id = (long)save.ExecuteScalar()!;

        using var add = Db.CreateCommand();
        add.Transaction = transaction;
        add.CommandText = """
            INSERT OR IGNORE INTO sample(trip, second, speed, rpm, load, fuel, coolant, volts, rail, air, intake)
            VALUES($trip, $second, $speed, $rpm, $load, $fuel, $coolant, $volts, $rail, $air, $intake)
            """;
        foreach (var sample in samples)
        {
            add.Parameters.Clear();
            Bind(add, "$trip", id);
            Bind(add, "$second", sample.Second);
            Bind(add, "$speed", Whole(sample.Speed));
            Bind(add, "$rpm", Whole(sample.Rpm));
            Bind(add, "$load", Whole(sample.Load * 10));
            Bind(add, "$fuel", Whole(sample.LitersPerHour * 1000));
            Bind(add, "$coolant", Whole(sample.Coolant));
            Bind(add, "$volts", Whole(sample.Volts * 100));
            Bind(add, "$rail", Whole(sample.Rail / 10));
            Bind(add, "$air", Whole(sample.Air * 100));
            Bind(add, "$intake", Whole(sample.Intake));
            add.ExecuteNonQuery();
        }
        using var mark = Db.CreateCommand();
        mark.Transaction = transaction;
        mark.CommandText = "INSERT OR IGNORE INTO event(trip, second, peak, before, after) VALUES($trip, $second, $peak, $before, $after)";
        foreach (var item in events ?? [])
        {
            mark.Parameters.Clear();
            Bind(mark, "$trip", id);
            Bind(mark, "$second", item.Second);
            Bind(mark, "$peak", Whole(item.Peak * 100));
            Bind(mark, "$before", Whole(item.SpeedBefore));
            Bind(mark, "$after", Whole(item.SpeedAfter));
            mark.ExecuteNonQuery();
        }
        transaction.Commit();
        return id;
    }

    /// <summary>Todos, del más nuevo al más viejo.</summary>
    public IReadOnlyList<SavedTrip> List()
    {
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT id, start, end, km, liters, seconds, idle, max_speed, max_rpm, max_coolant, price, events FROM trip ORDER BY start DESC, id DESC";
        using var row = command.ExecuteReader();
        var trips = new List<SavedTrip>();
        while (row.Read())
        {
            trips.Add(new SavedTrip(
                row.GetInt64(0), DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(1)), DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(2)),
                new TripTotals(row.GetDouble(3), row.GetDouble(4), row.GetDouble(5), row.GetDouble(6), row.GetDouble(7), row.GetDouble(8)),
                row.IsDBNull(9) ? null : row.GetDouble(9), row.IsDBNull(10) ? null : row.GetDouble(10)) { KnowsEvents = row.GetInt32(11) == 1 });
        }
        return trips;
    }

    public IReadOnlyList<TripSample> Samples(long trip)
    {
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT second, speed, rpm, load, fuel, coolant, volts, rail, air, intake FROM sample WHERE trip=$trip ORDER BY second";
        Bind(command, "$trip", trip);
        using var row = command.ExecuteReader();
        var samples = new List<TripSample>();
        double? Number(int column, double scale = 1) => row.IsDBNull(column) ? null : row.GetInt32(column) * scale;
        while (row.Read())
        {
            samples.Add(new TripSample(
                row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), row.GetInt32(3) / 10.0, row.GetInt32(4) / 1000.0, Number(5),
                Number(6, 0.01), Number(7, 10), Number(8, 0.01), Number(9)));
        }
        return samples;
    }

    /// <summary>Lo que sumaron los viajes desde ese momento, también los borrados: km, y litros sin calibrar.</summary>
    public (double Kilometers, double Liters) MeasuredSince(DateTimeOffset when)
    {
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT TOTAL(km), TOTAL(liters) FROM gone WHERE end > $when";
        Bind(command, "$when", when.ToUnixTimeSeconds());
        double kilometers, liters;
        using (var row = command.ExecuteReader())
        {
            row.Read();
            (kilometers, liters) = (row.GetDouble(0), row.GetDouble(1));
        }
        foreach (var trip in List().Where(t => t.End > when))
        {
            var (moved, used) = trip.Start >= when ? (1, 1) : PartAfter(trip, (int)Math.Ceiling((when - trip.Start).TotalSeconds));
            kilometers += trip.Totals.Kilometers * moved;
            liters += trip.Totals.Liters * used;
        }
        return (kilometers, liters);
    }

    /// <summary>Qué parte del viaje, de 0 a 1, va después de ese segundo: de la distancia y del combustible.</summary>
    private (double Kilometers, double Liters) PartAfter(SavedTrip trip, int second)
    {
        double[] total = [0, 0], after = [0, 0];
        var samples = Samples(trip.Id);
        foreach (var (a, b) in samples.Zip(samples.Skip(1)).Where(pair => pair.Second.Second - pair.First.Second <= Core.Calc.Trip.MaxGapSeconds))
        {
            double seconds = b.Second - a.Second;
            double[] step = [(a.Speed + b.Speed) * seconds, (a.LitersPerHour + b.LitersPerHour) * seconds];
            for (int i = 0; i < 2; i++)
            {
                total[i] += step[i];
                after[i] += a.Second >= second ? step[i] : 0;
            }
        }
        // Sin muestras (viajes de la primera versión), por tiempo.
        double byTime = 1 - Math.Clamp(second / Math.Max(1, (trip.End - trip.Start).TotalSeconds), 0, 1);
        return (total[0] > 0 ? after[0] / total[0] : byTime, total[1] > 0 ? after[1] / total[1] : byTime);
    }

    /// <summary>Frenazos y acelerones, en orden.</summary>
    public IReadOnlyList<TripEvent> Events(long trip)
    {
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT second, peak, before, after FROM event WHERE trip=$trip ORDER BY second";
        Bind(command, "$trip", trip);
        using var row = command.ExecuteReader();
        var events = new List<TripEvent>();
        while (row.Read())
        {
            events.Add(new TripEvent(row.GetInt32(0), row.GetInt32(1) / 100.0, row.GetInt32(2), row.GetInt32(3)));
        }
        return events;
    }

    /// <summary>Se borra el viaje, con todas sus muestras. Quedan sueltos sus km y sus litros: el diésel se gastó igual.</summary>
    public void Delete(long trip)
    {
        using var transaction = Db.BeginTransaction();
        using var command = Db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO gone SELECT end, km, liters FROM trip WHERE id=$trip; DELETE FROM trip WHERE id=$trip";
        Bind(command, "$trip", trip);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Una copia completa en un archivo nuevo, aunque se esté guardando un viaje.</summary>
    public void CopyTo(string path)
    {
        using var command = Db.CreateCommand();
        command.CommandText = "VACUUM INTO $path";
        Bind(command, "$path", path);
        command.ExecuteNonQuery();
    }

    public void Dispose() => _db?.Dispose();

    private static long? Whole(double? value) => value is { } number ? (long)Math.Round(number) : null;

    private static void Bind(SqliteCommand command, string name, object? value) => command.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static void Run(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
