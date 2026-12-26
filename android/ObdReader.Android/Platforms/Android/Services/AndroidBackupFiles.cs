using Android.Content;
using Android.Provider;
using ObdReader.Mobile.Presentation.Services;
using Environment = Android.OS.Environment;

namespace ObdReader.Mobile.Services;

/// <summary>El respaldo va a Descargas: sobrevive a desinstalar la app, y desde Android 10 no pide permiso.</summary>
public sealed class AndroidBackupFiles : IBackupFiles
{
    private const string Zip = "application/zip";

    public async Task<string> SaveAsync(string name, Action<Stream> write)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            string path = Path.Combine(FileSystem.Current.CacheDirectory, name);
            using (var file = File.Create(path))
            {
                write(file);
            }
            await Share.Default.RequestAsync(new ShareFileRequest("Respaldo del lector OBD2", new ShareFile(path, Zip)));
            return "la app que elegiste";
        }
        var resolver = Android.App.Application.Context.ContentResolver!;
        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, name);
        values.Put(MediaStore.IMediaColumns.MimeType, Zip);
        values.Put(MediaStore.IMediaColumns.RelativePath, Environment.DirectoryDownloads);
        values.Put(MediaStore.IMediaColumns.IsPending, 1);  // nadie lo ve hasta que esté completo
        var uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values) ?? throw new IOException("Android no dejó crear el archivo en Descargas.");
        try
        {
            using (var stream = resolver.OpenOutputStream(uri) ?? throw new IOException("Android no dejó escribir en Descargas."))
            {
                write(stream);
            }
            values.Clear();
            values.Put(MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, values, null, null);
            return "Descargas";
        }
        catch
        {
            resolver.Delete(uri, null, null);
            throw;
        }
    }

    public async Task<Stream?> PickAsync()
    {
        var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> { [DevicePlatform.Android] = [Zip, "application/octet-stream"] });
        var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Elige el respaldo", FileTypes = types });
        return file is null ? null : await file.OpenReadAsync();
    }

    public void Restart()
    {
        var context = Android.App.Application.Context;
        var open = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)!;
        context.StartActivity(Intent.MakeRestartActivityTask(open.Component));
        // El proceso debe terminar: los datos se cambian al arrancar, antes de abrirlos.
        Java.Lang.Runtime.GetRuntime()!.Exit(0);
    }
}
