using System.Collections.ObjectModel;
using DeskOSD.Lite.App.Helpers;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.App.ViewModels;

public sealed class FlyoutViewModel : ObservableObject, IDisposable
{
    private const string NoMonitorsMessage = "No monitors detected.";

    private readonly ILiteMonitorService _monitorService;
    private readonly ISettingsStore _settingsStore;
    private readonly TimeSpan _debounceDelay;

    private MonitorInfo? _selectedMonitor;
    private ushort _brightness;
    private ushort _brightnessMax = 100;
    private ushort _lastConfirmedBrightness;
    private bool _isBrightnessAvailable;

    private ushort _contrast;
    private ushort _contrastMax = 100;
    private ushort _lastConfirmedContrast;
    private bool _isContrastAvailable;

    private bool _isLoading;
    private bool _showSliders;
    private bool _showEmptyState;
    private bool _showDdcWarning;
    private string _warningMessage = string.Empty;
    private string _statusMessage = string.Empty;

    private bool _suppressSelectionLoad;
    private bool _suppressWrite;
    private bool _hasPendingBrightnessWrite;
    private bool _hasPendingContrastWrite;
    private string? _pendingBrightnessMonitorId;
    private ushort _pendingBrightnessValue;
    private string? _pendingContrastMonitorId;
    private ushort _pendingContrastValue;
    private long _brightnessSequence;
    private long _contrastSequence;
    private CancellationTokenSource? _brightnessDebounceCts;
    private CancellationTokenSource? _contrastDebounceCts;
    private CancellationTokenSource? _loadCts;
    private Task _pendingBrightnessTask = Task.CompletedTask;
    private Task _pendingContrastTask = Task.CompletedTask;
    private bool _disposed;

    public ObservableCollection<MonitorInfo> Monitors { get; } = [];
    public AsyncRelayCommand RefreshCommand { get; }

    public FlyoutViewModel(
        ILiteMonitorService monitorService,
        ISettingsStore settingsStore,
        TimeSpan? debounceDelay = null)
    {
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(35);

        RefreshCommand = new AsyncRelayCommand(RefreshAllAsync);
    }

    public MonitorInfo? SelectedMonitor
    {
        get => _selectedMonitor;
        set
        {
            var previous = _selectedMonitor;
            if (!SetProperty(ref _selectedMonitor, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SingleMonitorTitle));

            if (!_suppressSelectionLoad && value is not null)
            {
                if (previous is not null && !string.Equals(previous.Id, value.Id, StringComparison.Ordinal))
                {
                    DispatchPendingWritesNow();
                }

                PersistSelectedMonitor(value.Id);
                _ = LoadMonitorValuesAsync(value.Id);
            }
        }
    }

    public bool HasMultipleMonitors => Monitors.Count > 1;

    public string SingleMonitorTitle => SelectedMonitor?.FriendlyName ?? "Display";

    public ushort Brightness
    {
        get => _brightness;
        set
        {
            var clamped = Math.Min(value, _brightnessMax);
            if (!SetProperty(ref _brightness, clamped))
            {
                return;
            }

            OnPropertyChanged(nameof(BrightnessDisplay));

            if (!_suppressWrite && _isBrightnessAvailable && _selectedMonitor is not null)
            {
                ScheduleBrightnessWrite(_selectedMonitor.Id, clamped);
            }
        }
    }

    public ushort BrightnessMax
    {
        get => _brightnessMax;
        private set => SetProperty(ref _brightnessMax, value == 0 ? (ushort)100 : value);
    }

    public bool IsBrightnessAvailable
    {
        get => _isBrightnessAvailable;
        private set
        {
            if (SetProperty(ref _isBrightnessAvailable, value))
            {
                OnPropertyChanged(nameof(BrightnessDisplay));
            }
        }
    }

    public string BrightnessDisplay => IsBrightnessAvailable ? Brightness.ToString() : "Unavailable";

    public ushort Contrast
    {
        get => _contrast;
        set
        {
            var clamped = Math.Min(value, _contrastMax);
            if (!SetProperty(ref _contrast, clamped))
            {
                return;
            }

            OnPropertyChanged(nameof(ContrastDisplay));

            if (!_suppressWrite && _isContrastAvailable && _selectedMonitor is not null)
            {
                ScheduleContrastWrite(_selectedMonitor.Id, clamped);
            }
        }
    }

    public ushort ContrastMax
    {
        get => _contrastMax;
        private set => SetProperty(ref _contrastMax, value == 0 ? (ushort)100 : value);
    }

    public bool IsContrastAvailable
    {
        get => _isContrastAvailable;
        private set
        {
            if (SetProperty(ref _isContrastAvailable, value))
            {
                OnPropertyChanged(nameof(ContrastDisplay));
            }
        }
    }

    public string ContrastDisplay => IsContrastAvailable ? Contrast.ToString() : "Unavailable";

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool ShowSliders
    {
        get => _showSliders;
        private set => SetProperty(ref _showSliders, value);
    }

    public bool ShowEmptyState
    {
        get => _showEmptyState;
        private set => SetProperty(ref _showEmptyState, value);
    }

    public bool ShowDdcWarning
    {
        get => _showDdcWarning;
        private set => SetProperty(ref _showDdcWarning, value);
    }

    public string WarningMessage
    {
        get => _warningMessage;
        private set => SetProperty(ref _warningMessage, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    public Task InitializeAsync() => RefreshAllAsync();

    public Task HandleDisplaySettingsChangedAsync() => RefreshAllAsync();

    public async Task RefreshActiveMonitorValuesAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_selectedMonitor is null)
        {
            await RefreshAllAsync();
            return;
        }

        await LoadMonitorValuesAsync(_selectedMonitor.Id);
    }

    public async Task FlushPendingWritesAsync()
    {
        if (_disposed)
        {
            return;
        }

        DispatchPendingWritesNow();
        await Task.WhenAll(_pendingBrightnessTask, _pendingContrastTask);
    }

    private void DispatchPendingWritesNow()
    {
        CancelDebounce(ref _brightnessDebounceCts);
        if (_hasPendingBrightnessWrite && _pendingBrightnessMonitorId is not null)
        {
            var monitorId = _pendingBrightnessMonitorId;
            var target = _pendingBrightnessValue;
            var seq = Interlocked.Increment(ref _brightnessSequence);
            _hasPendingBrightnessWrite = false;
            _pendingBrightnessMonitorId = null;
            _pendingBrightnessTask = WriteBrightnessCoreAsync(monitorId, target, seq);
        }

        CancelDebounce(ref _contrastDebounceCts);
        if (_hasPendingContrastWrite && _pendingContrastMonitorId is not null)
        {
            var monitorId = _pendingContrastMonitorId;
            var target = _pendingContrastValue;
            var seq = Interlocked.Increment(ref _contrastSequence);
            _hasPendingContrastWrite = false;
            _pendingContrastMonitorId = null;
            _pendingContrastTask = WriteContrastCoreAsync(monitorId, target, seq);
        }
    }

    private async Task RefreshAllAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelPendingWrites();
        var ct = ResetLoadCancellation();

        IsLoading = true;
        StatusMessage = string.Empty;

        try
        {
            var previousId = _selectedMonitor?.Id ?? _settingsStore.Load().SelectedMonitorId;
            var discovered = await _monitorService.GetMonitorsAsync(ct);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            _suppressSelectionLoad = true;
            try
            {
                Monitors.Clear();
                foreach (var monitor in discovered)
                {
                    Monitors.Add(monitor);
                }

                OnPropertyChanged(nameof(HasMultipleMonitors));

                if (Monitors.Count == 0)
                {
                    SelectedMonitor = null;
                    ShowSliders = false;
                    ShowDdcWarning = false;
                    ShowEmptyState = true;
                    WarningMessage = NoMonitorsMessage;
                    return;
                }

                ShowEmptyState = false;
                var chosen = Monitors.FirstOrDefault(m => string.Equals(m.Id, previousId, StringComparison.Ordinal))
                             ?? Monitors.FirstOrDefault(m => m.IsPrimary)
                             ?? Monitors[0];

                SelectedMonitor = chosen;
            }
            finally
            {
                _suppressSelectionLoad = false;
            }

            if (SelectedMonitor is not null)
            {
                await LoadMonitorValuesInternalAsync(SelectedMonitor.Id, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer refresh
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                ShowSliders = false;
                ShowDdcWarning = true;
                ShowEmptyState = false;
                WarningMessage = $"Failed to enumerate monitors: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
            }
        }
    }

    private async Task LoadMonitorValuesAsync(string monitorId)
    {
        if (_disposed)
        {
            return;
        }

        DispatchPendingWritesNow();
        var ct = ResetLoadCancellation();
        IsLoading = true;
        StatusMessage = string.Empty;

        try
        {
            await LoadMonitorValuesInternalAsync(monitorId, ct);
        }
        catch (OperationCanceledException)
        {
            // Superseded
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                ShowSliders = false;
                ShowDdcWarning = true;
                WarningMessage = $"Failed to read display settings: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
            }
        }
    }

    private async Task LoadMonitorValuesInternalAsync(string monitorId, CancellationToken ct)
    {
        var state = await _monitorService.ReadBrightnessContrastAsync(monitorId, ct);
        if (ct.IsCancellationRequested || _disposed)
        {
            return;
        }

        if (!state.SupportsDdcCi)
        {
            ShowSliders = false;
            ShowEmptyState = false;
            ShowDdcWarning = true;
            IsBrightnessAvailable = false;
            IsContrastAvailable = false;
            WarningMessage = state.ErrorMessage
                             ?? "This display did not respond to DDC/CI. Ensure DDC/CI is enabled in your monitor's OSD menu.";
            return;
        }

        ShowEmptyState = false;
        ShowDdcWarning = false;
        WarningMessage = string.Empty;
        ShowSliders = true;

        _suppressWrite = true;
        try
        {
            BrightnessMax = state.Brightness.MaxValue;
            IsBrightnessAvailable = state.Brightness.IsSupported;
            _lastConfirmedBrightness = state.Brightness.CurrentValue;
            SetProperty(ref _brightness, state.Brightness.CurrentValue, nameof(Brightness));
            OnPropertyChanged(nameof(BrightnessDisplay));

            ContrastMax = state.Contrast.MaxValue;
            IsContrastAvailable = state.Contrast.IsSupported;
            _lastConfirmedContrast = state.Contrast.CurrentValue;
            SetProperty(ref _contrast, state.Contrast.CurrentValue, nameof(Contrast));
            OnPropertyChanged(nameof(ContrastDisplay));
        }
        finally
        {
            _suppressWrite = false;
        }
    }

    private void ScheduleBrightnessWrite(string monitorId, ushort value)
    {
        _hasPendingBrightnessWrite = true;
        _pendingBrightnessMonitorId = monitorId;
        _pendingBrightnessValue = value;
        var seq = Interlocked.Increment(ref _brightnessSequence);
        CancelDebounce(ref _brightnessDebounceCts);

        var cts = new CancellationTokenSource();
        _brightnessDebounceCts = cts;
        _pendingBrightnessTask = DebouncedBrightnessWriteAsync(monitorId, value, seq, cts.Token);
    }

    private async Task DebouncedBrightnessWriteAsync(string monitorId, ushort value, long seq, CancellationToken token)
    {
        try
        {
            if (_debounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(_debounceDelay, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _disposed || seq != Interlocked.Read(ref _brightnessSequence))
        {
            return;
        }

        _hasPendingBrightnessWrite = false;
        _pendingBrightnessMonitorId = null;
        await WriteBrightnessCoreAsync(monitorId, value, seq);
    }

    private async Task WriteBrightnessCoreAsync(string monitorId, ushort value, long seq)
    {
        try
        {
            var ok = await _monitorService.SetBrightnessAsync(monitorId, value, coalesce: true);
            if (_disposed
                || seq != Interlocked.Read(ref _brightnessSequence)
                || !string.Equals(_selectedMonitor?.Id, monitorId, StringComparison.Ordinal))
            {
                return;
            }

            if (ok)
            {
                _lastConfirmedBrightness = value;
                StatusMessage = string.Empty;
            }
            else
            {
                RevertBrightness();
                StatusMessage = $"Failed to set Brightness. Reverted to {_lastConfirmedBrightness}.";
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation
        }
        catch (Exception ex)
        {
            if (_disposed
                || seq != Interlocked.Read(ref _brightnessSequence)
                || !string.Equals(_selectedMonitor?.Id, monitorId, StringComparison.Ordinal))
            {
                return;
            }

            RevertBrightness();
            StatusMessage = $"Error setting Brightness: {ex.Message}";
        }
    }

    private void ScheduleContrastWrite(string monitorId, ushort value)
    {
        _hasPendingContrastWrite = true;
        _pendingContrastMonitorId = monitorId;
        _pendingContrastValue = value;
        var seq = Interlocked.Increment(ref _contrastSequence);
        CancelDebounce(ref _contrastDebounceCts);

        var cts = new CancellationTokenSource();
        _contrastDebounceCts = cts;
        _pendingContrastTask = DebouncedContrastWriteAsync(monitorId, value, seq, cts.Token);
    }

    private async Task DebouncedContrastWriteAsync(string monitorId, ushort value, long seq, CancellationToken token)
    {
        try
        {
            if (_debounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(_debounceDelay, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _disposed || seq != Interlocked.Read(ref _contrastSequence))
        {
            return;
        }

        _hasPendingContrastWrite = false;
        _pendingContrastMonitorId = null;
        await WriteContrastCoreAsync(monitorId, value, seq);
    }

    private async Task WriteContrastCoreAsync(string monitorId, ushort value, long seq)
    {
        try
        {
            var ok = await _monitorService.SetContrastAsync(monitorId, value, coalesce: true);
            if (_disposed
                || seq != Interlocked.Read(ref _contrastSequence)
                || !string.Equals(_selectedMonitor?.Id, monitorId, StringComparison.Ordinal))
            {
                return;
            }

            if (ok)
            {
                _lastConfirmedContrast = value;
                StatusMessage = string.Empty;
            }
            else
            {
                RevertContrast();
                StatusMessage = $"Failed to set Contrast. Reverted to {_lastConfirmedContrast}.";
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation
        }
        catch (Exception ex)
        {
            if (_disposed
                || seq != Interlocked.Read(ref _contrastSequence)
                || !string.Equals(_selectedMonitor?.Id, monitorId, StringComparison.Ordinal))
            {
                return;
            }

            RevertContrast();
            StatusMessage = $"Error setting Contrast: {ex.Message}";
        }
    }

    private void RevertBrightness()
    {
        _suppressWrite = true;
        try
        {
            SetProperty(ref _brightness, _lastConfirmedBrightness, nameof(Brightness));
            OnPropertyChanged(nameof(BrightnessDisplay));
        }
        finally
        {
            _suppressWrite = false;
        }
    }

    private void RevertContrast()
    {
        _suppressWrite = true;
        try
        {
            SetProperty(ref _contrast, _lastConfirmedContrast, nameof(Contrast));
            OnPropertyChanged(nameof(ContrastDisplay));
        }
        finally
        {
            _suppressWrite = false;
        }
    }

    private void PersistSelectedMonitor(string monitorId)
    {
        try
        {
            var current = _settingsStore.Load();
            _settingsStore.Save(current with { SelectedMonitorId = monitorId });
        }
        catch
        {
            // Non-fatal persistence failure
        }
    }

    private CancellationToken ResetLoadCancellation()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        return _loadCts.Token;
    }

    private void CancelPendingWrites()
    {
        _hasPendingBrightnessWrite = false;
        _hasPendingContrastWrite = false;
        _pendingBrightnessMonitorId = null;
        _pendingContrastMonitorId = null;
        Interlocked.Increment(ref _brightnessSequence);
        Interlocked.Increment(ref _contrastSequence);
        CancelDebounce(ref _brightnessDebounceCts);
        CancelDebounce(ref _contrastDebounceCts);
    }

    private static void CancelDebounce(ref CancellationTokenSource? cts)
    {
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
            cts = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelPendingWrites();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }
}
