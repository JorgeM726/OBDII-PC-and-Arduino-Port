using ObdReader.Core.Transports;

namespace ObdReader.Mobile.Presentation.Services;

/// <summary>Formas de conectarse que puede ofrecer la app (docs/ANDROID.md §4).</summary>
public enum ConnectionKind
{
    BluetoothClassic,
    BluetoothLe,
    Wifi,
    Simulator,

    /// <summary>Vehículo K-line que solo contesta con cabecera física: sirve para probar la búsqueda profunda.</summary>
    SimulatorHardKLine,

    /// <summary>Una D-Max manejando: para ver el consumo, la marcha y el viaje sin subirse a la camioneta.</summary>
    SimulatorTruck,
}

/// <summary>Cómo se abre el enlace Bluetooth clásico. Los números son los de docs/ANDROID.md §4.1.</summary>
public enum BluetoothMethod
{
    /// <summary>Prueba 1, 3 y 4, en ese orden.</summary>
    Automatic = 0,
    SecureService = 1,
    InsecureService = 2,
    SecureChannel1 = 3,
    InsecureChannel1 = 4,
}

/// <summary>Con qué conectarse. <paramref name="Device"/> solo hace falta en Bluetooth.</summary>
public sealed record ConnectionTarget(ConnectionKind Kind, BluetoothDeviceInfo? Device = null, BluetoothMethod Method = BluetoothMethod.Automatic)
{
    /// <summary>
    /// true si al otro lado hay un vehículo de verdad. Entonces la conexión es de solo lectura (spec §2b). Todo lo que
    /// no sea un simulador cuenta como real, también las formas de conexión que se agreguen después.
    /// </summary>
    public bool IsRealVehicle => Kind is not (ConnectionKind.Simulator or ConnectionKind.SimulatorHardKLine or ConnectionKind.SimulatorTruck);
}

/// <summary>Crea el transporte de la conexión elegida. La implementación depende de la plataforma.</summary>
public interface ITransportFactory
{
    /// <summary>Conexiones que esta versión de la app sabe abrir, en el orden en que se muestran.</summary>
    IReadOnlyList<ConnectionKind> AvailableKinds { get; }

    IObdTransport Create(ConnectionTarget target);
}
