using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>Base de las pestañas: comparten la sesión y sus botones se habilitan según el estado de la conexión.</summary>
public abstract class SessionViewModel : ObservableObject
{
    protected SessionViewModel(ObdSession session)
    {
        Session = session;
        session.PropertyChanged += OnSessionPropertyChanged;
    }

    public ObdSession Session { get; }

    protected bool CanUseAdapter => Session.CanUseAdapter;

    /// <summary>Comandos cuya disponibilidad depende de la sesión.</summary>
    protected abstract IEnumerable<IRelayCommand> SessionCommands { get; }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ObdSession.CanUseAdapter) or nameof(ObdSession.CanConnect) or nameof(ObdSession.CanDisconnect))
        {
            foreach (var command in SessionCommands)
            {
                command.NotifyCanExecuteChanged();
            }
        }
    }
}
