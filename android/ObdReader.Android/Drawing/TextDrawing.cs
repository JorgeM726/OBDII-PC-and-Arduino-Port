using Android.Graphics;
using Microsoft.Maui.Graphics.Platform;
using Color = Microsoft.Maui.Graphics.Color;
using Paint = Android.Graphics.Paint;

namespace ObdReader.Mobile.Drawing;

/// <summary>
/// Texto dibujado directo con Android. El de MAUI vuelve a cargar la fuente en cada palabra: medido en un S23, tarda unas 100 veces más, y el
/// tablero del auto se redibuja varias veces por segundo durante horas.
/// </summary>
internal static class TextDrawing
{
    // Las fuentes de MauiFont quedan como archivos del APK.
    public const string Numbers = "BarlowSemiCondensed-SemiBold.ttf";
    public const string Words = "Barlow-Medium.ttf";

    private static readonly Dictionary<string, Typeface?> Faces = [];
    private static readonly Paint Ink = new() { AntiAlias = true, SubpixelText = true };

    public static float Width(string text, string font, float size)
    {
        Use(font, size);
        return Ink.MeasureText(text);
    }

    /// <param name="x">El borde izquierdo, o el centro si va centrado.</param>
    /// <param name="middle">A qué altura queda la mitad de la línea.</param>
    public static void Draw(ICanvas canvas, string text, string font, float size, Color color, float x, float middle, bool centered = false)
    {
        // En el teléfono, MAUI envuelve el lienzo para trabajar en dp.
        float scale = 1;
        while (canvas is ScalingCanvas scaling)
        {
            scale *= scaling.GetScale();
            canvas = scaling.ParentCanvas;
        }
        Use(font, size * scale);
        Ink.Color = Android.Graphics.Color.Argb((int)(color.Alpha * 255), (int)(color.Red * 255), (int)(color.Green * 255), (int)(color.Blue * 255));
        Ink.TextAlign = centered ? Paint.Align.Center : Paint.Align.Left;
        ((PlatformCanvas)canvas).Canvas!.DrawText(text, x * scale, middle * scale - (Ink.Ascent() + Ink.Descent()) / 2, Ink);
    }

    private static void Use(string font, float size)
    {
        if (!Faces.TryGetValue(font, out var face))
        {
            Faces[font] = face = Typeface.CreateFromAsset(Android.App.Application.Context.Assets, font);
        }
        Ink.SetTypeface(face);
        Ink.TextSize = size;
    }
}
