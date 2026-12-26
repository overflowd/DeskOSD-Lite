<p align="center">
  <img src="assets/deskosd-lite-icon.png" width="128" height="128" alt="DeskOSD-Lite Icon" />
</p>

<h1 align="center">DeskOSD-Lite</h1>

<p align="center">
  <strong>Instant hardware Brightness &amp; Contrast control directly from your Windows taskbar — no bezel buttons, no clutter.</strong>
</p>

<p align="center">
  <a href="https://github.com/overflowd/DeskOSD-Lite/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/overflowd/DeskOSD-Lite/ci.yml?branch=main&label=CI&style=flat-square" alt="CI" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-222222?style=flat-square&logo=windows" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/.NET-9.0%20WPF-444444?style=flat-square&logo=dotnet" alt=".NET 9 WPF" />
  <img src="https://img.shields.io/badge/Protocol-DDC%2FCI%20(0x10%20%2F%200x12)-666666?style=flat-square" alt="DDC/CI 0x10 / 0x12" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-333333?style=flat-square" alt="MIT License" /></a>
</p>

---

## Overview

**DeskOSD-Lite** is the ultra-focused companion to [DeskOSD](https://github.com/overflowd/DeskOSD). It installs cleanly as a lightweight Windows taskbar widget — placing a monitor icon immediately to the left of the system tray overflow chevron (`^`) — and opens a compact Windows 11 Fluent flyout directly above the icon for live **Brightness** (`0x10`) and **Contrast** (`0x12`) adjustments over **DDC/CI** (`dxva2.dll`).

Looking for full monitor OSD controls (color temperature, input switching, presets, raw VCP developer tools)? Use the full [DeskOSD](https://github.com/overflowd/DeskOSD) app — both can run side-by-side without conflict.

## Features

- **Direct Taskbar Monitor Icon** — Docks cleanly to the left of the notification chevron (`^`) without modifying `explorer.exe`. Automatically adapts its icon color to your Windows Light/Dark taskbar theme.
- **Anchored Fluent Flyout** — Opens centered directly above the taskbar icon (never in the center of your screen) and dismisses immediately on outside click, `Esc`, or clicking the icon again.
- **Instant Live Sliders** — Skips full MCCS capability queries at launch and talks directly to VCP `0x10` (Brightness) and `0x12` (Contrast) through a serialized per-monitor I²C queue with write coalescing, keeping adjustments responsive while protecting monitor firmware.
- **Universal Taskbar Positioning**
  - Supports all four taskbar edges (Bottom, Top, Left, Right) and Per-Monitor V2 DPI scaling.
  - Automatically avoids overlapping other third-party taskbar overlay widgets (such as mouse battery or network speed monitors).
  - Supports **`Shift + Drag`** along the taskbar to fine-tune placement (persisted automatically; right-click **Reset Icon Position** to revert).
  - Automatically hides during fullscreen games/videos and when the taskbar auto-hides, and recovers seamlessly after `explorer.exe` restarts.
- **Compact Multi-Monitor Selector** — Shows a clean monitor title for single-display setups and switches to a compact dropdown selector when 2+ monitors are connected, keeping the flyout height minimal.
- **Right-Click Context Menu** — Quick access to **Refresh Monitors**, **Start with Windows** (off by default), **Reset Icon Position**, **Check for Updates** (downloads and installs the latest GitHub Release directly), and **Exit**.

## Installation

Download the latest **`DeskOSD-Lite-Setup.exe`** from [GitHub Releases](https://github.com/overflowd/DeskOSD-Lite/releases) and run the installer:

- Installs per-user with no admin elevation required (includes a clean uninstaller in Windows Apps).
- Optional checkbox to start automatically with Windows.
- Self-contained — no separate .NET runtime download required.

## Requirements

- Windows 10 or Windows 11 (x64)
- External monitor with **DDC/CI enabled** in its on-screen menu
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) and [Inno Setup 6](https://jrsoftware.org/isinfo.php) (only if building from source)

> **Note:** Built-in laptop panels (eDP) typically do not expose DDC/CI.

## Building from Source

```powershell
# Clone the repository
git clone https://github.com/overflowd/DeskOSD-Lite.git
cd DeskOSD-Lite

# Run unit tests
dotnet test DeskOSD.Lite.sln -c Release

# Launch directly
dotnet run --project src/DeskOSD.Lite.App/DeskOSD.Lite.App.csproj -c Release

# Build the Windows Setup installer (requires Inno Setup 6)
.\installer\build-setup.ps1 -Version 1.0.0
```

## Architecture

```text
DeskOSD-Lite/
├── DeskOSD.Lite.sln
├── assets/
│   └── deskosd-lite-icon.png
├── installer/
│   ├── DeskOSD-Lite.iss           # Inno Setup 6 Windows installer script
│   └── build-setup.ps1            # Local publish + Setup builder script
├── src/
│   ├── DeskOSD.Lite.Core/         # Win32 dxva2/QueryDisplayConfig P/Invoke, serialized I2C queue, settings & startup
│   └── DeskOSD.Lite.App/          # .NET 9 WPF Fluent flyout, universal taskbar anchor calculator & widget window
└── tests/
    └── DeskOSD.Lite.Tests/        # xUnit tests for DDC/CI queue/service, 4-edge geometry, ViewModel & toggle guard
```

Settings are stored locally at `%LocalAppData%\DeskOSD-Lite\settings.json`.

## License

This project is licensed under the [MIT License](LICENSE).
