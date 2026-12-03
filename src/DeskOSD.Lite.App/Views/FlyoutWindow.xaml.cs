using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DeskOSD.Lite.App.Services;
using DeskOSD.Lite.App.ViewModels;

namespace DeskOSD.Lite.App.Views;

public partial class FlyoutWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const double CardShadowPaddingDip = 10.0;
    private const double CardWidthDip = 312.0;

    private readonly FlyoutViewModel _viewModel;
    private readonly Func<DipRect?> _computeAnchorCardRect;
    private bool _isHiding;

    public event EventHandler? Dismissed;

    public IntPtr Handle { get; private set; }

    public FlyoutWindow(FlyoutViewModel viewModel, Func<DipRect?> computeAnchorCardRect)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _computeAnchorCardRect = computeAnchorCardRect ?? throw new ArgumentNullException(nameof(computeAnchorCardRect));

        InitializeComponent();
        DataContext = _viewModel;

        SourceInitialized += OnSourceInitialized;
    }

    public double MeasuredCardWidth => CardBorder.ActualWidth > 0 ? CardBorder.ActualWidth : CardWidthDip;
    public double MeasuredCardHeight => CardBorder.ActualHeight > 0 ? CardBorder.ActualHeight : 184.0;

    public void ShowAnchored()
    {
        _isHiding = false;
        MeasureCardBeforePositioning();
        ApplyAnchoredPosition();

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        ApplyAnchoredPosition();
        Activate();
        Focus();

        _ = _viewModel.RefreshActiveMonitorValuesAsync();
    }

    public void HideFlyout()
    {
        if (_isHiding || !IsVisible)
        {
            return;
        }

        _isHiding = true;
        _ = _viewModel.FlushPendingWritesAsync();
        Hide();
        _isHiding = false;
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        Handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongPtr(Handle, GwlExStyle).ToInt64();
        exStyle |= WsExToolWindow;
        SetWindowLongPtr(Handle, GwlExStyle, new IntPtr(exStyle));
    }

    private void MeasureCardBeforePositioning()
    {
        CardBorder.Measure(new System.Windows.Size(CardWidthDip, double.PositiveInfinity));
    }

    private void ApplyAnchoredPosition()
    {
        var rect = _computeAnchorCardRect();
        if (rect is null)
        {
            return;
        }

        Left = rect.Value.Left - CardShadowPaddingDip;
        Top = rect.Value.Top - CardShadowPaddingDip;
    }

    private void CardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            ApplyAnchoredPosition();
        }
    }

    private void Slider_InteractionCompleted(object sender, RoutedEventArgs e)
    {
        _ = _viewModel.FlushPendingWritesAsync();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideFlyout();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        HideFlyout();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
