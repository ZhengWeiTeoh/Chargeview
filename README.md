# Chargeview

A compact Windows tray app for Rapoo VT3 V2 and WOBKEY Crush80 battery status.

Version 2.1 uses C#, WinForms, Windows HID APIs, and the Windows Bluetooth API. The executable uses the .NET Framework installed with Windows 10 and Windows 11. Python is unnecessary. The release executable is approximately 184 KiB, with no bundled runtime or third-party packages.

## Run

Download `Chargeview.Native.exe` from Releases and open it. When building from source, the executable is written to `dist/Chargeview.Native.exe`.

- Left-click the tray icon to open the two device cards.
- Right-click for refresh, settings, and exit.
- Hover for device names, battery percentages, and estimates.
- Close the popup to keep monitoring in the tray.
- Enable **Start with Windows** in Settings for a per-user sign-in task. Windows Task Manager can disable its Startup folder entry.

Version 2 has its own startup entry, single-instance lock, and preferences folder. When switching from the Python version, turn off its **Start with Windows** setting and exit it, then enable startup in version 2.

## Features

- Independent mouse and keyboard battery fills in one tray icon.
- Green at 60–100%, yellow at 30–59%, red below 30%, blue while charging.
- Crush80 Bluetooth connection checks without starting PowerShell.
- Disconnected keyboard percentages are hidden.
- Rapoo onboard DPI slot, X/Y DPI, and polling rate. Onboard settings refresh while the device panel is open.
- Rapoo Web Hub link.
- Refresh intervals of 30 seconds, 1 minute, 2 minutes, 5 minutes, or 10 minutes.
- Battery runtime and charging estimates, learned from observed readings.
- Independent mouse and keyboard refresh, with bounded concurrent reads and failure backoff.
- Set separate mouse and keyboard low-battery warnings in Settings. Each defaults to 20% and can be set to Off or 5–50% in five-point steps. A warning rearms after charging or recovery to more than five points above its threshold.
- Charging-to-full notifications when charging status is known.
- Cached Rapoo interfaces reduce repeated HID enumeration. Windows device changes, resume, and manual refresh invalidate the cache.
- Notification and fullscreen quiet-mode switches in Settings. Deferred alerts are checked against the latest known device state.
- Bluetooth/device-change and Windows-resume refresh, in addition to the selected interval.
- Reuses compatible battery history from the Python version on its first run. It stores its own preferences and learned rates under `%LOCALAPPDATA%\ChargeviewNative`.
- HID interface inventory and read-only Feature Report inspection.

## Compatibility

| Device | Connection | Hardware verification |
| --- | --- | --- |
| Rapoo VT3 V2 | 2.4 GHz receiver | Battery, active DPI slot, X/Y DPI, and polling rate verified. |
| WOBKEY Crush80 | Bluetooth LE | Connected battery percentage and disconnected behavior verified. |

The Crush80 battery query over its 2.4 GHz receiver remains unverified.

HID diagnostics list device interfaces and read selected Feature Reports. Sending arbitrary test commands and saving custom battery-reading rules are available in the earlier Python implementation. Runtime and charging estimates depend on observed battery changes, and their long-term accuracy is still being evaluated.

## Estimates and data freshness

Discharge estimates learn from at least 30 minutes of connected, fresh observations and a drop of two percentage points. Charging estimates require at least five minutes and an increase of two points. Reporting intervals, device sleep, and irregular readings can make the learning period longer. Until enough data is available the interface shows **Estimating…**.

The app keeps a bounded trend history and preserves learned discharge rates across restarts, disconnects, and charging sessions. Offline and shutdown gaps do not count as observed usage. Small percentage increases do not clear a learned discharge rate. Remaining-use estimates reflect observed usage conditions and cannot guarantee continuous gaming time. Charging estimates can change as charging slows near full.

Only one estimate is shown: remaining use while discharging, or time until full while charging. Crush80 Bluetooth provides a Windows-reported battery percentage but no verified charging flag, so Chargeview does not invent charging status or charging-time estimates for it. Windows may cache the percentage between Bluetooth battery updates; checking its connected state does not force a fresh measurement from the keyboard.

Disconnected devices hide their battery and estimate. A retained mouse percentage without a fresh HID report is labelled as last reported, hides its estimate, and does not retain a charging indication. Cached or disconnected observations cannot trigger a completed-charge notification.

Preferences/history are saved under `%LOCALAPPDATA%\ChargeviewNative`, periodically and on normal exit. No normal-operation log files are created. The diagnostics commands below are explicit tests. The existing Startup folder entry and fast sign-in task are unchanged.

The native interface redraws the Python version's lightning battery cards, purple panels, header icons, settings slider, refresh options, tray artwork, right-click menu, and fade animation using Windows graphics APIs.

Text is rasterized at the display's physical pixel size. Card artwork and header icons are drawn without fractional resampling, and tray artwork uses the taskbar's icon size.

Device, settings, and tray-menu popups use the destination monitor's DPI and work area. Their contents and click targets share the same scale, and oversized popups shrink to remain fully visible.

## Build

Run `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1` on 64-bit Windows. The script uses the Windows .NET Framework compiler and Windows Runtime metadata installed with Windows. It writes `dist/Chargeview.Native.exe`.

The default build targets 32-bit Windows processes to reduce memory use on 64-bit Windows. To build a 64-bit executable, pass `-Platform x64`. Popup artwork is released when the panel closes and regenerated when needed.

No packages are installed by the build script.

Run `dist/Chargeview.Native.exe --test-logic` for deterministic estimator and alert-policy checks (exit code 0 means success). Run `--self-test` for an explicit hardware read; this writes its result to `%TEMP%/ChargeviewNative-self-test.txt`. Building or packaging does not enable or modify startup settings.

Run `powershell -NoProfile -ExecutionPolicy Bypass -File package.ps1` to build, run logic tests, and generate the source ZIP, Windows ZIP, and SHA-256 checksums under `dist/v2.1.1`.

## Source

- `src/Program.cs` — tray, device cards, settings, and app lifecycle
- `src/Appearance.cs` — original Chargeview artwork and popup layouts
- `src/PopupPlacement.cs` — per-monitor popup scaling and placement
- `src/Hardware.cs` — HID enumeration, mouse telemetry, and onboard settings
- `src/BluetoothBattery.cs` — Bluetooth connection and battery reading
- `src/Battery.cs` — preferences and battery estimates
- `src/Startup.cs` — startup shortcut and sign-in task
- `src/Diagnostics.cs` — HID inventory and Feature Report inspection
- `src/TrayTooltip.cs` — extended tray tooltip
- `src/SelfTest.cs` — explicit hardware verification command
- `src/Notifications.cs` — battery-alert transitions and fullscreen detection
- `src/ReliabilityTests.cs` — deterministic estimator and alert regression checks
- `src/AssemblyInfo.cs` — executable version metadata

## Credits

Rapoo register layouts follow the same protocol research used by the Python Chargeview project, including FerrisPulse, ClickSync, and Rapoo Web Hub. See `THIRD-PARTY-NOTICES.txt`.
