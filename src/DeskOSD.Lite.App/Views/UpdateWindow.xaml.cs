using System.ComponentModel;
using System.Windows;
using DeskOSD.Lite.App.ViewModels;

namespace DeskOSD.Lite.App.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateViewModel _viewModel;
    private bool _started;

    public UpdateWindow(UpdateViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.RequestClose += OnRequestClose;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _ = _viewModel.CheckForUpdatesAsync();
    }

    private void OnRequestClose(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(Close);
            return;
        }

        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.Dispose();
    }
}
