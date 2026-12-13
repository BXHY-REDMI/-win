# Magic Control

A Windows desktop utility for managing Apple Magic Mouse, Magic Trackpad, and Magic Keyboard.

## Current implementation

- .NET 8 Windows Forms desktop shell.
- Windows HID interface enumeration through SetupAPI.
- Apple USB vendor (VID 0x05AC) and Bluetooth SIG vendor (VID 0x004C) identification.
- HID top-level usage and input/output/feature report length inspection.
- Explicit device scan UI.
- Opt-in asynchronous input-read diagnostics for mouse and trackpad HID collections; keyboard collections remain unopened.
- Diagnostic UI reports read counts and byte lengths only; raw input reports are discarded.
- Automatic HID arrival/removal notifications with debounced rescans.
- Windows-wide mouse wheel speed, pointer speed (1–20), left/right button swap, and Apple Boot Camp two-button-click preference.
- Windows Precision Touchpad settings launch plus one-click download, catalog-signature verification and UAC installation of the upstream Windows 11 AMD64 signed PTP driver (not bundled).
- Reversible Windows-wide Apple modifier-key mapping with a saved registry backup.
- Battery lookup through Windows Bluetooth battery properties plus read-only HID GET_REPORT probes for Magic Mouse 2 A1657 (experimental Bluetooth report 0x90; real-device validation pending) and Magic Mouse USB-C (2024, PID 0x0323).
- Notification-area mode with Open, Exit, and close-to-tray controls.
- Optional per-user Windows startup registration (HKCU Run key; no administrator rights).
- User preferences persisted under `%AppData%\\MagicControl\\settings.json`.
- Windows x64 GitHub Actions build and downloadable build artifact.

## Confirmed development hardware

- Magic Mouse 2 A1657: Bluetooth Classic HID, VID 0x004C / PID 0x0269.
- Magic Keyboard (1st generation) A1644, no numeric keypad: Bluetooth Classic HID, VID 0x004C / PID 0x0267.

These model labels are PID-based identification hints. The application does not yet claim verified touch gestures or battery percentage for either of these two devices. A1657 battery report 0x90 is now probed experimentally through Windows HID GET_REPORT; successful parsing is not yet confirmed on the target Windows/Bluetooth stack. Windows pointer speed, wheel speed and button-swap controls are system-wide settings, not per-device Magic Mouse controls. The existing Apple mouse driver should be preserved while its exposed input behavior is investigated. Bluetooth Classic battery behavior must be researched separately from BLE GATT.

Closing the main window hides the app in the notification area by default; use the tray menu to reopen or exit. The tray menu can enable or disable launch at sign-in for the current Windows user. Preferences are stored locally in the current user's AppData folder. The current discovery layer reports HID collections, not guaranteed physical-device models. A single physical device may expose several collections. Input reports are read only after the user explicitly starts diagnostics for an eligible mouse or trackpad collection; raw report bytes are immediately discarded. No Feature Reports are sent and no raw report data is persisted.

## Project direction

- Target: Windows 10/11 x64.
- Application stack: C# and .NET 8.
- Start with user-mode Windows APIs; kernel drivers are out of scope unless real-device evidence proves they are required and a signed, supportable driver path exists.
- Keep device discovery, HID acquisition, report decoding, gesture processing, keyboard mapping, battery status, and background operation as separate testable modules.
- Synthetic HID reports are useful for unit tests but never count as real-device compatibility evidence.
- Do not require test-signing mode or unsigned drivers.

## Planned milestones

1. Device discovery and descriptor diagnostics. (implemented)
2. Bounded input-read diagnostics for selected mouse/trackpad collections. (implemented; hardware validation pending)
3. Device arrival/removal notifications. (implemented)
4. Mouse settings. (Windows-wide pointer/wheel settings and Apple right-click preference; Magic Mouse touch-surface gesture processing is not implemented.)
5. Trackpad gestures. (one-click signed Windows 11 AMD64 PTP driver install; device-level validation pending)
6. Keyboard modifier mapping. (reversible system-wide Windows mapping; per-device remapping is not available in this user-mode build)
7. Battery status. (Windows Bluetooth property plus characterised Magic Mouse 2024 report; experimental A1657 report 0x90 GET_REPORT probe; A1644 protocol remains unverified)
8. Exact-model gesture decoding, A1657/A1644 battery protocol verification, per-device keyboard remapping, real-device acceptance and signed-driver release certification.

## Build and installation

Pushes to `dev/**` and `main` run the Windows CI workflow. The workflow builds two Windows x64 packages:

- `MagicControl-Setup-win-x64.exe`: per-user installer; no administrator rights are required to install the app. It creates a Start Menu shortcut and offers an optional desktop shortcut. The app can request UAC only when installing the signed Trackpad driver or changing the machine-wide keyboard map.
- `MagicControl-Portable-win-x64.zip`: portable single-file build.

The installer preserves `%AppData%\\MagicControl` preferences when the app is uninstalled. It removes the app's own current-user startup entry. Driver packages are downloaded from their upstream publisher at runtime and are not bundled.

The current app version is `0.1.0`; release packages are development builds until real-device acceptance tests are complete.

## Validation policy

Features are marked complete only after relevant automated tests and, where hardware behavior is involved, real-device validation. The project does not yet claim Magic Mouse, Trackpad or Keyboard input compatibility.

## License

No license has been selected yet. All rights remain with their respective owners until a license is added.
