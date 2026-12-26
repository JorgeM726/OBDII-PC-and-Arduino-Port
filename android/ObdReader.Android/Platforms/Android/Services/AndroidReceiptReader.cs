using System.Diagnostics;
using Android.Graphics;
using ObdReader.Mobile.Presentation;
using ObdReader.Mobile.Presentation.Receipts;
using ObdReader.Mobile.Presentation.Services;
using RapidOcrNet;
using SkiaSharp;
using FileProvider = AndroidX.Core.Content.FileProvider;
using Path = System.IO.Path;

namespace ObdReader.Mobile.Services;

/// <summary>
/// Lee la factura en el teléfono, con los modelos de PaddleOCR que van dentro de la app. No usa internet ni pide permisos: la foto la toma la app de
/// cámara, y la galería entrega solo la que se elige.
/// </summary>
public sealed class AndroidReceiptReader : IReceiptReader, IDisposable
{
    private const string Detector = "ch_PP-OCRv5_mobile_det.onnx", Direction = "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx",
        Recognizer = "latin_PP-OCRv5_rec_mobile_infer.onnx", Letters = "ppocrv5_latin_dict.txt";

    /// <summary>A este tamaño se busca el texto. Con 1024 no veía las letras de una factura tomada de lejos; con más, tarda el doble y no lee mejor.</summary>
    private const int Side = 1600;

    /// <summary>Ampliar más una foto borrosa no la aclara.</summary>
    private const float MaxZoom = 2.5f;

    private const int Threads = 4;

    private static readonly string Folder = Path.Combine(FileSystem.Current.CacheDirectory, "factura");

    private readonly TrafficLog _log;
    private readonly SemaphoreSlim _one = new(1, 1);
    private RapidOcr? _reader;  // ocupa mucha memoria: vive mientras se lee una foto

    public AndroidReceiptReader(TrafficLog log)
    {
        _log = log;
        Clear();  // la que quedó si Android cerró la app a medias
    }

    public async Task<string?> GetPhotoAsync(bool camera)
    {
        var activity = Platform.CurrentActivity as MainActivity ?? throw new InvalidOperationException("la app no está a la vista.");
        Clear();
        Directory.CreateDirectory(Folder);
        string photo = Path.Combine(Folder, "foto.jpg");
        try
        {
            if (camera)
            {
                await activity.TakePhotoAsync(FileProvider.GetUriForFile(activity, activity.PackageName + ".fileProvider", new Java.IO.File(photo))!);
            }
            else if (await activity.PickPhotoAsync() is { } picked)
            {
                using var source = activity.ContentResolver!.OpenInputStream(picked) ?? throw new InvalidOperationException("la galería no la entregó.");
                using var copy = File.Create(photo);
                await source.CopyToAsync(copy);
            }
        }
        catch (Android.Content.ActivityNotFoundException)
        {
            throw new InvalidOperationException("este teléfono no tiene una app de cámara.");
        }
        return new FileInfo(photo) is { Exists: true, Length: > 0 } ? photo : null;
    }

    private static void Clear()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }

    public async Task<PhotoText> ReadAsync(string photo, PhotoArea? area, CancellationToken cancel)
    {
        await _one.WaitAsync(cancel);
        try
        {
            string models = await CopyModelsAsync();
            return await Task.Run(() => Read(photo, area, models, cancel), cancel);
        }
        finally
        {
            _one.Release();
        }
    }

    public void Discard(string photo)
    {
        File.Delete(photo);
        // Si se canceló, la lectura todavía puede estar terminando.
        _ = Task.Run(async () =>
        {
            await _one.WaitAsync();
            (_reader, var used) = (null, _reader);
            used?.Dispose();
            _one.Release();
        });
    }

    public void Dispose() => _reader?.Dispose();

    private PhotoText Read(string photo, PhotoArea? area, string models, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        if (_reader is null)
        {
            _reader = new RapidOcr();
            _reader.InitModels(Path.Combine(models, Detector), Path.Combine(models, Direction), Path.Combine(models, Recognizer), Path.Combine(models, Letters), Threads);
        }
        long ready = clock.ElapsedMilliseconds;
        using var bitmap = Open(photo, area);
        using var image = new SKBitmap();
        var pixels = bitmap.LockPixels();
        try
        {
            image.InstallPixels(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul), pixels, bitmap.RowBytes);
            var found = _reader.Detect(image, RapidOcrOptions.Default with { ImgResize = Side }, cancel);
            _log.Append("INFO", $"Factura{(area is null ? string.Empty : " de cerca")}: {found.TextBlocks.Length} trozos de texto en {clock.ElapsedMilliseconds} ms ({ready} para preparar el lector), foto de {bitmap.Width} × {bitmap.Height}.");
            return new PhotoText([.. found.TextBlocks.Select(b => new TextPiece(b.Text ?? string.Empty, [.. b.BoxPoints.Select(p => new PhotoPoint(p.X, p.Y))]))], bitmap.Width, bitmap.Height);
        }
        finally
        {
            bitmap.UnlockPixels();
        }
    }

    /// <summary>Las cámaras de hoy dan fotos enormes: abrirla completa llenaría la memoria y no ayuda a leer.</summary>
    private static Bitmap Open(string photo, PhotoArea? area)
    {
        var size = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(photo, size);
        int half = 1;
        while (Math.Max(size.OutWidth, size.OutHeight) / (half * 2) >= Side * 3 / 2)
        {
            half *= 2;
        }
        var full = BitmapFactory.DecodeFile(photo, new BitmapFactory.Options { InSampleSize = half, InPreferredConfig = Bitmap.Config.Argb8888 })
            ?? throw new InvalidOperationException("no es una imagen que este teléfono sepa abrir.");
        if (area is null)
        {
            return full;
        }
        using (full)
        {
            int left = (int)(area.Left * full.Width), top = (int)(area.Top * full.Height);
            int width = Math.Max(1, (int)(area.Right * full.Width) - left), height = Math.Max(1, (int)(area.Bottom * full.Height) - top);
            float zoom = Math.Clamp((float)Side / Math.Max(width, height), 1, MaxZoom);
            using var matrix = new Matrix();
            matrix.SetScale(zoom, zoom);
            return Bitmap.CreateBitmap(full, left, top, width, height, matrix, filter: true)!;
        }
    }

    /// <summary>El lector abre los modelos como archivos, y dentro del APK no lo son. Android puede borrar la copia cuando falta espacio.</summary>
    private static async Task<string> CopyModelsAsync()
    {
        string folder = Path.Combine(FileSystem.Current.CacheDirectory, "lector-" + AppInfo.Current.BuildString);
        foreach (string old in Directory.GetDirectories(FileSystem.Current.CacheDirectory, "lector-*").Where(d => d != folder))
        {
            Directory.Delete(old, recursive: true);  // los modelos de otra versión de la app
        }
        Directory.CreateDirectory(folder);
        foreach (string name in new[] { Detector, Direction, Recognizer, Letters })
        {
            string file = Path.Combine(folder, name);
            if (File.Exists(file))
            {
                continue;
            }
            using (var source = await FileSystem.Current.OpenAppPackageFileAsync("lector/" + name))
            using (var copy = File.Create(file + ".tmp"))
            {
                await source.CopyToAsync(copy);
            }
            File.Move(file + ".tmp", file);  // completo o nada
        }
        return folder;
    }
}
