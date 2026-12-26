using System.Globalization;
using ObdReader.Core.Elm;

namespace ObdReader.Mobile.Presentation;

/// <summary>
/// Registro de la conversación con el adaptador. Se puede escribir desde cualquier hilo y conserva las últimas
/// <see cref="MaxLines"/> líneas. Cada línea tiene una posición fija, para que la pantalla lea solo lo nuevo.
/// </summary>
public sealed class TrafficLog
{
    public const int MaxLines = 20_000;

    private readonly Lock _gate = new();
    private readonly Queue<string> _lines = new();
    private long _nextPosition;

    /// <summary>Se dispara en el hilo que escribió.</summary>
    public event Action? Appended;

    public void Append(TrafficDirection direction, string text) => Append(
        direction switch
        {
            TrafficDirection.Sent => ">>",
            TrafficDirection.Received => "<<",
            _ => "··",
        },
        text);

    public void Append(string prefix, string text)
    {
        lock (_gate)
        {
            _lines.Enqueue($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {prefix} {text}");
            _nextPosition++;
            if (_lines.Count > MaxLines)
            {
                _lines.Dequeue();
            }
        }
        Appended?.Invoke();
    }

    /// <summary>Líneas desde <paramref name="position"/> que aún se conservan, y la posición para la próxima lectura.</summary>
    public (IReadOnlyList<string> Lines, long NextPosition) ReadFrom(long position)
    {
        lock (_gate)
        {
            long first = _nextPosition - _lines.Count;
            int skip = (int)Math.Clamp(position - first, 0, _lines.Count);
            return (_lines.Skip(skip).ToList(), _nextPosition);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
        }
    }
}
