using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DeskOSD.Lite.App.Services;

public sealed class Win32TaskbarAnchorService : ITaskbarAnchorService
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint MonitorDefaultToPrimary = 1;
    private const uint AbmGetTaskbarPos = 0x00000005;
    private const uint GwHwndPrev = 3;
    private const uint GaRoot = 2;
    private const int MaxZOrderWalkSteps = 2048;
    private const int DwmwaCloaked = 14;
    private const int QunsRunningD3dFullScreen = 3;
    private const int MinVisibleTaskbarThicknessPx = 12;

    private static readonly IntPtr HwndTopMost = new(-1);

    private static readonly HashSet<string> FullscreenExemptClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW"
    };

    private static readonly HashSet<string> TaskSwitcherClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "TaskSwitcherWnd",
        "TaskSwitcherOverlayWnd"
    };

    private static readonly HashSet<string> IgnoredSiblingWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "ApplicationFrameWindow",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Xaml_WindowedPopupClass",
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "TaskSwitcherWnd",
        "TaskSwitcherOverlayWnd",
        "TaskListThumbnailWnd",
        "Shell_InputSwitchTopLevelWindow",
        "tooltips_class32",
        "TrayNotifyWnd",
        "ReBarWindow32",
        "MSTaskSwWClass",
        "MSTaskListWClass",
        "Start",
        "TrayButton",
        "TrayShowDesktopButtonWClass",
        "TrayClockWClass",
        "SysPager",
        "ToolbarWindow32",
        "Button",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "DesktopWindowXamlSource",
        "Windows.UI.Input.InputSite.WindowClass"
    };

    public static bool IsFullscreenExemptClass(string className) =>
        !string.IsNullOrWhiteSpace(className) && FullscreenExemptClasses.Contains(className);

    public static bool IsTaskSwitcherClass(string className) =>
        !string.IsNullOrWhiteSpace(className) && TaskSwitcherClasses.Contains(className);

    public static bool IsAllowedSiblingRoot(IntPtr hwnd, IntPtr rootHwnd, IntPtr trayHwnd) =>
        rootHwnd != IntPtr.Zero
        && (rootHwnd == hwnd || (trayHwnd != IntPtr.Zero && rootHwnd == trayHwnd));

    public static bool IsWithinTaskbarBand(PixelRect candidate, PixelRect taskbarRect, TaskbarEdge edge)
    {
        if (candidate.IsEmpty || taskbarRect.IsEmpty)
        {
            return false;
        }

        const int tolerancePx = 16;
        return edge is TaskbarEdge.Bottom or TaskbarEdge.Top
            ? candidate.Top >= taskbarRect.Top - tolerancePx && candidate.Bottom <= taskbarRect.Bottom + tolerancePx
            : candidate.Left >= taskbarRect.Left - tolerancePx && candidate.Right <= taskbarRect.Right + tolerancePx;
    }

    public static bool ShouldPromoteZOrder(bool isOverlayPopupOpen, bool isAboveTaskbar) =>
        !isOverlayPopupOpen && !isAboveTaskbar;

    public TaskbarLayoutSnapshot CaptureSnapshot(IntPtr ownWidgetHwnd, IntPtr ownFlyoutHwnd, double fallbackDpiScale)
    {
        var trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero)
        {
            return new TaskbarLayoutSnapshot(
                false, false, TaskbarEdge.Bottom, default, default, default, default, [], fallbackDpiScale);
        }

        var dpiScale = QueryDpiScale(trayHwnd, fallbackDpiScale);
        var monitorBounds = default(PixelRect);
        var workArea = default(PixelRect);

        var hMonitor = MonitorFromWindow(trayHwnd, MonitorDefaultToPrimary);
        if (hMonitor != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                monitorBounds = ToPixelRect(mi.rcMonitor);
                workArea = ToPixelRect(mi.rcWork);
            }
        }

        var hasTaskbarRect = GetWindowRect(trayHwnd, out var rawTaskbarRect);
        var taskbarRect = hasTaskbarRect ? ToPixelRect(rawTaskbarRect) : default;

        var edge = DetectTaskbarEdge(trayHwnd, taskbarRect, monitorBounds);
        var isVisible = IsWindowVisible(trayHwnd) && IsTaskbarVisiblyOnScreen(taskbarRect, monitorBounds, edge);

        var notifyHwnd = FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        var trayNotifyRect = notifyHwnd != IntPtr.Zero && GetWindowRect(notifyHwnd, out var rawNotifyRect)
            ? ToPixelRect(rawNotifyRect)
            : default;

        var isFullscreen = IsFullscreenOnPrimaryMonitor(trayHwnd, monitorBounds);
        var siblings = isVisible && !isFullscreen
            ? DetectSiblingWidgets(trayHwnd, taskbarRect, trayNotifyRect, edge, ownWidgetHwnd, ownFlyoutHwnd)
            : [];

        return new TaskbarLayoutSnapshot(
            IsTaskbarVisible: isVisible,
            IsFullscreenOccluded: isFullscreen,
            Edge: edge,
            PrimaryMonitorBounds: monitorBounds,
            PrimaryWorkArea: workArea,
            TaskbarRect: taskbarRect,
            TrayNotifyRect: trayNotifyRect,
            SiblingWidgetRects: siblings,
            DpiScale: dpiScale);
    }

    public bool IsTaskbarLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            var value = key?.GetValue("SystemUsesLightTheme");
            return value is int intVal && intVal == 1;
        }
        catch
        {
            return false;
        }
    }

    public bool IsWindowAboveTaskbar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero)
        {
            return true;
        }

        var cursor = GetWindow(trayHwnd, GwHwndPrev);
        for (var steps = 0; steps < MaxZOrderWalkSteps && cursor != IntPtr.Zero; steps++)
        {
            if (cursor == hwnd)
            {
                return true;
            }

            cursor = GetWindow(cursor, GwHwndPrev);
        }

        return false;
    }

    public void EnsureTopmostNoActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public void SetWindowPhysicalBoundsNoActivate(IntPtr hwnd, PixelRect bounds, bool promoteTopmost)
    {
        if (hwnd == IntPtr.Zero || bounds.IsEmpty)
        {
            return;
        }

        var flags = SwpNoActivate | (promoteTopmost ? 0u : SwpNoZOrder);
        SetWindowPos(hwnd, HwndTopMost, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
    }

    public void SetWindowPhysicalPositionNoActivate(IntPtr hwnd, int xPx, int yPx)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    public void ApplyNoActivateToolWindowStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle |= WsExToolWindow | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle));
    }

    public void BringToForeground(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            SetForegroundWindow(hwnd);
        }
    }

    public PixelRect GetWindowPixelRect(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var rect)
            ? ToPixelRect(rect)
            : default;

    public (int X, int Y) GetCursorScreenPoint() =>
        GetCursorPos(out var pt) ? (pt.X, pt.Y) : (int.MinValue, int.MinValue);

    public uint RegisterTaskbarCreatedMessage() => RegisterWindowMessage("TaskbarCreated");

    private static double QueryDpiScale(IntPtr hwnd, double fallback)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            if (dpi >= 96)
            {
                return dpi / 96.0;
            }
        }
        catch
        {
            // Fall back to WPF composition DPI
        }

        return fallback > 0.1 ? fallback : 1.0;
    }

    private static TaskbarEdge DetectTaskbarEdge(IntPtr trayHwnd, PixelRect taskbarRect, PixelRect monitorBounds)
    {
        var data = new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            hWnd = trayHwnd
        };

        if (SHAppBarMessage(AbmGetTaskbarPos, ref data) != IntPtr.Zero)
        {
            return data.uEdge switch
            {
                0 => TaskbarEdge.Left,
                1 => TaskbarEdge.Top,
                2 => TaskbarEdge.Right,
                _ => TaskbarEdge.Bottom
            };
        }

        if (!taskbarRect.IsEmpty && !monitorBounds.IsEmpty)
        {
            if (taskbarRect.Height > taskbarRect.Width)
            {
                return taskbarRect.Left <= monitorBounds.Left + (monitorBounds.Width / 2)
                    ? TaskbarEdge.Left
                    : TaskbarEdge.Right;
            }

            return taskbarRect.Top <= monitorBounds.Top + (monitorBounds.Height / 2)
                ? TaskbarEdge.Top
                : TaskbarEdge.Bottom;
        }

        return TaskbarEdge.Bottom;
    }

    private static bool IsTaskbarVisiblyOnScreen(PixelRect taskbarRect, PixelRect monitorBounds, TaskbarEdge edge)
    {
        if (taskbarRect.IsEmpty)
        {
            return false;
        }

        if (monitorBounds.IsEmpty)
        {
            return true;
        }

        var interLeft = Math.Max(taskbarRect.Left, monitorBounds.Left);
        var interTop = Math.Max(taskbarRect.Top, monitorBounds.Top);
        var interRight = Math.Min(taskbarRect.Right, monitorBounds.Right);
        var interBottom = Math.Min(taskbarRect.Bottom, monitorBounds.Bottom);

        if (interRight <= interLeft || interBottom <= interTop)
        {
            return false;
        }

        var visibleThickness = edge is TaskbarEdge.Bottom or TaskbarEdge.Top
            ? interBottom - interTop
            : interRight - interLeft;

        return visibleThickness >= MinVisibleTaskbarThicknessPx;
    }

    private static bool IsFullscreenOnPrimaryMonitor(IntPtr trayHwnd, PixelRect monitorBounds)
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state == QunsRunningD3dFullScreen)
        {
            return true;
        }

        if (monitorBounds.IsEmpty)
        {
            return false;
        }

        var fgHwnd = GetForegroundWindow();
        if (fgHwnd != IntPtr.Zero && IsWindowVisible(fgHwnd))
        {
            GetWindowThreadProcessId(fgHwnd, out var fgPid);
            if (fgPid != Environment.ProcessId)
            {
                var fgClassName = GetWindowClassName(fgHwnd);
                if (IsTaskSwitcherClass(fgClassName) && HasVisibleFullscreenWindowOnMonitor(monitorBounds))
                {
                    return true;
                }

                if (!IsFullscreenExemptClass(fgClassName)
                    && !IsTaskSwitcherClass(fgClassName)
                    && GetWindowRect(fgHwnd, out var fgRect)
                    && CoversMonitor(fgRect, monitorBounds))
                {
                    return true;
                }
            }
        }

        return HasFullscreenWindowAboveTaskbar(trayHwnd, monitorBounds);
    }

    private static bool HasVisibleFullscreenWindowOnMonitor(PixelRect monitorBounds)
    {
        var ownPid = (uint)Environment.ProcessId;
        var found = false;

        EnumWindows((hwnd, _) =>
        {
            if (IsFullscreenCandidateWindow(hwnd, ownPid, monitorBounds))
            {
                found = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static bool HasFullscreenWindowAboveTaskbar(IntPtr trayHwnd, PixelRect monitorBounds)
    {
        if (trayHwnd == IntPtr.Zero)
        {
            return false;
        }

        var ownPid = (uint)Environment.ProcessId;
        var cursor = GetWindow(trayHwnd, GwHwndPrev);
        for (var steps = 0; steps < MaxZOrderWalkSteps && cursor != IntPtr.Zero; steps++)
        {
            if (IsFullscreenCandidateWindow(cursor, ownPid, monitorBounds))
            {
                return true;
            }

            cursor = GetWindow(cursor, GwHwndPrev);
        }

        return false;
    }

    private static bool IsFullscreenCandidateWindow(IntPtr hwnd, uint ownPid, PixelRect monitorBounds)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
        {
            return false;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == ownPid)
        {
            return false;
        }

        if (IsWindowCloaked(hwnd))
        {
            return false;
        }

        var className = GetWindowClassName(hwnd);
        if (IsFullscreenExemptClass(className) || IsTaskSwitcherClass(className))
        {
            return false;
        }

        return GetWindowRect(hwnd, out var rect) && CoversMonitor(rect, monitorBounds);
    }

    private static bool CoversMonitor(RECT rect, PixelRect monitorBounds) =>
        rect.Left <= monitorBounds.Left
        && rect.Top <= monitorBounds.Top
        && rect.Right >= monitorBounds.Right
        && rect.Bottom >= monitorBounds.Bottom;

    private static List<PixelRect> DetectSiblingWidgets(
        IntPtr trayHwnd,
        PixelRect taskbarRect,
        PixelRect trayNotifyRect,
        TaskbarEdge edge,
        IntPtr ownWidgetHwnd,
        IntPtr ownFlyoutHwnd)
    {
        var siblings = new List<PixelRect>();
        if (taskbarRect.IsEmpty)
        {
            return siblings;
        }

        var ownPid = (uint)Environment.ProcessId;
        var isHorizontal = edge is TaskbarEdge.Bottom or TaskbarEdge.Top;
        var taskbarThickness = isHorizontal ? taskbarRect.Height : taskbarRect.Width;
        var taskbarLength = isHorizontal ? taskbarRect.Width : taskbarRect.Height;
        var maxWidgetLength = (int)(taskbarLength * 0.45);
        var seen = new HashSet<IntPtr>();

        void InspectCandidate(IntPtr hwnd)
        {
            if (!seen.Add(hwnd) || hwnd == ownWidgetHwnd || hwnd == ownFlyoutHwnd || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return;
            }

            var rootHwnd = GetAncestor(hwnd, GaRoot);
            if (!IsAllowedSiblingRoot(hwnd, rootHwnd, trayHwnd))
            {
                return;
            }

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == ownPid)
            {
                return;
            }

            if (IsWindowCloaked(hwnd))
            {
                return;
            }

            var className = GetWindowClassName(hwnd);
            if (IgnoredSiblingWindowClasses.Contains(className))
            {
                return;
            }

            if (!GetWindowRect(hwnd, out var rawRect))
            {
                return;
            }

            var rect = ToPixelRect(rawRect);
            if (rect.IsEmpty || !rect.IntersectsWith(taskbarRect) || !IsWithinTaskbarBand(rect, taskbarRect, edge))
            {
                return;
            }

            if (isHorizontal)
            {
                if (rect.Height > taskbarThickness + 16 || rect.Width <= 8 || rect.Width > maxWidgetLength)
                {
                    return;
                }

                // Candidate must begin to the left of TrayNotifyWnd (allows slight shadow/padding overlap on right)
                if (!trayNotifyRect.IsEmpty && rect.Left >= trayNotifyRect.Left)
                {
                    return;
                }
            }
            else
            {
                if (rect.Width > taskbarThickness + 16 || rect.Height <= 8 || rect.Height > maxWidgetLength)
                {
                    return;
                }

                if (!trayNotifyRect.IsEmpty && rect.Top >= trayNotifyRect.Top)
                {
                    return;
                }
            }

            siblings.Add(rect);
        }

        EnumWindows((hwnd, _) =>
        {
            InspectCandidate(hwnd);
            return true;
        }, IntPtr.Zero);

        if (trayHwnd != IntPtr.Zero)
        {
            EnumChildWindows(trayHwnd, (hwnd, _) =>
            {
                InspectCandidate(hwnd);
                return true;
            }, IntPtr.Zero);
        }

        // On Windows 11, some taskbar-parented third-party widgets are skipped by EnumChildWindows(Shell_TrayWnd)
        // when the taskbar is elevated over a fullscreen app; walking desktop children filtered by GA_ROOT catches them.
        var desktopHwnd = GetDesktopWindow();
        if (desktopHwnd != IntPtr.Zero)
        {
            EnumChildWindows(desktopHwnd, (hwnd, _) =>
            {
                InspectCandidate(hwnd);
                return true;
            }, IntPtr.Zero);
        }

        return siblings;
    }

    private static bool IsWindowCloaked(IntPtr hwnd)
    {
        try
        {
            return DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : string.Empty;
    }

    private static PixelRect ToPixelRect(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
