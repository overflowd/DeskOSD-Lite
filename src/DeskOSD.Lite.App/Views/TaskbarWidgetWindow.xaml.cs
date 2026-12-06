using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskOSD.Lite.App.Services;
using DeskOSD.Lite.Core.Services;
using Microsoft.Win32;

namespace DeskOSD.Lite.App.Views;

public partial class TaskbarWidgetWindow : Window
{
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const double DragThresholdDip = 4.0;

    private static readonly SolidColorBrush DarkTaskbarIconBrush = CreateFrozenBrush(255, 255, 255, 255);
    private static readonly SolidColorBrush LightTaskbarIconBrush = CreateFrozenBrush(255, 26, 26, 26);
    private static readonly SolidColorBrush DarkHoverBrush = CreateFrozenBrush(24, 255, 255, 255);
    private static readonly SolidColorBrush DarkActiveBrush = CreateFrozenBrush(38, 255, 255, 255);
    private static readonly SolidColorBrush LightHoverBrush = CreateFrozenBrush(16, 0, 0, 0);
    private static readonly SolidColorBrush LightActiveBrush = CreateFrozenBrush(28, 0, 0, 0);
    private static readonly SolidColorBrush HitTestTransparentBrush = CreateFrozenBrush(1, 0, 0, 0);

    private readonly ITaskbarAnchorService _anchorService;
    private readonly ISettingsStore _settingsStore;
    private readonly IStartupService _startupService;
    private readonly Func<IntPtr> _getFlyoutHandle;
    private readonly DispatcherTimer _syncTimer;

    private HwndSource? _hwndSource;
    private uint _taskbarCreatedMessage;
    private double _manualOffsetDip;
    private bool _isLightTaskbar;
    private bool _isHovered;
    private bool _isFlyoutOpen;

    private bool _isShiftDragging;
    private bool _didDragMove;
    private System.Windows.Point _dragStartScreenDip;
    private double _dragStartOffsetDip;

    public event EventHandler? ToggleFlyoutRequested;
    public event EventHandler? RefreshRequested;
    public event EventHandler? CheckForUpdatesRequested;
    public event EventHandler? ExitRequested;

    public IntPtr Handle { get; private set; }
    public DipRect CurrentWidgetDipRect { get; private set; }
    public TaskbarLayoutSnapshot? LastSnapshot { get; private set; }

    public TaskbarWidgetWindow(
        ITaskbarAnchorService anchorService,
        ISettingsStore settingsStore,
        IStartupService startupService,
        Func<IntPtr> getFlyoutHandle)
    {
        _anchorService = anchorService ?? throw new ArgumentNullException(nameof(anchorService));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
        _getFlyoutHandle = getFlyoutHandle ?? throw new ArgumentNullException(nameof(getFlyoutHandle));

        InitializeComponent();

        _manualOffsetDip = _settingsStore.Load().ManualOffset;
        _isLightTaskbar = _anchorService.IsTaskbarLightTheme();
        ApplyVisualState();

        SourceInitialized += OnSourceInitialized;
        Closed += OnWindowClosed;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _syncTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _syncTimer.Tick += (_, _) => SyncPositionNow();
    }

    public void StartTracking()
    {
        Show();
        SyncPositionNow();
        _syncTimer.Start();
    }

    public void SetFlyoutOpenState(bool isOpen)
    {
        if (_isFlyoutOpen == isOpen)
        {
            return;
        }

        _isFlyoutOpen = isOpen;
        ApplyVisualState();
    }

    public bool ContainsScreenPoint(int screenX, int screenY)
    {
        if (Handle == IntPtr.Zero || !IsVisible)
        {
            return false;
        }

        var rect = _anchorService.GetWindowPixelRect(Handle);
        return !rect.IsEmpty
               && screenX >= rect.Left && screenX <= rect.Right
               && screenY >= rect.Top && screenY <= rect.Bottom;
    }

    public void SyncPositionNow()
    {
        if (_isShiftDragging)
        {
            return;
        }

        var fallbackDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var snapshot = _anchorService.CaptureSnapshot(Handle, _getFlyoutHandle(), fallbackDpi);
        LastSnapshot = snapshot;

        var anchor = TaskbarPositionCalculator.CalculateWidgetPosition(snapshot, _manualOffsetDip);
        if (!anchor.IsVisible)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        CurrentWidgetDipRect = anchor.WidgetRect;

        if (Handle != IntPtr.Zero)
        {
            var physicalBounds = TaskbarPositionCalculator.ToPhysicalPixelRect(anchor.WidgetRect, snapshot.DpiScale);
            if (!IsVisible)
            {
                _anchorService.SetWindowPhysicalBoundsNoActivate(Handle, physicalBounds, promoteTopmost: false);
                Show();
            }

            var currentBounds = _anchorService.GetWindowPixelRect(Handle);
            var overlayPopupOpen = _isFlyoutOpen || IconSurface.ContextMenu?.IsOpen == true;
            var promoteTopmost = Win32TaskbarAnchorService.ShouldPromoteZOrder(
                overlayPopupOpen,
                _anchorService.IsWindowAboveTaskbar(Handle));

            if (currentBounds != physicalBounds || promoteTopmost)
            {
                _anchorService.SetWindowPhysicalBoundsNoActivate(Handle, physicalBounds, promoteTopmost);
            }
        }
        else
        {
            Width = anchor.WidgetRect.Width;
            Height = anchor.WidgetRect.Height;
            Left = anchor.WidgetRect.Left;
            Top = anchor.WidgetRect.Top;

            if (!IsVisible)
            {
                Show();
            }
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        Handle = helper.Handle;

        _anchorService.ApplyNoActivateToolWindowStyle(Handle);
        _taskbarCreatedMessage = _anchorService.RegisterTaskbarCreatedMessage();

        _hwndSource = HwndSource.FromHwnd(Handle);
        _hwndSource?.AddHook(WndProc);

        SyncPositionNow();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            Dispatcher.BeginInvoke(SyncPositionNow);
        }

        return IntPtr.Zero;
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _isLightTaskbar = _anchorService.IsTaskbarLightTheme();
            ApplyVisualState();
        });
    }

    private void ApplyVisualState()
    {
        var iconBrush = _isLightTaskbar ? LightTaskbarIconBrush : DarkTaskbarIconBrush;
        MonitorBezel.Stroke = iconBrush;
        MonitorStand.Stroke = iconBrush;

        if (_isFlyoutOpen)
        {
            IconSurface.Background = _isLightTaskbar ? LightActiveBrush : DarkActiveBrush;
        }
        else if (_isHovered)
        {
            IconSurface.Background = _isLightTaskbar ? LightHoverBrush : DarkHoverBrush;
        }
        else
        {
            IconSurface.Background = HitTestTransparentBrush;
        }
    }

    private void IconSurface_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovered = true;
        ApplyVisualState();
    }

    private void IconSurface_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovered = false;
        ApplyVisualState();
    }

    private void IconSurface_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            _isShiftDragging = true;
            _didDragMove = false;
            _dragStartOffsetDip = _manualOffsetDip;
            _dragStartScreenDip = GetCurrentCursorDip();
            IconSurface.CaptureMouse();
            e.Handled = true;
        }
    }

    private void IconSurface_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isShiftDragging || LastSnapshot is null)
        {
            return;
        }

        var current = GetCurrentCursorDip();
        var isHorizontal = LastSnapshot.Edge is TaskbarEdge.Bottom or TaskbarEdge.Top;
        var delta = isHorizontal
            ? current.X - _dragStartScreenDip.X
            : current.Y - _dragStartScreenDip.Y;

        if (Math.Abs(delta) >= DragThresholdDip)
        {
            _didDragMove = true;
        }

        var candidateOffset = _dragStartOffsetDip + delta;
        var anchor = TaskbarPositionCalculator.CalculateWidgetPosition(LastSnapshot, candidateOffset);
        if (anchor.IsVisible)
        {
            _manualOffsetDip = candidateOffset;
            CurrentWidgetDipRect = anchor.WidgetRect;
            Left = anchor.WidgetRect.Left;
            Top = anchor.WidgetRect.Top;
        }
    }

    private void IconSurface_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isShiftDragging)
        {
            FinishShiftDrag();
            e.Handled = true;
            return;
        }

        ToggleFlyoutRequested?.Invoke(this, EventArgs.Empty);
    }

    private void IconSurface_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isShiftDragging)
        {
            FinishShiftDrag();
        }
    }

    private void FinishShiftDrag()
    {
        _isShiftDragging = false;
        if (IconSurface.IsMouseCaptured)
        {
            IconSurface.ReleaseMouseCapture();
        }

        if (_didDragMove)
        {
            PersistManualOffset(_manualOffsetDip);
        }

        _didDragMove = false;
        SyncPositionNow();
    }

    private System.Windows.Point GetCurrentCursorDip()
    {
        var (x, y) = _anchorService.GetCursorScreenPoint();
        var scale = LastSnapshot is { DpiScale: > 0.1 } ? LastSnapshot.DpiScale : VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new System.Windows.Point(x / scale, y / scale);
    }

    private void IconSurface_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        _anchorService.BringToForeground(Handle);
        if (IconSurface.ContextMenu is not null)
        {
            IconSurface.ContextMenu.PlacementTarget = IconSurface;
            IconSurface.ContextMenu.IsOpen = true;
            e.Handled = true;
        }
    }

    private void WidgetContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        StartWithWindowsMenuItem.IsChecked = _startupService.IsEnabled();
    }

    private void RefreshMenuItem_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void StartWithWindowsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _startupService.SetEnabled(StartWithWindowsMenuItem.IsChecked);
        StartWithWindowsMenuItem.IsChecked = _startupService.IsEnabled();
    }

    private void ResetPositionMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _manualOffsetDip = 0;
        PersistManualOffset(0);
        SyncPositionNow();
    }

    private void CheckForUpdatesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        CheckForUpdatesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void PersistManualOffset(double offsetDip)
    {
        try
        {
            var current = _settingsStore.Load();
            _settingsStore.Save(current with { ManualOffset = Math.Round(offsetDip, 1) });
        }
        catch
        {
            // Non-fatal persistence failure
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _syncTimer.Stop();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
