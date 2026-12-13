# Feature support and validation matrix

This document distinguishes working Windows integration from device-protocol features that still require a compatible driver or model-specific evidence.

## Confirmed development hardware

The current development target includes these model/PID matches:

| Device | Model | Bluetooth identity | Current Windows stack evidence | Implementation implications |
|---|---|---|---|---|
| Magic Mouse 2 | A1657 | VID 0x004C / PID 0x0269; Bluetooth Classic HID | Existing Apple 6.1.7700.0 driver plus Microsoft mouse stack | Preserve the installed Apple driver while investigating its exposed input collections and reports. Do not assume BLE GATT battery support. |
| Magic Keyboard (1st generation) | A1644, no numeric keypad | VID 0x004C / PID 0x0267; Bluetooth Classic HID | Microsoft Bluetooth HID and keyboard drivers | Keep standard keyboard input path intact; investigate model-specific battery/service reporting separately. |

The PID-to-model labels are identification hints, not proof that a feature works. Bluetooth Classic devices must not be treated as BLE peripherals by default. Hardware addresses are intentionally excluded from project documentation.

| Requested feature | Current implementation | Scope and limitation |
|---|---|---|
| Automatic device arrival/removal | Raw Input RIDEV_DEVNOTIFY registration for mouse, keyboard and digitizer touchpad TLCs; 750 ms debounced HID rescan | Notifications are implemented in user mode. Hardware hotplug behavior still needs a real Windows device test. |
| Magic Mouse scrolling | Windows vertical/horizontal wheel-speed settings, pointer speed and left/right button swap (the latter settings are Windows-wide); Apple Boot Camp two-button-click preference; Boot Camp driver presence check and external driver guide | Wheel speed is Windows-wide. Touch-surface scroll events require a compatible driver. An exact-A1657 in-memory parser/gesture path is now wired to the selected mouse collection and will recognize report 0x12 if supplied. The existing Apple driver may not expose these frames; the required project-owned signed lower-filter driver and OS action mapping are not yet implemented. |
| Magic Trackpad gestures | One-click latest-release download for Windows 11 AMD64; checks GitHub asset digest when available, verifies the catalog signature, stages the package in ProgramData, then calls PnPUtil only after a user confirmation and UAC approval | Uses the upstream GPL-2.0 driver directly from its release; no source or binary is bundled. Windows handles standard multi-finger gestures when the supported Magic Trackpad is bound to this PTP driver. Device-level validation remains pending. |
| Magic Keyboard remapping | Optional reversible Windows Scancode Map that swaps left/right Win and Alt keys; original value is backed up and can be restored | Windows Scancode Map is machine-wide, not per-device, affects every keyboard and requires sign-out/restart. The UI warns before applying it. |
| Battery status | Reads Windows Bluetooth battery property where published; additionally probes input report 0x90 only for Magic Mouse USB-C 2024 (PID 0x0323), usage page 0xFF00, usage 0x0014 | The direct report probe has a 4-second timeout, reads no other report IDs, clears the buffer, and does not persist raw data. The A1657 report 0x90 Bluetooth path remains experimental; A1644-specific battery protocol is not implemented. Other models/transports are not claimed supported. |

## Driver resources

- Magic Mouse: optional Apple-signed filter setup guide at https://drivers.magictray.app/install.html. It modifies the HID lower-filter binding and requires administrator approval, Fast Startup handling and a reboot; its author notes that operation with Test Mode off is expected but not yet hardware-verified. Apple driver files are not bundled by Magic Control.
- Magic Trackpad: signed driver releases at https://github.com/vitoplantamura/MagicTrackpad2ForWindows/releases. The upstream project is GPL-2.0; no source or binaries are copied into this app.

## Validation status

- Windows CI validates restore, compile, self-contained publish, Inno Setup installer compilation, portable ZIP creation and package integrity. It does not execute the installer on a real desktop. The one-click PTP installer downloads and verifies the signed package at runtime; the package is not embedded.
- No Magic device is attached to the build runner; CI cannot prove hardware behavior.
- No unsigned driver, Windows test-signing mode, or Memory Integrity disablement is required or requested.
- Per-model support remains gated on real hardware evidence for the exact PID, connection mode and driver stack.
