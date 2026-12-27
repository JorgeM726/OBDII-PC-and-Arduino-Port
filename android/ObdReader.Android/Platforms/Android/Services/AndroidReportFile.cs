using Android.Graphics.Pdf;
using Android.Text;
using ObdReader.Mobile.Presentation.Report;
using ObdReader.Mobile.Presentation.Services;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Typeface = Android.Graphics.Typeface;
using TypefaceStyle = Android.Graphics.TypefaceStyle;

namespace ObdReader.Mobile.Services;

/// <summary>Dibuja el informe en un PDF tamaño carta y abre la hoja de compartir. Usa lo que trae Android: ninguna biblioteca más.</summary>
public sealed class AndroidReportFile : IReportFile
{
    private static readonly string Folder = Path.Combine(FileSystem.Current.CacheDirectory, "informe");

    public async Task ShareAsync(DiagnosticReport report)
    {
        // Solo se conserva el último: la app que lo recibe puede leerlo después de que se cierre la hoja de compartir.
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, report.FileName);
        await Task.Run(() =>
        {
            using var file = File.Create(path);
            new Drawing(report).WriteTo(file);
        });
        await Share.Default.RequestAsync(new ShareFileRequest(report.Title, new ShareFile(path, "application/pdf")));
    }

    /// <summary>De arriba hacia abajo, con una página nueva cuando algo ya no cabe. Las medidas van en puntos: 72 por pulgada.</summary>
    private sealed class Drawing(DiagnosticReport report)
    {
        private const int Width = 612, Height = 792, Margin = 48, Inner = Width - 2 * Margin, NameWidth = 230, Gap = 14;
        private const float Bottom = Height - 54;

        private static readonly Color Ink = Color.Rgb(17, 17, 19), Gray = Color.Rgb(85, 85, 92), Line = Color.Rgb(216, 216, 221), Accent = Color.Rgb(255, 122, 26), Fault = Color.Rgb(200, 30, 40);

        private readonly PdfDocument _document = new();
        private readonly TextPaint _title = Text(21, Ink, bold: true), _section = Text(13.5f, Ink, bold: true), _body = Text(10.5f, Ink), _strong = Text(10.5f, Ink, bold: true), _small = Text(9, Gray);
        private readonly Paint _line = new() { StrokeWidth = 0.6f, Color = Line }, _accent = new() { Color = Accent }, _fault = new() { Color = Fault };
        private PdfDocument.Page? _page;
        private Canvas _canvas = null!;
        private int _number;
        private float _y;

        private static TextPaint Text(float size, Color color, bool bold = false)
        {
            // Sin LinearText, Android acomoda las letras a los puntos de una pantalla, y en el papel quedan disparejas.
            var paint = new TextPaint(Android.Graphics.PaintFlags.AntiAlias | Android.Graphics.PaintFlags.LinearText | Android.Graphics.PaintFlags.SubpixelText) { TextSize = size, Color = color };
            paint.SetTypeface(Typeface.Create(Typeface.SansSerif, bold ? TypefaceStyle.Bold : TypefaceStyle.Normal));
            return paint;
        }

        public void WriteTo(Stream output)
        {
            try
            {
                StartPage();
                Write(report.Title, _title);
                Write(report.Date, _small);
                foreach (var section in report.Sections)
                {
                    Draw(section);
                }
                FinishPage();
                _document.WriteTo(output);
            }
            finally
            {
                _document.Close();
            }
        }

        private void Draw(ReportSection section)
        {
            var title = Layout(section.Title, _section, Inner - 12);
            var summary = section.HasSummary ? Layout(section.Summary, section.Rows.Count > 0 && section.IsProblem ? _strong : _body, Inner) : null;
            _y += 16;
            // El título no se queda solo al pie de la página: va con su resumen y su primer renglón. Un resumen muy largo se reparte.
            Reserve(title.Height + 9 + Math.Min(summary?.Height ?? 0, 120) + (section.Rows.Count > 0 ? Measure(section.Rows[0]).Height : 0));
            _canvas.DrawRect(Margin, _y + 1, Margin + 4, _y + 16, section.IsProblem ? _fault : _accent);
            Flow(title, Margin + 12);
            _y += 5;
            if (summary is not null)
            {
                Flow(summary, Margin);
                _y += 4;
            }
            foreach (var row in section.Rows)
            {
                var (name, value, height) = Measure(row);
                Reserve(height);
                Place(name, Margin, _y + 3);
                Place(value, Margin + NameWidth + Gap, _y + 3);
                _y += height;
                _canvas.DrawLine(Margin, _y, Margin + Inner, _y, _line);
            }
            if (section.HasNote)
            {
                _y += 4;
                Write(section.Note, _small);
            }
        }

        private (StaticLayout Name, StaticLayout Value, float Height) Measure(ReportRow row)
        {
            var (name, value) = (Layout(row.Name, _strong, NameWidth), Layout(row.Value, _body, Inner - NameWidth - Gap));
            return (name, value, Math.Max(name.Height, value.Height) + 7);
        }

        private void Write(string text, TextPaint paint) => Flow(Layout(text, paint, Inner), Margin);

        /// <summary>Lo que no quepa sigue en la página siguiente, sin partir un renglón.</summary>
        private void Flow(StaticLayout layout, float left)
        {
            for (int line = 0; line < layout.LineCount;)
            {
                int top = layout.GetLineTop(line), next = line;
                while (next < layout.LineCount && _y + layout.GetLineBottom(next) - top <= Bottom)
                {
                    next++;
                }
                if (next == line)
                {
                    FinishPage();
                    StartPage();
                    continue;
                }
                float height = layout.GetLineBottom(next - 1) - top;
                _canvas.Save();
                _canvas.ClipRect(left, _y, left + layout.Width, _y + height);
                _canvas.Translate(left, _y - top);
                layout.Draw(_canvas);
                _canvas.Restore();
                _y += height;
                line = next;
            }
        }

        private static StaticLayout Layout(string text, TextPaint paint, int width) => StaticLayout.Builder.Obtain(text, 0, text.Length, paint, width)!.Build()!;

        private void Place(StaticLayout layout, float left, float top)
        {
            _canvas.Save();
            _canvas.Translate(left, top);
            layout.Draw(_canvas);
            _canvas.Restore();
        }

        private void Reserve(float height)
        {
            if (_y + height > Bottom && _y > Margin)
            {
                FinishPage();
                StartPage();
            }
        }

        private void StartPage()
        {
            _page = _document.StartPage(new PdfDocument.PageInfo.Builder(Width, Height, ++_number)!.Create())!;
            _canvas = _page.Canvas!;
            _y = Margin;
        }

        private void FinishPage()
        {
            Place(Layout(report.Footer, _small, Inner - 60), Margin, Bottom + 8);
            Place(Layout($"Página {_number}", _small, 60), Margin + Inner - 46, Bottom + 8);
            _document.FinishPage(_page);
        }
    }
}
