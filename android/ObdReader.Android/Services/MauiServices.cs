using System.Globalization;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Services;

public sealed class MauiUiDispatcher : IUiDispatcher
{
    // Dispatcher.Dispatch siempre encola. MainThread.BeginInvokeOnMainThread ejecuta en el acto si ya está en el hilo
    // principal y podría adelantarse a lo encolado.
    public void Post(Action action) => Application.Current!.Dispatcher.Dispatch(action);
}

public sealed class MauiDialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        WhileOpenAsync(page => page.DisplayAlertAsync(title, message, accept, cancel), ifClosed: false);

    public async Task<double?> AskNumberAsync(string title, string message, string accept, string cancel, string placeholder, bool odometer = false)
    {
        string? text = await WhileOpenAsync<string?>(
            page => page.DisplayPromptAsync(title, message, accept, cancel, placeholder, maxLength: 9, Keyboard.Numeric), ifClosed: null);
        return TypedNumber.Parse(text, odometer);
    }

    /// <summary>Si Android recrea la ventana (p. ej. al cambiar el tamaño de letra), el diálogo desaparece sin responder nunca.</summary>
    private static async Task<T> WhileOpenAsync<T>(Func<Page, Task<T>> show, T ifClosed)
    {
        var page = Shell.Current.CurrentPage;
        var window = page.Window;
        var closed = new TaskCompletionSource<T>();
        void OnDestroying(object? sender, EventArgs e) => closed.TrySetResult(ifClosed);
        window.Destroying += OnDestroying;
        try
        {
            return await await Task.WhenAny(show(page), closed.Task);
        }
        finally
        {
            window.Destroying -= OnDestroying;
        }
    }
}

public sealed class MauiClipboardService : IClipboardService
{
    public Task SetTextAsync(string text) => Clipboard.Default.SetTextAsync(text);
}

public sealed class MauiSettingsStore : ISettingsStore
{
    public string? Get(string key) => Preferences.Default.Get<string?>(key, null);

    public void Set(string key, string? value)
    {
        if (value is null)
        {
            Preferences.Default.Remove(key);
        }
        else
        {
            Preferences.Default.Set(key, value);
        }
    }
}

public sealed class MauiShareService : IShareService
{
    private static readonly string Folder = Path.Combine(FileSystem.Current.CacheDirectory, "compartir");

    public async Task ShareTextFileAsync(string title, string fileName, string content)
    {
        // Solo se conserva el último: la app que lo recibe puede leerlo después de que se cierre la hoja de compartir.
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, fileName);
        await File.WriteAllTextAsync(path, content);
        await Share.Default.RequestAsync(new ShareFileRequest(title, new ShareFile(path, "text/plain")));
    }
}

public sealed class MauiScreenService : IScreenService
{
    private bool _keepOn;

    public void KeepScreenOn(bool on)
    {
        _keepOn = on;
        Reapply();
    }

    /// <summary>Android guarda el ajuste en la ventana: si la recrea durante la lectura en vivo, hay que volver a pedirlo.</summary>
    public void Reapply()
    {
        if (Platform.CurrentActivity is not null)  // desde Android Auto puede no haber ninguna pantalla abierta en el teléfono
        {
            DeviceDisplay.Current.KeepScreenOn = _keepOn;
        }
    }
}
