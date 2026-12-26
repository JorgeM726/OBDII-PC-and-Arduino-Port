using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Android.Bluetooth;
using Android.Content;
using Android.Runtime;
using AndroidX.Core.Content;
using ObdReader.Core.Transports;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Transports;

namespace ObdReader.Mobile.Services;

/// <summary>Bluetooth clásico de Android: permisos, dispositivos emparejados, búsqueda y transporte (docs/ANDROID.md §4.1 y §5).</summary>
public sealed class AndroidBluetooth : IBluetoothDiscovery, IBluetoothPermission
{
    // La búsqueda de Android dura unos 12 s, más la consulta de nombres. Esto es solo por si no avisa que terminó.
    private static readonly TimeSpan ScanLimit = TimeSpan.FromSeconds(30);

    private static Context Context => global::Android.App.Application.Context;

    // ------------------------------------------------------------------ permisos

    // Permissions.Bluetooth de MAUI no sirve aquí: con targetSdk 36 no pide nada en Android 11 o anterior.
    private sealed class NearbyDevices : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions => OperatingSystem.IsAndroidVersionAtLeast(31)
            ? [(global::Android.Manifest.Permission.BluetoothConnect, true), (global::Android.Manifest.Permission.BluetoothScan, true)]
            : [];
    }

    /// <summary>Hasta Android 11, buscar dispositivos exige el permiso de ubicación.</summary>
    private sealed class LegacyScan : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions => OperatingSystem.IsAndroidVersionAtLeast(31)
            ? []
            : [(global::Android.Manifest.Permission.AccessFineLocation, true)];
    }

    public bool IsGranted => !OperatingSystem.IsAndroidVersionAtLeast(31) ||
        (IsAllowed(global::Android.Manifest.Permission.BluetoothConnect) && IsAllowed(global::Android.Manifest.Permission.BluetoothScan));

    public async Task<bool> RequestAsync() => await Permissions.RequestAsync<NearbyDevices>() == PermissionStatus.Granted;

    public void OpenAppSettings() => AppInfo.Current.ShowSettingsUI();

    private static bool IsAllowed(string permission) =>
        ContextCompat.CheckSelfPermission(Context, permission) == global::Android.Content.PM.Permission.Granted;

    // ------------------------------------------------------------------ dispositivos

    /// <summary>El Bluetooth del teléfono, encendido. Si no, falla con un mensaje para el usuario.</summary>
    private static BluetoothAdapter RequireAdapter()
    {
        var adapter = ((BluetoothManager?)Context.GetSystemService(Context.BluetoothService))?.Adapter
            ?? throw new IOException("Este teléfono no tiene Bluetooth.");
        return adapter.IsEnabled ? adapter : throw new IOException("Bluetooth está apagado. Enciéndelo y vuelve a intentar.");
    }

    private static BluetoothDeviceInfo Describe(BluetoothDevice device) =>
        new(device.Address ?? string.Empty, device.Name ?? string.Empty, device.BondState == Bond.Bonded);

    public Task<IReadOnlyList<BluetoothDeviceInfo>> GetPairedAsync() =>
        Task.FromResult<IReadOnlyList<BluetoothDeviceInfo>>([.. (RequireAdapter().BondedDevices ?? []).Select(Describe)]);

    public async IAsyncEnumerable<BluetoothDeviceInfo> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var adapter = RequireAdapter();
        if (await Permissions.RequestAsync<LegacyScan>() != PermissionStatus.Granted)
        {
            throw new IOException(
                "Hasta Android 11, buscar dispositivos exige el permiso de ubicación. Sin él, empareja el adaptador en los " +
                "ajustes del teléfono y usa 'Emparejados'.");
        }

        var found = Channel.CreateUnbounded<BluetoothDeviceInfo>();
        using var receiver = new DiscoveryReceiver(found.Writer);
        using var filter = new IntentFilter(BluetoothDevice.ActionFound);
        filter.AddAction(BluetoothDevice.ActionNameChanged);  // el nombre suele llegar después que el dispositivo
        filter.AddAction(BluetoothAdapter.ActionDiscoveryStarted);
        filter.AddAction(BluetoothAdapter.ActionDiscoveryFinished);
        // Exportado: los avisos los manda el proceso de Bluetooth, no el sistema. Son acciones protegidas; otra app no puede fingirlas.
        ContextCompat.RegisterReceiver(Context, receiver, filter, ContextCompat.ReceiverExported);
        try
        {
            adapter.CancelDiscovery();
            if (!adapter.StartDiscovery())
            {
                throw new IOException("Android no pudo empezar la búsqueda. Hasta Android 11 también hay que tener encendida la ubicación del teléfono.");
            }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(ScanLimit);
            await foreach (var device in found.Reader.ReadAllAsync(limit.Token))
            {
                yield return device;
            }
        }
        finally
        {
            Context.UnregisterReceiver(receiver);
            adapter.CancelDiscovery();
        }
    }

    private sealed class DiscoveryReceiver(ChannelWriter<BluetoothDeviceInfo> found) : BroadcastReceiver
    {
        private bool _started;

        public override void OnReceive(Context? context, Intent? intent)
        {
            switch (intent?.Action)
            {
                case BluetoothAdapter.ActionDiscoveryStarted:
                    _started = true;
                    break;
                case BluetoothAdapter.ActionDiscoveryFinished when _started:  // el de una búsqueda anterior puede llegar tarde
                    found.TryComplete();
                    break;
                case BluetoothDevice.ActionFound or BluetoothDevice.ActionNameChanged:
                    var device = IntentCompat.GetParcelableExtra(intent, BluetoothDevice.ExtraDevice, Java.Lang.Class.FromType(typeof(BluetoothDevice)))
                        ?.JavaCast<BluetoothDevice>();
                    if (device is not null)
                    {
                        found.TryWrite(Describe(device));
                    }
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ transporte

    public static IObdTransport CreateTransport(ConnectionTarget target) => AndroidSppSocket.CreateTransport(
        RequireAdapter(),
        target.Device ?? throw new InvalidOperationException("Falta elegir el adaptador Bluetooth."),
        target.Method);
}

/// <summary>Las conexiones que ofrece la app: Bluetooth clásico y los simuladores. BLE y WiFi están en pausa (docs/ANDROID.md §10).</summary>
public sealed class AndroidTransportFactory(SimulatorTransportFactory simulators) : ITransportFactory
{
    public IReadOnlyList<ConnectionKind> AvailableKinds { get; } = [ConnectionKind.BluetoothClassic, .. simulators.AvailableKinds];

    public IObdTransport Create(ConnectionTarget target) =>
        target.Kind == ConnectionKind.BluetoothClassic ? AndroidBluetooth.CreateTransport(target) : simulators.Create(target);
}
