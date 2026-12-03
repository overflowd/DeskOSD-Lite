namespace DeskOSD.Lite.App.Services;

public interface ITaskbarAnchorService
{
    TaskbarLayoutSnapshot CaptureSnapshot(IntPtr ownWidgetHwnd, IntPtr ownFlyoutHwnd, double fallbackDpiScale);
    bool IsTaskbarLightTheme();
    void EnsureTopmostNoActivate(IntPtr hwnd);
    void ApplyNoActivateToolWindowStyle(IntPtr hwnd);
    void BringToForeground(IntPtr hwnd);
    PixelRect GetWindowPixelRect(IntPtr hwnd);
    (int X, int Y) GetCursorScreenPoint();
    uint RegisterTaskbarCreatedMessage();
}
