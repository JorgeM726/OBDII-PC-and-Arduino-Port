using System.Globalization;
using System.Text.RegularExpressions;

namespace ObdReader.Mobile.Presentation.Receipts;

/// <summary>Lo que se pudo sacar de una factura de combustible.</summary>
/// <param name="Gallons">Solo si galones por precio da el total del renglón. Lo mismo vale para <paramref name="Price"/>.</param>
/// <param name="Total">Lo que se pagó por el combustible, en quetzales. Sin los galones, solo si la factura lo repite.</param>
/// <param name="Time">La de la compra. Muchas facturas no la traen.</param>
/// <param name="HasOtherDates">La factura trae otra fecha posible: no es seguro que sea esta.</param>
public sealed partial record Receipt(double? Gallons, double? Price, double? Total, DateOnly? Date, TimeOnly? Time, bool HasOtherDates = false)
{
    // Entre estos precios por galón, y entre estos galones, cabe cualquier llenado de una camioneta.
    private const double MinPrice = 10, MaxPrice = 100, MinGallons = 0.1, MaxGallons = 60;

    public static Receipt Empty { get; } = new(null, null, null, null, null);

    /// <summary>
    /// El lector confunde cifras. Una combinación se acepta solo si la cuenta cuadra: es la única forma de saber que leyó bien. Ante la duda no se dice nada:
    /// un dato que falta se escribe, uno equivocado se guarda sin que nadie lo note.
    /// </summary>
    /// <param name="rows">Los renglones, de arriba abajo.</param>
    /// <param name="usualPrice">El precio por galón de estos días, si se sabe. Ayuda a no confundirlo con los galones.</param>
    public static Receipt Read(IReadOnlyList<string> rows, DateOnly today, double? usualPrice = null)
    {
        var lines = rows.Select(row => new Line(row, Numbers(row))).ToList();
        int Times(double amount) => lines.Count(line => line.Numbers.Any(n => n.Value == amount));
        var totals = lines.Where(line => line.IsTotal).SelectMany(line => line.Numbers).Where(n => n.Decimals == 2).ToList();
        bool? isPriceFirst = lines.Select(line => HeaderOrder(line.Text)).FirstOrDefault(order => order is not null);

        Item? Fit(Line line) => (
            from a in line.Numbers
            from b in line.Numbers
            where a.At < b.At
            from isSwapped in new[] { false, true }
            let g = isSwapped ? b : a
            let p = isSwapped ? a : b
            where g.Value is >= MinGallons and <= MaxGallons && p.Decimals == 2 && p.Value is >= MinPrice and <= MaxPrice
            from t in line.Numbers.Where(t => t.At > b.At && t.Decimals == 2).Select(t => (Number: t, IsBeside: true)).Concat(totals.Select(t => (Number: t, IsBeside: false)))
            let error = Math.Abs(g.Value * p.Value - t.Number.Value)
            where error <= Rounding(g, p)
            // La cuenta da lo mismo al revés: manda el encabezado; si no hay, el precio de estos días; si no se sabe, los galones van primero.
            let order = isPriceFirst is { } first ? (isSwapped == first ? 0 : 1) : usualPrice is { } usual ? Math.Abs(Math.Log(p.Value / usual)) < 0.25 ? 0 : 1 : 0
            orderby order, isSwapped, Math.Min(Times(t.Number.Value), 2) descending, g.Doubts + p.Doubts + t.Number.Doubts, t.IsBeside descending, error
            select new Item(g.Value, p.Value, t.Number.Value)).FirstOrDefault();

        // Un renglón que nombra el combustible y trae números es el del combustible: si no cuadra, ningún otro lo reemplaza.
        var fuel = lines.Where(line => line.IsFuel && line.Numbers.Count > 1).ToList();
        var others = lines.Where(line => line is { IsFuel: false, IsTotal: false, IsApart: false }).Select(Fit).OfType<Item>().Distinct().ToList();
        var paid = totals.Where(t => t.Doubts == 0 && Times(t.Value) > 1).Select(t => t.Value).Distinct().ToList();
        var item = fuel.Count > 0 ? fuel.Select(Fit).OfType<Item>().MaxBy(i => i.Gallons * i.Price) : others is [var only] && !lines.Any(line => line.IsExtra && line.Numbers.Count > 1) ? only : null;
        double? total = item is not null
            ? paid is [var less] && less < item.Total && less > item.Total / 2 ? less : item.Total  // con descuento se paga menos que lo que dice el renglón
            : paid is [var all] && others.Count == 0 ? all : null;  // con otra compra, el total no es del combustible
        var (date, time, hasOtherDates) = When(rows, today);
        return new Receipt(item?.Gallons, item?.Price, total, date, time, hasOtherDates);
    }

    /// <summary>Lo que falta en esta, tomado de otra lectura de la misma foto. La fecha y su hora van juntas.</summary>
    public Receipt Or(Receipt other)
    {
        var numbers = Gallons is not null || (other.Gallons is null && Total is not null) ? this : other;
        var date = Date is not null ? this : other;
        return numbers with { Date = date.Date, Time = date.Time, HasOtherDates = date.HasOtherDates };
    }

    /// <summary>Cuántos renglones se leen en su orden: "TOTAL 472.07" y no "472.07 TOTAL". Con el papel de cabeza o de lado casi no hay.</summary>
    internal static int Order(IReadOnlyList<string> rows) => rows.Count(row => InOrder().IsMatch(row));

    private sealed record Item(double Gallons, double Price, double Total);

    private sealed record Line(string Text, List<Number> Numbers)
    {
        /// <summary>Un aditivo o un aceite también puede decir "diésel".</summary>
        public bool IsExtra { get; } = ExtraRow().IsMatch(Text);

        /// <summary>Impuestos, descuentos, el efectivo que se entregó: montos que no son lo que costó.</summary>
        public bool IsApart { get; } = ApartRow().IsMatch(Text);

        public bool IsFuel => !IsExtra && !IsApart && FuelRow().IsMatch(Text);

        public bool IsTotal => !IsApart && TotalRow().IsMatch(Text);
    }

    /// <summary>true si el encabezado pone el precio antes que la cantidad. null si no es el encabezado.</summary>
    private static bool? HeaderOrder(string row) => QuantityHeader().Match(row) is { Success: true } quantity && PriceHeader().Match(row) is { Success: true } price ? price.Index < quantity.Index : null;

    // ------------------------------------------------------------------ números

    /// <param name="At">Su lugar en el renglón.</param>
    /// <param name="Doubts">Cuánto hubo que adivinar para que fuera un número.</param>
    private readonly record struct Number(int At, double Value, int Decimals, int Doubts);

    /// <summary>La bomba redondea los galones y la factura el total: hasta ahí pueden no coincidir.</summary>
    private static double Rounding(Number gallons, Number price) => Math.Pow(10, -gallons.Decimals) / 2 * price.Value + 0.005 * gallons.Value + 0.01;

    private static List<Number> Numbers(string row)
    {
        var found = new List<Number>();
        foreach (Match match in Decimal().Matches(row))
        {
            var (whole, point, fraction) = (match.Groups["whole"].Value.Replace(",", string.Empty).Replace(" ", string.Empty), match.Groups["point"].Value, match.Groups["fraction"].Value);
            int letters = (whole + fraction).Count(c => !char.IsAsciiDigit(c));
            bool isGuess = point is not ("." or ",");
            if ((letters > 1 && letters * 2 > whole.Length + fraction.Length) || (isGuess && match.Index > 0 && row[match.Index - 1] == ':'))
            {
                continue;  // es una palabra, o el final de una hora
            }
            void Add(string digits, int extra) => found.Add(new Number(
                match.Index, double.Parse($"{Digits(digits)}.{Digits(fraction)}", CultureInfo.InvariantCulture), fraction.Length, letters + (isGuess ? 1 : 0) + extra));
            Add(whole, 0);
            if (whole.Length > 1 && whole[0] is '9' or '0' or 'O')
            {
                Add(whole[1..], 1);  // la Q de quetzales, leída como un 9 o un 0
            }
        }
        return found;
    }

    private static string Digits(string text) => string.Concat(text.Select(c => c switch { 'O' or 'o' => '0', 'I' or 'l' => '1', 'S' => '5', 'B' => '8', _ => c }));

    // ------------------------------------------------------------------ fecha

    /// <summary>La fecha válida que más se repite; si empatan, la más nueva. La cuenta no la protege: una que no existe o que no ha llegado no sirve.</summary>
    private static (DateOnly?, TimeOnly?, bool) When(IReadOnlyList<string> rows, DateOnly today)
    {
        var dates = rows.Where(row => !OldDateRow().IsMatch(row)).SelectMany(row => Moment().Matches(row)).Select(m => (
                Date: DateOnly.TryParseExact($"{m.Groups["day"].Value}/{m.Groups["month"].Value}/{m.Groups["year"].Value}", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : (DateOnly?)null,
                Time: Hour(m)))
            .Where(d => d.Date <= today).GroupBy(d => d.Date).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).ToList();
        return dates.Count == 0 ? (null, null, false) : (dates[0].Key, dates[0].Select(d => d.Time).FirstOrDefault(t => t is not null), dates.Count > 1);
    }

    private static TimeOnly? Hour(Match moment)
    {
        if (!moment.Groups["hour"].Success)
        {
            return null;
        }
        var (hour, minute, half) = (int.Parse(moment.Groups["hour"].Value, CultureInfo.InvariantCulture), int.Parse(moment.Groups["minute"].Value, CultureInfo.InvariantCulture), moment.Groups["half"].Value);
        if (half.Length > 0)
        {
            if (hour is < 1 or > 12)
            {
                return null;
            }
            hour = hour % 12 + (half[0] is 'p' or 'P' ? 12 : 0);
        }
        return hour < 24 && minute < 60 ? new TimeOnly(hour, minute) : null;
    }

    // ------------------------------------------------------------------ lo que se busca. El lector cambia letras: O por 0, L por I o 1.

    /// <summary>"1,250.00", o "14.305". En los cortos acepta letras que se confunden con cifras y un espacio donde iba el punto.</summary>
    [GeneratedRegex(@"(?<![\w/.,-])((GTQ|Q)\.?\s?)?((?<whole>\d{1,3},\s?\d{3})(?<point>\.)(?<fraction>\d{2})|(?<whole>[\dOoIlSB]{1,4})(?<point>\s?[.,]\s?|\s)(?<fraction>[\dOoIlSB]{2,3}))(?!(?!GA?L)\w|[/:-]|[.,]\d)")]
    private static partial Regex Decimal();

    [GeneratedRegex(@"t[o0]ta[l1i]", RegexOptions.IgnoreCase)]
    private static partial Regex TotalRow();

    [GeneratedRegex(@"\biva\b|\b[i1l]dp\b|[i1l]mpuest|rec[i1l]b[i1l]d|sub\W?t[o0]ta|ga[l1i][o0]nes|exen|descuent|rebaja|camb[i1l][o0]|vue[l1i]t[o0]|ah[o0]rr[o0]", RegexOptions.IgnoreCase)]
    private static partial Regex ApartRow();

    [GeneratedRegex(@"di[e3é]s[e3][l1i]|u[l1i]sd|regu[l1i]ar|s[uú]per|gas[o0][l1i]ina|v-?p[o0]wer", RegexOptions.IgnoreCase)]
    private static partial Regex FuelRow();

    [GeneratedRegex(@"ad[i1l]t[i1l]v|ace[i1l]te|[l1i]ubr[i1l]c|[l1i][i1l]mp[i1l]a|f[i1l][l1i]tr[o0]|\d\dw\W?\d\d", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraRow();

    [GeneratedRegex(@"\bcant", RegexOptions.IgnoreCase)]
    private static partial Regex QuantityHeader();

    [GeneratedRegex(@"\bprec[i1l]", RegexOptions.IgnoreCase)]
    private static partial Regex PriceHeader();

    /// <summary>Fechas que no son de la compra.</summary>
    [GeneratedRegex(@"res[o0][l1i]uc|aut[o0]r[i1l]z|venc|decret|v[aá][l1i][i1l]d", RegexOptions.IgnoreCase)]
    private static partial Regex OldDateRow();

    [GeneratedRegex(@"^\W*(t[o0]ta[l1i]|fecha|n[i1l]t|[i1l]mpuest|cant|efect[i1l]v[o0]|referenc)[^\d]*(\d|prec)", RegexOptions.IgnoreCase)]
    private static partial Regex InOrder();

    [GeneratedRegex(@"(?<!\d)(?<day>\d{2})\s?[/-]\s?(?<month>\d{2})\s?[/-]\s?(?<year>20\d{2})(?!\d(?!\d\s?:))(\W*(hora\W*)?(?<hour>\d{1,2})\s?[:.]\s?(?<minute>\d{2})(\s?[:.]\s?\d{2})?(\s*(?<half>[ap])\W?\s?m\b)?)?", RegexOptions.IgnoreCase)]
    private static partial Regex Moment();
}
