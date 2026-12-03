# DeskOSD-Lite Design Document

Date: 2026-12-03
Status: Ready for approval

## 1. Intent and Why

`DeskOSD-Lite` is a standalone, lightweight Windows 10/11 utility (separate GitHub repository from `DeskOSD`) built for one daily job: instant hardware **Brightness** (VCP `0x10`) and **Contrast** (VCP `0x12`) adjustments on external monitors over DDC/CI without opening a full control window or touching physical bezel buttons.

Unlike traditional system-tray utilities that hide inside or to the right of the notification overflow chevron (`^`), `DeskOSD-Lite` places a clean monitor icon directly on the taskbar **to the left of the `^` chevron**. Clicking it opens a compact Windows 11 Fluent flyout anchored directly above the icon, giving immediate live slider control.

All UI strings, error messages, code comments, documentation, and repository metadata are strictly in **English**.

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Direct taskbar monitor icon (icon-only):** A crisp monitor icon (no percentage text) docked immediately to the left of the taskbar notification area (`^` chevron), matching the Windows taskbar theme (light icon on dark taskbar, dark icon on light taskbar) with a subtle Fluent hover highlight.
- **Universal taskbar compatibility:** Works cleanly across Windows 10/11 setups (bottom, top, left, or right taskbar), DPI scales, Explorer restarts, auto-hide taskbars, fullscreen apps/games, and alongside other third-party taskbar overlay widgets (e.g., mouse battery or network-speed widgets) without overlapping.
- **Anchored compact flyout:** Opens centered directly adjacent to the clicked taskbar icon (above on bottom taskbar, below on top taskbar, beside on vertical taskbar; clamped inside the primary work area) and dismisses on outside click, `Esc`, or clicking the taskbar icon again.
- **Instant Brightness & Contrast control:** Reads and writes VCP `0x10` (Brightness) and `0x12` (Contrast) directly via `dxva2.dll` using a serialized per-monitor I²C queue with slider coalescing — skipping full MCCS capabilities parsing so startup and flyout opens are fast.
- **Compact multi-monitor layout:** Displays a plain monitor title when 1 monitor is connected, and a compact monitor selector `ComboBox` at the top when 2+ monitors are connected, keeping the flyout at a constant 2-slider height.
- **Right-click context menu on the taskbar icon:** `Refresh Monitors`, `Start with Windows` (toggleable, off by default), `Reset Icon Position`, and `Exit`.
- **Single-instance & coexistence:** Launching a second `DeskOSD-Lite` instance toggles/shows the flyout instead of spawning a duplicate icon. Uses its own mutex/pipe names so it can run alongside full `DeskOSD` without conflict.
- **Standalone repository:** Self-contained codebase in its own folder (`E:\Projects\DeskOSD-Lite`) and published to its own new GitHub repository (`DeskOSD-Lite`).

### Non-Goals
- Full MCCS capabilities parsing, vendor preset databases, Color/Input/Audio/Advanced tabs, Raw VCP developer tools, EEPROM `SaveCurrentSettings` button, or global hotkeys (those remain in full `DeskOSD`).
- Software brightness/gamma overlay dimming for built-in laptop eDP panels that lack DDC/CI.
- Modifying `explorer.exe` via DLL injection, Windhawk mods, or `SetParent` embedding into Windows 11 XAML taskbar internals.
- Duplicating the widget on secondary-monitor taskbars (lives on the primary taskbar beside the primary notification area).

### Anti-Goals
- Never flood monitor I²C hardware with unthrottled synchronous slider writes (risks monitor firmware lockups).
- Never steal window focus when rendering/repositioning the taskbar widget, and never appear in Alt+Tab or taskbar app buttons.
- Never remain floating on top of fullscreen games/videos or linger when the taskbar is auto-hidden.
- Never expose non-English text anywhere in the app or repository.

## 3. Constraints

- **Platform:** Windows 10 / Windows 11 (x64), specifically compatible with Windows 11 24H2–26H2 XAML taskbar.
- **Tech Stack *(assistant's call)*:** `.NET 9` (`net9.0-windows`), WPF with native Fluent `ThemeMode="System"`, `PerMonitorV2` high-DPI awareness, single-file `win-x64` publishable. Reuses the proven `dxva2.dll` / `QueryDisplayConfig` / `MonitorCommandQueue` architecture from `DeskOSD`.
- **Hardware:** External monitors with DDC/CI enabled. Displays that do not respond to DDC/CI degrade gracefully with a short English notice and a `Retry` button.
- **Local Storage:** `%LocalAppData%\DeskOSD-Lite\settings.json` for persisted user state (selected monitor ID, manual taskbar axis offset). `Start with Windows` managed via `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`DeskOSD-Lite`), off by default.

## 4. Approaches Considered

| Approach | Summary | Tradeoffs | Decision |
|---|---|---|---|
| **A. Smart Topmost Overlay Widget** | Frameless, transparent `WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE` topmost WPF window anchored immediately before `TrayNotifyWnd` using pure Win32 `GetWindowRect`, with fullscreen/auto-hide suppression, sibling taskbar-widget avoidance, optional `Shift+Drag` position adjustment, and `TaskbarCreated` recovery. | Zero `explorer.exe` crash risk; no elevation needed; no COM/UI Automation threading overhead; works reliably on Windows 11 24H2–26H2 XAML taskbar; handles other taskbar widgets universally. Requires lightweight position/z-order synchronization (~400ms timer + system events). | **Chosen** — Only reliable way to sit to the left of `^` on Windows 11 26H2 without injecting into Explorer. |
| **B. `SetParent` into `Shell_TrayWnd`** | Reparent widget HWND as a child of `Shell_TrayWnd` (legacy Windows 10 technique). | Frequently breaks on Windows 11 24H2–26H2 XAML `DesktopWindowContentBridge` (clipped behind XAML composition, broken input/DPI, or Explorer restart loops). | **Rejected** — Fragile on modern Windows 11. |
| **C. Standard `NotifyIcon` Tray Icon** | Standard Windows system tray icon (`Shell_NotifyIcon`). | Rock-solid native integration, but icons live inside or to the *right* of `^`, never to the left. | **Rejected** — Violates the required visual placement to the left of `^`. |

## 5. Architecture & Detailed Design

### 5.1 Repository Layout (`E:\Projects\DeskOSD-Lite`)

```text
DeskOSD-Lite/
├── DeskOSD.Lite.sln
├── README.md
├── .gitignore
├── assets/
│   └── deskosd-lite-icon.png
├── docs/
│   └── superpowers/specs/
├── src/
│   ├── DeskOSD.Lite.Core/
│   │   ├── Models/
│   │   │   ├── LiteSettings.cs
│   │   │   ├── MonitorBrightnessContrast.cs
│   │   │   ├── MonitorInfo.cs
│   │   │   └── VcpReadResult.cs
│   │   ├── Native/
│   │   │   ├── IDdcBackend.cs
│   │   │   ├── NativeMethods.cs
│   │   │   ├── PhysicalMonitorHandle.cs
│   │   │   └── Win32DdcBackend.cs
│   │   └── Services/
│   │       ├── DdcLiteMonitorService.cs
│   │       ├── ILiteMonitorService.cs
│   │       ├── ISettingsStore.cs
│   │       ├── IStartupService.cs
│   │       ├── JsonSettingsStore.cs
│   │       ├── MonitorCommandQueue.cs
│   │       └── RegistryStartupService.cs
│   └── DeskOSD.Lite.App/
│       ├── Assets/
│       │   └── deskosd-lite.ico
│       ├── Helpers/
│       │   ├── ObservableObject.cs
│       │   └── RelayCommand.cs
│       ├── Services/
│       │   ├── ITaskbarAnchorService.cs
│       │   ├── SingleInstanceService.cs
│       │   ├── TaskbarPositionCalculator.cs
│       │   └── Win32TaskbarAnchorService.cs
│       ├── ViewModels/
│       │   └── FlyoutViewModel.cs
│       ├── Views/
│       │   ├── FlyoutWindow.xaml(.cs)
│       │   └── TaskbarWidgetWindow.xaml(.cs)
│       ├── App.xaml(.cs)
│       └── app.manifest
└── tests/
    └── DeskOSD.Lite.Tests/
```

### 5.2 DDC/CI Core (`DeskOSD.Lite.Core`)

- **Monitor discovery *(assistant's call — matches `DeskOSD`)*:** Enumerates all active monitors returned by `EnumDisplayMonitors` + `GetPhysicalMonitorsFromHMONITOR`, resolves friendly EDID names via `QueryDisplayConfig`, and appends `#1`, `#2` for identical models. Initial selection restores `LiteSettings.SelectedMonitorId` if present, otherwise picks the primary monitor (or first monitor) without extra startup I²C probing across unselected displays.
- **Direct VCP reads (no capabilities string query):** For the selected monitor, `ReadBrightnessContrastAsync(monitorId)` enqueues two reads on that monitor's `MonitorCommandQueue`:
  - `0x10` (Brightness / Luminance)
  - `0x12` (Contrast)
  - Returns per-feature availability, current value, and max value (defaulting max to `100` only if hardware reports `0`).
  - If both reads fail, marks the monitor as DDC/CI unavailable with a clear English guidance message.
- **Instant coalesced writes:** `SetBrightnessAsync` (`0x10`) and `SetContrastAsync` (`0x12`) use `MonitorCommandQueue.EnqueueCoalescedWriteAsync` with 40ms per-monitor I²C pacing and up to 2 transient retries. Rapid slider drags collapse intermediate values so hardware updates smoothly and always lands on the final value.

### 5.3 Taskbar Widget & Universal Positioning (`TaskbarWidgetWindow` + `Win32TaskbarAnchorService`)

- **Window flags:** `WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`, `ShowInTaskbar="False"`, `Topmost="True"`, `ResizeMode="NoResize"`, plus Win32 extended styles `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` set on `SourceInitialized`.
- **Visual design:**
  - Compact hit target: `32 × 36` DIPs on horizontal taskbars (`36 × 32` DIPs on vertical taskbars), centered on the cross-axis inside the taskbar thickness and clamped if taskbar thickness is smaller.
  - Crisp vector monitor icon (`16 × 16` DIPs `Path`) with clean thin Fluent stroke.
  - Taskbar theme awareness: reads `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme` (re-checked on `SystemEvents.UserPreferenceChanged`) so the icon is white (`#FFFFFF`) on dark taskbars and dark charcoal (`#1A1A1A`) on light taskbars, independent of app theme.
  - Hover / flyout-open state renders a subtle rounded Fluent highlight pill (`CornerRadius="4"`).
- **Pure Win32 anchoring & axis-aware geometry *(assistant's call — avoids COM/UIA overhead and supports all 4 taskbar edges)*:**
  1. Queries `Shell_TrayWnd` rect, `TrayNotifyWnd` rect, taskbar edge (`Bottom`, `Top`, `Left`, `Right` via `SHAppBarMessage(ABM_GETTASKBARPOS)` with rect fallback), and primary monitor bounds + work area using pure Win32 calls (no UI Automation dependency).
  2. Visibility check: hides the widget if `Shell_TrayWnd` is missing/invisible, if an auto-hide taskbar is currently collapsed off-screen (visible intersection thickness `< 12px`), or if a fullscreen application is active on the primary monitor (`SHQueryUserNotificationState` is `QUNS_BUSY` / `QUNS_RUNNING_D3D_FULL_SCREEN`, or foreground window is non-desktop/non-shell and covers the entire primary monitor bounds).
  3. Anchor boundary: uses `TrayNotifyWnd.Left` for horizontal taskbars (`Bottom`/`Top`) or `TrayNotifyWnd.Top` for vertical taskbars (`Left`/`Right`). Because `TrayNotifyWnd` always wraps the notification area from its leading edge (the `^` chevron when present, or the first tray icon when no chevron exists), this works consistently whether or not hidden icons exist. If `TrayNotifyWnd` is unavailable, falls back to the trailing edge of the taskbar minus a safe default tray width.
  4. **Universal sibling-widget avoidance:** Enumerates visible top-level windows (`EnumWindows`) excluding own process, `Shell_TrayWnd`, `Progman`, `WorkerW`, and DWM-cloaked windows (`DWMWA_CLOAKED != 0`). Any remaining visible window lying inside the taskbar strip (`crossAxisSize <= taskbarThickness + 12px`) and within the zone preceding `TrayNotifyWnd` (`mainAxisSize <= 45%` of taskbar length) is treated as an existing taskbar overlay widget (e.g., a third-party mouse battery or network-speed widget). Starting from the anchor edge, while the proposed widget rect overlaps any sibling widget, shift the widget before `sibling.Start - 4 DIPs` iteratively until clear.
  5. Applies optional persisted `ManualOffset` (in DIPs along the taskbar's primary axis, default `0`) and clamps inside the primary taskbar bounds.
  6. Supports **manual adjustment:** `Shift + Left Drag` slides the icon along the taskbar's primary axis and saves `ManualOffset` on release; right-click `Reset Icon Position` resets `ManualOffset` to `0`.
  7. **Z-order resilience:** Periodically (~400ms) and on `WM_DISPLAYCHANGE` / `TaskbarCreated` / taskbar activation, re-checks visibility/position and calls `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE)` when needed so clicking the taskbar never buries the widget.
- **Click & toggle behavior:**
  - Left click toggles `FlyoutWindow`. Records `FlyoutWindow.Deactivated` timestamp and checks cursor hit-test against the widget rect (suppressing reopen for ~250ms when the click that deactivated the flyout landed on the widget itself).
  - Right click opens a native Fluent `ContextMenu`:
    - `Refresh Monitors`
    - `Start with Windows` (checkable)
    - `Reset Icon Position`
    - Separator
    - `Exit`

### 5.4 Flyout Window (`FlyoutWindow` + `FlyoutViewModel`)

```text
┌─────────────────────────────────────┐
│ LG UltraGear [▾]               [↻]  │  (Plain title when 1 monitor)
│                                     │
│ ☀  Brightness                   75  │
│ ━━━━━━━━━━━━━━●━━━━━━━━━━━━━━━━━━━  │
│                                     │
│ ◐  Contrast                     50  │
│ ━━━━━━━━━━●━━━━━━━━━━━━━━━━━━━━━━━  │
└─────────────────────────────────────┘
```

- **Size & Chrome:** `Width="312"`, `SizeToContent="Height"`, `WindowStyle="None"`, `AllowsTransparency="True"`, `ShowInTaskbar="False"`, `Topmost="True"`. Fluent card with `CornerRadius="8"`, `1px` subtle border, soft elevation shadow, automatic Windows Light/Dark theme (`ThemeMode="System"`).
- **Anchor positioning:**
  - Bottom taskbar: centered horizontally over the widget (`widgetCenterX - flyoutWidth / 2`), positioned `8` DIPs above `taskbarRect.Top`, clamped to `[workArea.Left + 8, workArea.Right - flyoutWidth - 8]`.
  - Top taskbar: centered horizontally over the widget, `8` DIPs below `taskbarRect.Bottom`, horizontally clamped.
  - Left / Right taskbar: centered vertically over the widget, `8` DIPs beside the taskbar inner edge, vertically clamped to primary work area.
- **Live slider interaction:**
  - Dragging Brightness or Contrast updates the displayed number immediately and schedules a short debounced write (~35–40ms) into `MonitorCommandQueue.EnqueueCoalescedWriteAsync`, flushing immediately on `Thumb.DragCompleted`, `PreviewMouseLeftButtonUp`, or `PreviewKeyUp`.
  - On hardware write failure, reverts the slider to the last confirmed value and displays a subtle one-line status hint inside the flyout.
  - Opening the flyout renders cached values immediately (no blank flash) and triggers an async hardware refresh of `0x10` & `0x12` so external OSD changes stay in sync.
- **Empty, partial, and unsupported DDC/CI states *(assistant's call)*:**
  - **0 monitors enumerated (e.g., RDP/headless):** Displays `"No monitors detected."` and a `Retry` button.
  - **Partial DDC/CI support:** If only one of Brightness/Contrast is readable, the readable slider stays active and the other is disabled with an `Unavailable` label.
  - **DDC/CI unsupported (neither `0x10` nor `0x12` responds):** Sliders are replaced by a compact English notice (`"This display did not respond to DDC/CI. Ensure DDC/CI is enabled in your monitor's OSD menu (built-in laptop panels do not support DDC/CI)."`) and a `Retry` button.
- **Dismissal:** Hides (without exiting) on `Deactivated`, `Esc` key, or clicking the taskbar widget again.

### 5.5 Startup, Single Instance, and Hotplug

- **Single Instance:** `Local\DeskOSD_Lite_SingleInstance_Mutex_v1` + `DeskOSD_Lite_SingleInstance_Pipe_v1`. Secondary launch signals `"TOGGLE"` over named pipe and exits immediately.
- **Monitor Hotplug:** Subscribes to `SystemEvents.DisplaySettingsChanged` (debounced 500ms) to re-enumerate monitors, preserve the previously selected monitor ID if still connected, and re-anchor the taskbar widget.
- **Start with Windows:** `RegistryStartupService` writes/removes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DeskOSD-Lite` pointing to the running executable (`Environment.ProcessPath`).

## 6. Left to the Builder

- Exact XAML Fluent brush resource names, font sizes, margins, and optional subtle (<100ms) opacity entrance transition for the flyout.
- Exact Win32 `TaskbarCreated` `HwndSource` hook wiring and timer interval tuning (target `<0.1%` idle CPU).
- Unit test fixtures and mocks inside `DeskOSD.Lite.Tests`.
- Icon artwork (`deskosd-lite.ico` and `assets/deskosd-lite-icon.png`) consistent with `DeskOSD`'s minimalist monitor aesthetic.
- Creating and pushing the new standalone GitHub repository `DeskOSD-Lite` after local build, tests, and user verification succeed.
