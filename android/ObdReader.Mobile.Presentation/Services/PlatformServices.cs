using ObdReader.Mobile.Presentation.Receipts;
using ObdReader.Mobile.Presentation.Report;

namespace ObdReader.Mobile.Presentation.Services;

/// <summary>Ejecuta acciones en el hilo de la interfaz. El tráfico del adaptador llega desde otros hilos.</summary>
public interface IUiDispatcher
{
    /// <summary>Encola la acción y vuelve enseguida. Las acciones se ejecutan en el orden en que se encolaron.</summary>
    void Post(Action action);
}

public interface IDialogService
{
    /// <summary>Pregunta de sí o no. Cerrar el diálogo sin elegir cuenta como "no".</summary>
    Task<bool> ConfirmAsync(string title, string message, string accept, string cancel);

    /// <summary>Pide un número. null si se cerró sin escribir uno.</summary>
    /// <param name="odometer">Es un kilometraje: la coma separa miles.</param>
    Task<double?> AskNumberAsync(string title, string message, string accept, string cancel, string placeholder, bool odometer = false);
}

public interface IClipboardService
{
    Task SetTextAsync(string text);
}

/// <summary>Ajustes guardados en el teléfono. Sobreviven a cerrar la app.</summary>
public interface ISettingsStore
{
    string? Get(string key);

    /// <summary>null lo borra.</summary>
    void Set(string key, string? value);
}

public interface IShareService
{
    /// <summary>Abre la hoja de compartir de Android con un archivo de texto.</summary>
    Task ShareTextFileAsync(string title, string fileName, string content);
}

/// <summary>Archivos que el usuario guarda y elige, fuera de la app.</summary>
public interface IBackupFiles
{
    /// <summary>Crea un archivo donde el usuario lo encuentre aunque desinstale la app.</summary>
    /// <param name="write">Se llama en el mismo hilo: usa las bases abiertas, que no se comparten entre hilos.</param>
    /// <returns>Dónde quedó, por ejemplo "Descargas".</returns>
    Task<string> SaveAsync(string name, Action<Stream> write);

    /// <summary>Deja elegir un archivo. null si no eligió.</summary>
    Task<Stream?> PickAsync();

    /// <summary>Cierra la app y la vuelve a abrir desde cero.</summary>
    void Restart();
}

/// <summary>La foto de una factura. Se lee en el teléfono: no se guarda ni se envía.</summary>
public interface IReceiptReader
{
    /// <summary>Abre la cámara, o la galería.</summary>
    /// <returns>Dónde quedó la copia de trabajo. null si no tomó ni eligió ninguna.</returns>
    Task<string?> GetPhotoAsync(bool camera);

    /// <summary>Lee el texto. Tarda unos segundos.</summary>
    /// <param name="area">Solo esa parte, de cerca. null = toda la foto.</param>
    Task<PhotoText> ReadAsync(string photo, PhotoArea? area, CancellationToken cancel);

    /// <summary>Borra la copia de trabajo.</summary>
    void Discard(string photo);
}

/// <summary>Versión de la app y del teléfono, para el encabezado del registro compartido.</summary>
public sealed record AppDetails(string AppVersion, string System);

/// <summary>Una posición del GPS.</summary>
/// <param name="Speed">km/h, si la dio.</param>
/// <param name="Accuracy">Metros de margen.</param>
public sealed record GeoFix(double Latitude, double Longitude, double? Speed, double Accuracy);

/// <summary>La ubicación del teléfono. Solo se usa si el usuario enciende "Guardar la ruta".</summary>
public interface ILocationSource
{
    /// <summary>Hay permiso.</summary>
    bool IsAllowed { get; }

    /// <summary>Pide el permiso. false si lo negó.</summary>
    Task<bool> RequestAsync();

    /// <summary>Empieza o deja de seguir la posición. Sin permiso no hace nada.</summary>
    void SetRunning(bool running);

    /// <summary>Llega en el hilo de la interfaz, como mucho una por segundo.</summary>
    event Action<GeoFix>? Moved;
}

/// <summary>El informe como PDF.</summary>
public interface IReportFile
{
    /// <summary>Lo crea y abre la hoja de compartir de Android.</summary>
    Task ShareAsync(DiagnosticReport report);
}

/// <summary>Lo que dice el aviso de mantenimiento.</summary>
/// <param name="Text">En una línea, también para el radio.</param>
/// <param name="Lines">Todo lo que toca, una cosa por renglón.</param>
public sealed record UpkeepNotice(string Title, string Text, IReadOnlyList<string> Lines);

/// <summary>El aviso de mantenimiento, en el teléfono y en Android Auto. Hay uno solo, que se va actualizando.</summary>
public interface IUpkeepNotifier
{
    /// <summary>Android deja mostrarlo.</summary>
    bool IsAllowed { get; }

    /// <summary>Pide el permiso; si Android ya no lo pregunta, abre los ajustes de avisos de la app.</summary>
    Task RequestAsync();

    /// <param name="alert">true = suena y se asoma. false = solo cambia el texto del que ya esté a la vista.</param>
    void Show(UpkeepNotice notice, bool alert);

    void Clear();
}

public interface IBackgroundReading
{
    /// <summary>
    /// Mientras se lee, Android no debe dormir la app aunque el teléfono esté bloqueado o haya otra al frente. Si no se puede (falta un
    /// permiso), la lectura sigue igual con la app a la vista.
    /// </summary>
    void SetRunning(bool running);
}

public interface IScreenService
{
    /// <summary>true = la pantalla no se apaga sola (mientras se leen datos en vivo).</summary>
    void KeepScreenOn(bool on);
}
