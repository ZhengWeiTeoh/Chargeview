# Changelog

## 2.1.1

- Add separate mouse and keyboard low-battery thresholds in Settings.
- Reuse Rapoo HID interfaces for battery and onboard settings reads, with revalidation after device changes.
- Skip fullscreen detection when there are no alerts waiting.

## 2.1.0

- Fix receiver removal being overwritten with "Reading unavailable" instead of "Disconnected".
- Clear battery percentage, estimate, charging state, and onboard settings when the receiver is absent.
- Recheck receiver presence when it disappears during a pending battery read.
- Add a receiver-removal regression check.

- Refresh mouse and keyboard independently so slow HID reads do not delay Bluetooth results.
- Preserve learned discharge rates across restarts and use bounded battery trends for discharge and charge-time estimates.
- Exclude offline and shutdown gaps from new usage samples; hide estimates for stale or disconnected devices.
- Add low-battery alerts at 20% and verified charging-to-full alerts, with optional fullscreen quiet mode.
- Add notification switches using the existing settings style.
- Refresh after Bluetooth changes, device changes, and Windows resume; back off failed reads.
- Cache unchanged tray artwork and save battery history periodically and on exit.
- Keep the existing device cards, combined tray icon, animations, DPI handling, and startup integration.

Crush80 Bluetooth battery percentage does not report a reliable charging flag. Charging-time and full-charge alerts therefore require a device that supplies verified charging status. Crush80 2.4 GHz battery support remains unverified.
