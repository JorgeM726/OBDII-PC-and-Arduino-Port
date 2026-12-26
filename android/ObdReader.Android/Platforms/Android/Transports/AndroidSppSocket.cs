using Android.Bluetooth;
using Android.Runtime;
using Java.Util;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Transports;

namespace ObdReader.Mobile.Transports;

/// <summary>
/// El enlace RFCOMM de Android detrás de <see cref="ISppSocket"/>. Aquí solo está lo que depende de la plataforma:
/// reintentos, tiempos, lectura y desconexión los resuelve <see cref="SppTransport"/>.
/// </summary>
public sealed class AndroidSppSocket : ISppSocket
{
    private static readonly UUID SerialPort = UUID.FromString("00001101-0000-1000-8000-00805F9B34FB")!;

    // Los tiempos son por método. Sin emparejar, Connect espera a que el usuario escriba el PIN.
    private static readonly TimeSpan PairedTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PairingTimeout = TimeSpan.FromSeconds(45);

    private readonly BluetoothAdapter _adapter;
    private readonly BluetoothSocket _socket;
    private Stream? _input;
    private Stream? _output;

    private AndroidSppSocket(BluetoothAdapter adapter, BluetoothSocket? socket)
    {
        _adapter = adapter;
        _socket = socket ?? throw new IOException("Android no pudo crear el enlace Bluetooth.");
    }

    public Stream Input => _input ??= _socket.InputStream ?? throw new IOException("El enlace Bluetooth no tiene canal de lectura.");

    public Stream Output => _output ??= _socket.OutputStream ?? throw new IOException("El enlace Bluetooth no tiene canal de escritura.");

    public static SppTransport CreateTransport(BluetoothAdapter adapter, BluetoothDeviceInfo device, BluetoothMethod method)
    {
        var remote = adapter.GetRemoteDevice(device.Address) ?? throw new IOException($"Android no reconoce el dispositivo {device.Name}.");
        // Los clones no anuncian bien el servicio SPP: el canal 1 directo es lo que suele funcionar con ellos.
        SppMethod service = new("servicio SPP", () => new AndroidSppSocket(adapter, remote.CreateRfcommSocketToServiceRecord(SerialPort)));
        SppMethod insecureService = new("servicio SPP inseguro", () => new AndroidSppSocket(adapter, remote.CreateInsecureRfcommSocketToServiceRecord(SerialPort)));
        SppMethod channel1 = new("canal 1", () => new AndroidSppSocket(adapter, OpenChannel1(remote, "createRfcommSocket")));
        SppMethod insecureChannel1 = new("canal 1 inseguro", () => new AndroidSppSocket(adapter, OpenChannel1(remote, "createInsecureRfcommSocket")));
        IReadOnlyList<SppMethod> methods = method switch
        {
            BluetoothMethod.SecureService => [service],
            BluetoothMethod.InsecureService => [insecureService],
            BluetoothMethod.SecureChannel1 => [channel1],
            BluetoothMethod.InsecureChannel1 => [insecureChannel1],
            _ => [service, channel1, insecureChannel1],
        };
        bool paired = remote.BondState == Bond.Bonded;
        return new SppTransport(device.Name, methods, paired ? PairedTimeout : PairingTimeout);
    }

    public void Connect()
    {
        // Una búsqueda en curso rompe la conexión.
        _adapter.CancelDiscovery();
        _socket.Connect();
    }

    public void Close() => _socket.Close();

    /// <summary>
    /// Métodos ocultos de Android que abren un canal sin consultar los servicios del adaptador. Están permitidos por
    /// reflexión, sin garantía: si un teléfono no los tiene, <see cref="SppTransport"/> pasa al siguiente método.
    /// </summary>
    private static BluetoothSocket? OpenChannel1(BluetoothDevice device, string methodName)
    {
        try
        {
            var method = device.Class.GetMethod(methodName, Java.Lang.Integer.Type!);
            return method.Invoke(device, Java.Lang.Integer.ValueOf(1)).JavaCast<BluetoothSocket>();
        }
        catch (Java.Lang.Reflect.InvocationTargetException ex)
        {
            throw new IOException(ex.TargetException?.Message ?? ex.Message, ex);
        }
        catch (Java.Lang.NoSuchMethodException ex)
        {
            throw new IOException("este teléfono no permite conectar por canal 1", ex);
        }
    }
}
