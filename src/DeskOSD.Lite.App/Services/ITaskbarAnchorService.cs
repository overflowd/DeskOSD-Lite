namespace DeskOSD.Lite.App.Services;

public interface ITaskbarAnchorService
{
    TaskbarLayoutSnapshot CaptureSnapshot(IntPtr ownWidgetHwnd, IntPtr ownFlyoutHwnd, double fallbackDpiScale);
    bool IsTaskbarLightTheme();
    bool IsWindowAboveTaskbar(IntPtr hwnd);
    void EnsureTopmostNoActivate(IntPtr hwnd);
    void SetWindowPhysicalBoundsNoActivate(IntPtr hwnd, PixelRect bounds, bool promoteTopmost);
    void SetWindowPhysicalPositionNoActivate(IntPtr hwnd, int xPx, int yPx);
    void ApplyNoActivateToolWindowStyle(IntPtr hwnd);
    void BringToForeground(IntPtr hwnd);
    PixelRect GetWindowPixelRect(IntPtr hwnd);
    (int X, int Y) GetCursorScreenPoint();
    uint RegisterTaskbarCreatedMessage();
}
