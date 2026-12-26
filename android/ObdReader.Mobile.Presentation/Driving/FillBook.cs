using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.Driving;

/// <summary>Un llenado que anotó el usuario.</summary>
/// <param name="Gallons">null en el que dejó una versión anterior, que no los preguntaba.</param>
/// <param name="Cost">Lo que se pagó, en quetzales. null si no se escribió.</param>
/// <param name="MeasuredKilometers">Los que la app llevaba medidos en total en ese momento.</param>
/// <param name="MeasuredLiters">Los litros que llevaba estimados en total, sin calibrar.</param>
public sealed record TankFill(DateTimeOffset Date, double Odometer, double? Gallons, double? Cost, bool IsFull, double MeasuredKilometers, double MeasuredLiters);

/// <summary>
/// El historial de llenados y todo lo que la app ha medido. De los dos salen la calibración, el rendimiento y lo que queda en el tanque: nada de
/// eso se guarda, así que corregir o borrar un llenado corrige también lo demás.
/// </summary>
public sealed class FillBook
{
    private readonly AppSettings _settings, _truck;
    private FuelState? _state;

    /// <param name="truck">De donde sale el motor elegido, aunque los llenados sean del simulador.</param>
    public FillBook(AppSettings settings, AppSettings truck)
    {
        (_settings, _truck) = (settings, truck);
        Fills = settings.Fills;
        Measured = settings.Measured ?? default;
    }

    /// <summary>Del más viejo al más nuevo.</summary>
    public IReadOnlyList<TankFill> Fills { get; private set; }

    /// <summary>Todo lo que la app ha medido en su vida: km, y litros sin calibrar.</summary>
    public (double Kilometers, double Liters) Measured { get; private set; }

    public FuelState State => _state ??= FuelLog.Read(ForCalc(), Measured.Kilometers, Measured.Liters, Capacity, _truck.IsThreeLiters ? DMax2015.ThreeLitersFactor : 1);

    /// <summary>Litros que le caben al tanque.</summary>
    public double Capacity
    {
        get => _settings.TankCapacity ?? DMax2015.TankLiters;
        set
        {
            _settings.TankCapacity = value;
            _state = null;
        }
    }

    public void Add(double kilometers, double liters)
    {
        Measured = (Measured.Kilometers + kilometers, Measured.Liters + liters);
        _state = null;
    }

    public void Save() => _settings.Measured = Measured;

    /// <summary>Cambió algo que no está aquí: el motor elegido.</summary>
    public void Refresh() => _state = null;

    /// <summary>El que va antes de esa fecha y el que va después.</summary>
    public (TankFill? Before, TankFill? After) Around(DateTimeOffset date, TankFill? except = null)
    {
        var others = Fills.Where(f => f != except).ToList();
        return (others.LastOrDefault(f => f.Date <= date), others.FirstOrDefault(f => f.Date > date));
    }

    /// <summary>Lo medido nunca retrocede de un llenado al siguiente, aunque se hayan borrado viajes de en medio.</summary>
    public TankFill Fit(TankFill fill, TankFill? replaces = null)
    {
        var (before, after) = Around(fill.Date, replaces);
        double Between(double value, double low, double high) => Math.Max(low, Math.Min(value, high));
        return fill with
        {
            MeasuredKilometers = Between(fill.MeasuredKilometers, before?.MeasuredKilometers ?? 0, after?.MeasuredKilometers ?? Measured.Kilometers),
            MeasuredLiters = Between(fill.MeasuredLiters, before?.MeasuredLiters ?? 0, after?.MeasuredLiters ?? Measured.Liters),
        };
    }

    /// <param name="replaces">El que se está corrigiendo.</param>
    public void Put(TankFill fill, TankFill? replaces = null) => Set(Fills.Where(f => f != replaces).Append(Fit(fill, replaces)));

    public void Remove(TankFill fill) => Set(Fills.Where(f => f != fill));

    /// <summary>Lo que marca el tablero ahora: lo que se manejó sin la app también gastó.</summary>
    public void Check(double odometer)
    {
        _settings.OdometerCheck = (odometer, Measured.Kilometers, Measured.Liters);
        _state = null;
    }

    /// <summary>km por litro desde el lleno anterior hasta ese. null si no se puede saber o no es creíble.</summary>
    public double? KmPerLiter(TankFill fill)
    {
        var fills = ForCalc();
        return FuelLog.Tank(fills, Fills.ToList().IndexOf(fill)) is { } tank ? tank.Kilometers / tank.Liters : null;
    }

    private void Set(IEnumerable<TankFill> fills)
    {
        _settings.Fills = Fills = [.. fills.OrderBy(f => f.Date).ThenBy(f => f.Odometer)];
        _state = null;
    }

    private List<Fill> ForCalc()
    {
        List<Fill> fills = [.. Fills.Select(f => new Fill(f.Odometer, f.Gallons * DieselFuel.LitersPerGallon, f.IsFull, f.MeasuredKilometers, f.MeasuredLiters))];
        // La corrección con el tablero es como un llenado de 0 litros, y solo vale para el tanque de ahora.
        if (_settings.OdometerCheck is { } check && fills.Count > 0 && check.Odometer >= fills[^1].Odometer && check.Kilometers >= fills[^1].MeasuredKilometers)
        {
            fills.Add(new Fill(check.Odometer, 0, IsFull: false, check.Kilometers, check.Liters));
        }
        return fills;
    }
}
