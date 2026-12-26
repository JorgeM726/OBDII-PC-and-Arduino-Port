namespace ObdReader.Mobile.Presentation.Services;

/// <summary>Un dispositivo Bluetooth clásico, emparejado o encontrado al buscar.</summary>
public sealed record BluetoothDeviceInfo(string Address, string Name, bool IsPaired)
{
    // Nombres habituales de los adaptadores (docs/ANDROID.md §4.1). Los mismos que usa la app de PC.
    private static readonly string[] ObdNameHints = ["OBD", "ELM", "VLINK", "V-LINK", "VEEPEAK", "VIECAR", "KIWI", "VGATE", "ICAR"];

    public bool LooksLikeObd => ObdNameHints.Any(h => Name.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Texto de la lista. Es también lo que leen los lectores de pantalla.</summary>
    public string Display =>
        $"{(string.IsNullOrWhiteSpace(Name) ? $"(sin nombre) {Address}" : Name)}{(LooksLikeObd ? "  ·  OBD" : "")}{(IsPaired ? "" : "  ·  sin emparejar")}";

    public override string ToString() => Display;
}

/// <summary>Dispositivos Bluetooth clásico. Falla con un mensaje claro si no hay Bluetooth o está apagado.</summary>
public interface IBluetoothDiscovery
{
    Task<IReadOnlyList<BluetoothDeviceInfo>> GetPairedAsync();

    /// <summary>Busca dispositivos cercanos. Termina solo al cabo de unos segundos, o antes si se cancela.</summary>
    IAsyncEnumerable<BluetoothDeviceInfo> ScanAsync(CancellationToken ct);
}

/// <summary>Permisos de Bluetooth en tiempo de ejecución. Se piden solo cuando hacen falta.</summary>
public interface IBluetoothPermission
{
    bool IsGranted { get; }

    /// <summary>Muestra la petición de Android si hace falta. false si el usuario la niega.</summary>
    Task<bool> RequestAsync();

    void OpenAppSettings();
}
