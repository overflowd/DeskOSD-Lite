using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DeskOSD.Lite.App.Services;
using DeskOSD.Lite.App.ViewModels;
using DeskOSD.Lite.App.Views;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Native;
using DeskOSD.Lite.Core.Services;
using Microsoft.Win32;

namespace DeskOSD.Lite.App;

public partial class App : System.Windows.Application
{
    private SingleInstanceService? _singleInstance;
    private DdcLiteMonitorService? _monitorService;
    private GitHubUpdateService? _updateService;
    private FlyoutViewModel? _flyoutViewModel;
    private Win32TaskbarAnchorService? _anchorService;
    private TaskbarWidgetWindow? _widgetWindow;
    private FlyoutWindow? _flyoutWindow;
    private UpdateWindow? _updateWindow;
    private DispatcherTimer? _displayChangeTimer;
    private readonly FlyoutToggleGuard _toggleGuard = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquirePrimaryInstance())
        {
            _singleInstance.SignalPrimaryInstance();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        var backend = new Win32DdcBackend();
        _monitorService = new DdcLiteMonitorService(backend);
        _updateService = new GitHubUpdateService();
        var settingsStore = new JsonSettingsStore();
        var startupService = new RegistryStartupService();
        _anchorService = new Win32TaskbarAnchorService();

        _flyoutViewModel = new FlyoutViewModel(_monitorService, settingsStore);
        _widgetWindow = new TaskbarWidgetWindow(
            _anchorService,
            settingsStore,
            startupService,
            () => _flyoutWindow?.Handle ?? IntPtr.Zero);

        _flyoutWindow = new FlyoutWindow(_flyoutViewModel, _anchorService, ComputeFlyoutAnchorTarget);

        _singleInstance.ActivationRequested += OnActivationRequested;
        _widgetWindow.ToggleFlyoutRequested += OnToggleFlyoutRequested;
        _widgetWindow.RefreshRequested += OnRefreshRequested;
        _widgetWindow.CheckForUpdatesRequested += OnCheckForUpdatesRequested;
        _widgetWindow.ExitRequested += OnExitRequested;
        _flyoutWindow.Dismissed += OnFlyoutDismissed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _displayChangeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _displayChangeTimer.Tick += OnDisplayChangeDebounceTick;

        _widgetWindow.StartTracking();
        _ = _flyoutViewModel.InitializeAsync();
    }

    private (DipRect CardRect, double DpiScale)? ComputeFlyoutAnchorTarget()
    {
        if (_widgetWindow is null || _flyoutWindow is null)
        {
            return null;
        }

        _widgetWindow.SyncPositionNow();
        var snapshot = _widgetWindow.LastSnapshot;
        if (snapshot is null)
        {
            return null;
        }

        var cardWidth = _flyoutWindow.MeasuredCardWidth;
        var cardHeight = _flyoutWindow.MeasuredCardHeight;
        var rect = TaskbarPositionCalculator.CalculateFlyoutPosition(
            snapshot,
            _widgetWindow.CurrentWidgetDipRect,
            cardWidth,
            cardHeight);
        return (rect, snapshot.DpiScale);
    }

    private void OnActivationRequested(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(ToggleFlyout);
    }

    private void OnToggleFlyoutRequested(object? sender, EventArgs e)
    {
        ToggleFlyout();
    }

    private void ToggleFlyout()
    {
        if (_flyoutWindow is null || _widgetWindow is null)
        {
            return;
        }

        if (_flyoutWindow.IsVisible)
        {
            _flyoutWindow.HideFlyout();
            return;
        }

        if (_toggleGuard.ShouldSuppressOpen(DateTimeOffset.UtcNow))
        {
            return;
        }

        _widgetWindow.SetFlyoutOpenState(true);
        _flyoutWindow.ShowAnchored();
    }

    private void OnFlyoutDismissed(object? sender, EventArgs e)
    {
        if (_widgetWindow is not null && _anchorService is not null)
        {
            var (x, y) = _anchorService.GetCursorScreenPoint();
            var cursorOverWidget = _widgetWindow.ContainsScreenPoint(x, y);
            _toggleGuard.RecordDismissal(DateTimeOffset.UtcNow, cursorOverWidget);
            _widgetWindow.SetFlyoutOpenState(false);
        }
    }

    private void OnRefreshRequested(object? sender, EventArgs e)
    {
        _widgetWindow?.SyncPositionNow();
        if (_flyoutViewModel is not null)
        {
            _ = _flyoutViewModel.InitializeAsync();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_displayChangeTimer is null)
            {
                return;
            }

            _displayChangeTimer.Stop();
            _displayChangeTimer.Start();
        });
    }

    private void OnDisplayChangeDebounceTick(object? sender, EventArgs e)
    {
        _displayChangeTimer?.Stop();
        _widgetWindow?.SyncPositionNow();
        if (_flyoutViewModel is not null)
        {
            _ = _flyoutViewModel.HandleDisplaySettingsChangedAsync();
        }
    }

    private void OnCheckForUpdatesRequested(object? sender, EventArgs e)
    {
        if (_updateService is null)
        {
            return;
        }

        _flyoutWindow?.HideFlyout();

        if (_updateWindow is not null)
        {
            if (_updateWindow.WindowState == WindowState.Minimized)
            {
                _updateWindow.WindowState = WindowState.Normal;
            }

            _updateWindow.Activate();
            return;
        }

        var currentVersion = AppVersionHelper.GetAssemblyVersion(typeof(App).Assembly);
        var viewModel = new UpdateViewModel(_updateService, currentVersion, LaunchInstallerAndExit);
        var window = new UpdateWindow(viewModel);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_updateWindow, window))
            {
                _updateWindow = null;
            }
        };

        _updateWindow = window;
        window.Show();
        window.Activate();
    }

    private void LaunchInstallerAndExit(string installerPath)
    {
        FlushPendingWritesBestEffort();
        ReleaseSingleInstance();

        try
        {
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /SP-",
                UseShellExecute = true
            });

            if (process is null)
            {
                throw new InvalidOperationException("Failed to start the update installer.");
            }
        }
        catch
        {
            TryReacquireSingleInstance();
            throw;
        }

        Shutdown();
    }

    private void FlushPendingWritesBestEffort()
    {
        if (_flyoutViewModel is null)
        {
            return;
        }

        try
        {
            _flyoutViewModel.FlushPendingWritesAsync().Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // Best-effort flush before shutdown or update handoff
        }
    }

    private void ReleaseSingleInstance()
    {
        if (_singleInstance is null)
        {
            return;
        }

        _singleInstance.ActivationRequested -= OnActivationRequested;
        _singleInstance.Dispose();
        _singleInstance = null;
    }

    private void TryReacquireSingleInstance()
    {
        if (_singleInstance is not null)
        {
            return;
        }

        var restored = new SingleInstanceService();
        if (restored.TryAcquirePrimaryInstance())
        {
            restored.ActivationRequested += OnActivationRequested;
            _singleInstance = restored;
        }
        else
        {
            restored.Dispose();
        }
    }

    private void OnExitRequested(object? sender, EventArgs e)
    {
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        if (_displayChangeTimer is not null)
        {
            _displayChangeTimer.Stop();
            _displayChangeTimer.Tick -= OnDisplayChangeDebounceTick;
            _displayChangeTimer = null;
        }

        if (_updateWindow is not null)
        {
            _updateWindow.Close();
            _updateWindow = null;
        }

        if (_flyoutWindow is not null)
        {
            _flyoutWindow.Dismissed -= OnFlyoutDismissed;
            _flyoutWindow.Close();
            _flyoutWindow = null;
        }

        if (_widgetWindow is not null)
        {
            _widgetWindow.ToggleFlyoutRequested -= OnToggleFlyoutRequested;
            _widgetWindow.RefreshRequested -= OnRefreshRequested;
            _widgetWindow.CheckForUpdatesRequested -= OnCheckForUpdatesRequested;
            _widgetWindow.ExitRequested -= OnExitRequested;
            _widgetWindow.Close();
            _widgetWindow = null;
        }

        ReleaseSingleInstance();

        if (_flyoutViewModel is not null)
        {
            FlushPendingWritesBestEffort();
            _flyoutViewModel.Dispose();
            _flyoutViewModel = null;
        }

        if (_updateService is not null)
        {
            _updateService.Dispose();
            _updateService = null;
        }

        if (_monitorService is not null)
        {
            _monitorService.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _monitorService = null;
        }

        base.OnExit(e);
    }
}
