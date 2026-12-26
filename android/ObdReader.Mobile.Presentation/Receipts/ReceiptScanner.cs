using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.Receipts;

/// <summary>De la foto a los datos de la factura.</summary>
public static class ReceiptScanner
{
    /// <summary>Si el papel ocupa menos de esta parte de la foto, vale la pena leerlo otra vez de cerca.</summary>
    private const double SmallShare = 0.7;

    /// <returns>null si en la foto no hay texto.</returns>
    public static async Task<Receipt?> ScanAsync(IReceiptReader reader, string photo, DateOnly today, double? usualPrice, CancellationToken cancel)
    {
        var whole = await reader.ReadAsync(photo, area: null, cancel);
        var receipt = Best(whole, today, usualPrice);
        if (receipt.Gallons is null && whole.TextArea() is { Share: < SmallShare } paper)
        {
            // La foto entera se encoge para buscar el texto, y con el papel lejos las letras quedan muy chicas.
            receipt = Best(await reader.ReadAsync(photo, paper, cancel), today, usualPrice).Or(receipt);
        }
        return whole.Pieces.Count == 0 ? null : receipt;
    }

    /// <summary>El papel puede estar de lado o de cabeza. El texto se lee igual, pero los renglones se arman distinto.</summary>
    private static Receipt Best(PhotoText text, DateOnly today, double? usualPrice)
    {
        var readings = Enumerable.Range(0, 4).Select(turns => text.Rows(turns)).Select(rows => (Receipt: Receipt.Read(rows, today, usualPrice), Order: Receipt.Order(rows)));
        return readings.OrderByDescending(r => r.Order).ThenByDescending(r => r.Receipt.Gallons is not null).First().Receipt;
    }
}
