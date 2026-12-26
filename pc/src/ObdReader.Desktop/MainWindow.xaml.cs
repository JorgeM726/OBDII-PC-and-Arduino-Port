using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ObdReader.Desktop.ViewModels;

namespace ObdReader.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _closingHandled;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
    }

    private void LogBox_TextChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closingHandled)
        {
            base.OnClosing(e);
            return;
        }
        // Cerrar el puerto antes de salir (en Bluetooth evita dejar el enlace RFCOMM colgado).
        e.Cancel = true;
        _closingHandled = true;
        try
        {
            await _viewModel.ShutdownAsync();
        }
        finally
        {
            Close();
        }
    }
}
