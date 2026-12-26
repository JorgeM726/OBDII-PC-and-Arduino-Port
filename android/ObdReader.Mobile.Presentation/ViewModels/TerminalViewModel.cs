using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Elm;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record TerminalEntry(string Command, string Response);

public sealed partial class TerminalViewModel(ObdSession session) : SessionViewModel(session)
{
    /// <summary>Historial de comandos y respuestas, del más antiguo al más reciente.</summary>
    public ObservableCollection<TerminalEntry> History { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Input { get; set; } = string.Empty;

    protected override IEnumerable<IRelayCommand> SessionCommands => [SendCommand];

    private bool CanSend => CanUseAdapter && !string.IsNullOrWhiteSpace(Input);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private Task SendAsync()
    {
        string command = Input.Trim().ToUpperInvariant();
        Input = string.Empty;
        return Session.RunAsync("Enviando comando…", async () =>
        {
            try
            {
                var lines = await Session.UseAsync(c => c.Elm.SendAsync(command, TimeSpan.FromSeconds(10)));
                History.Add(new TerminalEntry(command, string.Join('\n', lines)));
                return "Listo.";
            }
            catch (ElmException ex)  // sin respuesta, o bloqueado por ser de solo lectura
            {
                History.Add(new TerminalEntry(command, ex.Message));
                throw;
            }
        });
    }

    /// <summary>Vuelve a poner en la entrada un comando del historial.</summary>
    [RelayCommand]
    private void Reuse(TerminalEntry entry) => Input = entry.Command;

    [RelayCommand]
    private void Clear() => History.Clear();
}
