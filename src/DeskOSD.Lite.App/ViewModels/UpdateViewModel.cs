using System.Windows.Input;
using DeskOSD.Lite.App.Helpers;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.App.ViewModels;

public enum UpdateState
{
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Installing,
    Error
}

public sealed class UpdateViewModel : ObservableObject, IDisposable
{
    private readonly IUpdateService _updateService;
    private readonly Version _currentVersion;
    private readonly Action<string> _launchInstallerAndExit;

    private CancellationTokenSource? _operationCts;
    private UpdateCheckResult? _latestResult;
    private UpdateState _state = UpdateState.Checking;
    private string _title = "Checking for updates";
    private string _message = "Contacting GitHub Releases...";
    private string _releaseNotes = string.Empty;
    private double _downloadProgress;
    private bool _disposed;

    public event EventHandler? RequestClose;

    public UpdateViewModel(
        IUpdateService updateService,
        Version currentVersion,
        Action<string> launchInstallerAndExit)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _currentVersion = AppVersionHelper.Normalize(currentVersion ?? throw new ArgumentNullException(nameof(currentVersion)));
        _launchInstallerAndExit = launchInstallerAndExit ?? throw new ArgumentNullException(nameof(launchInstallerAndExit));

        UpdateNowCommand = new AsyncRelayCommand(
            StartDownloadAndInstallAsync,
            () => State == UpdateState.UpdateAvailable && _latestResult?.InstallerAsset is not null);
        RetryCommand = new AsyncRelayCommand(
            RetryAsync,
            () => State == UpdateState.Error);
        CancelCommand = new RelayCommand(
            CancelActiveOperation,
            () => State is UpdateState.Checking or UpdateState.Downloading);
        CloseCommand = new RelayCommand(
            () =>
            {
                CancelActiveOperation();
                RequestClose?.Invoke(this, EventArgs.Empty);
            },
            () => State != UpdateState.Installing);
    }

    public UpdateState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                RaiseStatePropertiesChanged();
            }
        }
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string ReleaseNotes
    {
        get => _releaseNotes;
        private set
        {
            if (SetProperty(ref _releaseNotes, value))
            {
                OnPropertyChanged(nameof(HasReleaseNotes));
            }
        }
    }

    public bool HasReleaseNotes =>
        State == UpdateState.UpdateAvailable && !string.IsNullOrWhiteSpace(ReleaseNotes);

    public double DownloadProgress
    {
        get => _downloadProgress;
        private set => SetProperty(ref _downloadProgress, value);
    }

    public bool ShowProgressBar => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;
    public bool IsProgressIndeterminate => State is UpdateState.Checking or UpdateState.Installing;
    public bool ShowUpdateButton => State == UpdateState.UpdateAvailable;
    public bool ShowRetryButton => State == UpdateState.Error;
    public bool ShowCancelButton => State is UpdateState.Checking or UpdateState.Downloading;
    public bool ShowCloseButton => State is UpdateState.UpToDate or UpdateState.UpdateAvailable or UpdateState.Error;
    public string CloseButtonText => State == UpdateState.UpdateAvailable ? "Later" : "Close";

    public AsyncRelayCommand UpdateNowCommand { get; }
    public AsyncRelayCommand RetryCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand CloseCommand { get; }

    public async Task CheckForUpdatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        using var cts = ResetOperationCts();
        _latestResult = null;
        ReleaseNotes = string.Empty;
        DownloadProgress = 0;
        Title = "Checking for updates";
        Message = "Contacting GitHub Releases...";
        State = UpdateState.Checking;

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(_currentVersion, cts.Token);
            if (_disposed)
            {
                return;
            }

            cts.Token.ThrowIfCancellationRequested();

            _latestResult = result;
            if (!result.IsUpdateAvailable)
            {
                Title = "You're up to date";
                Message = $"DeskOSD-Lite v{AppVersionHelper.FormatDisplay(result.CurrentVersion)} is the latest version.";
                State = UpdateState.UpToDate;
                return;
            }

            if (result.InstallerAsset is null)
            {
                Title = "Update unavailable";
                Message = $"Release {result.TagName} was found on GitHub, but its Setup installer asset is not available yet.";
                State = UpdateState.Error;
                return;
            }

            ApplyUpdateAvailableState(result);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (!_disposed)
            {
                RequestClose?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                Title = "Update check failed";
                Message = ex.Message;
                State = UpdateState.Error;
            }
        }
        finally
        {
            ClearOperationCtsIfCurrent(cts);
        }
    }

    public async Task StartDownloadAndInstallAsync()
    {
        if (_disposed || _latestResult?.InstallerAsset is not { } asset)
        {
            return;
        }

        var result = _latestResult;
        using var cts = ResetOperationCts();
        var latestDisplay = AppVersionHelper.FormatDisplay(result.LatestVersion);

        DownloadProgress = 0;
        Title = $"Downloading v{latestDisplay}";
        Message = "Downloading installer from GitHub...";
        State = UpdateState.Downloading;

        var token = cts.Token;
        var syncContext = SynchronizationContext.Current;
        var progress = new ContextAwareProgress<double>(ratio =>
        {
            if (token.IsCancellationRequested || _disposed || State != UpdateState.Downloading)
            {
                return;
            }

            var percent = Math.Round(Math.Clamp(ratio, 0.0, 1.0) * 100.0, 0);
            DownloadProgress = percent;
            Message = $"Downloading installer from GitHub... ({percent:0}%)";
        }, syncContext);

        try
        {
            var installerPath = await _updateService.DownloadInstallerAsync(asset, progress, token);
            if (_disposed)
            {
                return;
            }

            token.ThrowIfCancellationRequested();

            DownloadProgress = 100;
            Title = "Installing update";
            Message = "Starting installer and restarting DeskOSD-Lite...";
            State = UpdateState.Installing;

            _launchInstallerAndExit(installerPath);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (!_disposed)
            {
                ApplyUpdateAvailableState(result);
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                Title = "Update failed";
                Message = ex.Message;
                State = UpdateState.Error;
            }
        }
        finally
        {
            ClearOperationCtsIfCurrent(cts);
        }
    }

    public void CancelActiveOperation()
    {
        try
        {
            _operationCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore already-disposed CTS
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelActiveOperation();
        _operationCts = null;
    }

    private Task RetryAsync()
    {
        return _latestResult is { IsUpdateAvailable: true, InstallerAsset: not null }
            ? StartDownloadAndInstallAsync()
            : CheckForUpdatesAsync();
    }

    private void ApplyUpdateAvailableState(UpdateCheckResult result)
    {
        var currentDisplay = AppVersionHelper.FormatDisplay(result.CurrentVersion);
        var latestDisplay = AppVersionHelper.FormatDisplay(result.LatestVersion);
        Title = "Update available";
        Message = $"A new version of DeskOSD-Lite is available: v{currentDisplay} -> v{latestDisplay}.";
        ReleaseNotes = result.ReleaseNotes;
        DownloadProgress = 0;
        State = UpdateState.UpdateAvailable;
    }

    private CancellationTokenSource ResetOperationCts()
    {
        CancelActiveOperation();
        var cts = new CancellationTokenSource();
        _operationCts = cts;
        return cts;
    }

    private void ClearOperationCtsIfCurrent(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_operationCts, cts))
        {
            _operationCts = null;
        }
    }

    private void RaiseStatePropertiesChanged()
    {
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(ShowProgressBar));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(ShowUpdateButton));
        OnPropertyChanged(nameof(ShowRetryButton));
        OnPropertyChanged(nameof(ShowCancelButton));
        OnPropertyChanged(nameof(ShowCloseButton));
        OnPropertyChanged(nameof(CloseButtonText));

        UpdateNowCommand.RaiseCanExecuteChanged();
        RetryCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        CloseCommand.RaiseCanExecuteChanged();
    }

    private sealed class ContextAwareProgress<T>(Action<T> callback, SynchronizationContext? syncContext) : IProgress<T>
    {
        public void Report(T value)
        {
            if (syncContext is not null && SynchronizationContext.Current != syncContext)
            {
                syncContext.Post(_ => callback(value), null);
            }
            else
            {
                callback(value);
            }
        }
    }
}
