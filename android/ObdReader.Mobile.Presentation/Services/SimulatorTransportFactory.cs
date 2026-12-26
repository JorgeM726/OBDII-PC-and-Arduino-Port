using ObdReader.Core.Simulation;
using ObdReader.Core.Transports;

namespace ObdReader.Mobile.Presentation.Services;

/// <summary>Los simuladores (docs/ANDROID.md §4.4). No dependen de la plataforma, por eso viven aquí.</summary>
public sealed class SimulatorTransportFactory : ITransportFactory
{
    private readonly TimeSpan _responseDelay;

    /// <param name="responseDelay">Demora de cada respuesta: la app usa la de un clon Bluetooth típico; las pruebas, cero.</param>
    public SimulatorTransportFactory(TimeSpan responseDelay)
    {
        _responseDelay = responseDelay;
    }

    public IReadOnlyList<ConnectionKind> AvailableKinds { get; } = [ConnectionKind.Simulator, ConnectionKind.SimulatorTruck, ConnectionKind.SimulatorHardKLine];

    public IObdTransport Create(ConnectionTarget target) => target.Kind switch
    {
        ConnectionKind.Simulator => new SimulatorTransport { ResponseDelay = _responseDelay },
        ConnectionKind.SimulatorTruck => new SimulatorTransport(Elm327Simulator.DieselTruck()) { ResponseDelay = _responseDelay },
        ConnectionKind.SimulatorHardKLine => new SimulatorTransport(new Elm327Simulator { CarProtocol = 5, RequiredHeader = "8110F1" })
        {
            ResponseDelay = _responseDelay,
        },
        _ => throw new NotSupportedException($"Esta versión todavía no puede conectar por {target.Kind}."),
    };
}
