# USB Switchboard

A lightweight Windows WPF utility for toggling, renaming, hiding, reordering, and filtering USB devices grouped by USB host controller.

## Features

- **Native PnP Enumeration (No WMI):** Uses `CfgMgr32`, `SetupAPI`, and `HidD_GetProductString` directly to list USB devices with real product names, port numbers, VID/PID, and host controller grouping.
- **One-Click Enable / Disable:** Toggle connected USB devices asynchronously via `DIF_PROPERTYCHANGE` without freezing the UI. Detects when Windows requires a restart or when another app holds the device open.
- **Safety Protections:** Blocks disabling critical devices (host controllers and root hubs) and always warns before disabling keyboards or mice — including composite USB devices whose child interfaces are input devices.
- **Thoughtful Dark UI & Instant Filtering:** Search by custom name, Windows name, VID/PID, port number, or host controller in real time. Toggle visibility of disconnected/stale and hidden devices without re-enumerating hardware.
- **Custom Names, Hiding & Reordering:** Persists custom device names, hidden devices, preferences, and custom ordering in `%AppData%\UsbSwitchboard\config.json` with atomic writes and `.bak` recovery on parse errors. Device identity prefers `VID+PID+Serial` so names survive port moves.
- **Hot-Plug Auto-Refresh:** Listens for `WM_DEVICECHANGE` with debouncing to update automatically when devices are plugged in or removed.

## Requirements

- Windows 10 or Windows 11 (x64)
- **Administrator privileges** are required to enable or disable devices (the app manifest requests elevation).
- Standalone Release download bundles the .NET 8 runtime. To build from source, install the **.NET 8 SDK** (or newer).

## Build, Test & Publish

```powershell
# Build
dotnet build UsbSwitchboard.slnx -c Release

# Run unit tests
dotnet test UsbSwitchboard.slnx -c Release

# Publish standalone self-contained single-file exe (win-x64)
dotnet publish src/UsbSwitchboard.App/UsbSwitchboard.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```
