using Microsoft.Data.Sqlite;

namespace ObdReader.Mobile.Presentation.Trips;

/// <summary>Un punto de la ruta.</summary>
/// <param name="Second">Desde el inicio del viaje, como las muestras.</param>
/// <param name="Speed">Del GPS, en km/h. null si no la dio.</param>
public sealed record RoutePoint(int Second, double Latitude, double Longitude, double? Speed);

/// <summary>
/// Por dónde fue cada viaje. En un archivo aparte de los viajes, porque la ubicación no va en el respaldo de Android (Resources/xml/*backup*).
/// </summary>
public sealed class RouteStore(string path) : IDisposable
{
    private SqliteConnection? _db;

    private SqliteConnection Db
    {
        get
        {
            if (_db is null)
            {
                var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
                try
                {
                    db.Open();
                    using var prepare = db.CreateCommand();
                    prepare.CommandText = """
                        PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA secure_delete=ON;
                        CREATE TABLE IF NOT EXISTS route(trip INTEGER PRIMARY KEY, start INTEGER NOT NULL);
                        CREATE TABLE IF NOT EXISTS point(trip INTEGER NOT NULL, second INTEGER NOT NULL, lat INTEGER NOT NULL, lon INTEGER NOT NULL, speed INTEGER,
                            PRIMARY KEY(trip, second)) WITHOUT ROWID;
                        """;
                    prepare.ExecuteNonQuery();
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

    /// <param name="start">El inicio del viaje: si la base de viajes se restauró de un respaldo, el mismo número puede ser otro viaje.</param>
    public void Save(long trip, DateTimeOffset start, IReadOnlyCollection<RoutePoint> points)
    {
        using var transaction = Db.BeginTransaction();
        if (!Matches(trip, start, transaction))
        {
            Execute("DELETE FROM point WHERE trip=$trip; INSERT OR REPLACE INTO route(trip, start) VALUES($trip, $start)", transaction, ("$trip", trip), ("$start", start.ToUnixTimeSeconds()));
        }
        foreach (var point in points)
        {
            Execute(
                "INSERT OR IGNORE INTO point(trip, second, lat, lon, speed) VALUES($trip, $second, $lat, $lon, $speed)", transaction, ("$trip", trip), ("$second", point.Second),
                ("$lat", (long)Math.Round(point.Latitude * 1e6)), ("$lon", (long)Math.Round(point.Longitude * 1e6)), ("$speed", point.Speed is { } speed ? (long)Math.Round(speed * 10) : DBNull.Value));
        }
        transaction.Commit();
    }

    public IReadOnlyList<RoutePoint> Points(long trip, DateTimeOffset start)
    {
        if (!Matches(trip, start, null))
        {
            return [];
        }
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT second, lat, lon, speed FROM point WHERE trip=$trip ORDER BY second";
        command.Parameters.AddWithValue("$trip", trip);
        using var row = command.ExecuteReader();
        var points = new List<RoutePoint>();
        while (row.Read())
        {
            points.Add(new RoutePoint(row.GetInt32(0), row.GetInt64(1) / 1e6, row.GetInt64(2) / 1e6, row.IsDBNull(3) ? null : row.GetInt64(3) / 10.0));
        }
        return points;
    }

    /// <summary>Sin dejar rastro en el archivo, ni en el de cambios que lo acompaña.</summary>
    public void Delete(long trip)
    {
        Execute("DELETE FROM point WHERE trip=$trip; DELETE FROM route WHERE trip=$trip", null, ("$trip", trip));
        Execute("PRAGMA wal_checkpoint(TRUNCATE)", null);
    }

    /// <summary>Todas, y que no quede rastro en el archivo.</summary>
    public void DeleteAll()
    {
        Execute("DELETE FROM point; DELETE FROM route", null);
        Execute("VACUUM", null);
        Execute("PRAGMA wal_checkpoint(TRUNCATE)", null);
    }

    public bool Any()
    {
        using var command = Db.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM point)";
        return (long)command.ExecuteScalar()! == 1;
    }

    /// <summary>Una copia completa en un archivo nuevo.</summary>
    public void CopyTo(string path) => Execute("VACUUM INTO $path", null, ("$path", path));

    public void Dispose() => _db?.Dispose();

    private bool Matches(long trip, DateTimeOffset start, SqliteTransaction? transaction)
    {
        using var command = Db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT start FROM route WHERE trip=$trip";
        command.Parameters.AddWithValue("$trip", trip);
        return command.ExecuteScalar() is long saved && saved == start.ToUnixTimeSeconds();
    }

    private void Execute(string sql, SqliteTransaction? transaction, params (string Name, object Value)[] parameters)
    {
        using var command = Db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        command.ExecuteNonQuery();
    }
}
