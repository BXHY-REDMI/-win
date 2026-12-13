# Magic Control architecture

## Application layers

- **Desktop UI**: Windows Forms shell for device inventory, system-wide mouse settings, keyboard mapping, battery status and diagnostics.
- **Device discovery**: SetupAPI HID enumeration; accepts Apple USB VID 0x05AC and Bluetooth SIG VID 0x004C; reads HID attributes, top-level collection usage and report lengths.
- **Input acquisition**: explicit, cancellable, bounded HID input reader for selected mouse and touchpad collections. For the exact A1657 mouse TLC only, report bytes are synchronously passed through the model-gated parser and gesture processor in memory, then cleared; other devices retain the count-only diagnostic path.
- **Windows integration**: pointer/wheel settings and button swap through Windows system parameters; optional Boot Camp preference; reversible system-wide Scancode Map.
- **Trackpad driver deployment**: fetches the upstream signed PTP package, validates its catalog and stages it for PnPUtil after explicit confirmation and UAC.
- **Battery status**: reads Windows device battery properties where exposed; a separate experimental report path is restricted to the 2024 USB-C Magic Mouse PID 0x0323.
- **Protocol decoding**: bounded clean-room Magic Mouse report parser and exact-A1657 user-mode processing bridge. The bridge only works if the active HID stack supplies report 0x12 touch frames; the existing Apple driver may not expose them.
- **Interaction engine**: deterministic swipe, two-finger scroll and pinch recognition, plus an opt-in Windows SendInput action executor. The initial action map is fixed; a customizable per-gesture editor, momentum and per-device profiles are not implemented.
- **Device maintenance (not implemented)**: per-device driver restart/reinstall, wake recovery and Bluetooth transport initialization.

## Safety and compatibility rules

1. Start with user-mode Windows APIs where they provide the required data.
2. Never assume Magic Mouse, Trackpad or Keyboard generations share a protocol.
3. Never treat charging cables as a guaranteed data path.
4. Never use synthetic reports as proof of hardware compatibility.
5. Do not persist raw HID reports; the A1657 path parses in memory and clears each report, while other diagnostics discard bytes.
6. Do not send Feature Reports without a documented, justified device operation.
7. Do not require Windows test-signing mode, unsigned drivers, Secure Boot disablement or Memory Integrity disablement.
8. Preserve existing Apple driver bindings unless a verified, reversible migration is explicitly approved.
9. Keep discovery, acquisition, decoding and gesture processing separate and independently testable.

## Current implementation status

Implemented in source:
- HID interface discovery and descriptor summary.
- Explicit mouse/trackpad input-read diagnostics; exact A1657 mouse collections additionally feed an in-memory parser/gesture pipeline, with raw bytes cleared immediately.
- Arrival/removal notifications with debounced rescans.
- Windows-wide vertical/horizontal wheel speed, pointer speed and left/right button swap.
- Optional Apple Boot Camp two-button-click preference.
- Reversible Windows-wide Win/Alt Scancode Map.
- Battery lookup through Windows device properties and a model-restricted 2024 USB-C Magic Mouse report probe.
- Tray operation, per-user startup and settings persistence.
- Signed upstream Magic Trackpad PTP driver download/catalog validation/install flow.

Not implemented or not hardware-validated:
- A1657 device-specific raw touch-frame transport and lower-filter integration; current user-mode pipeline only consumes report 0x12 if an existing driver exposes it.
- A1644-specific Fn/media key mapping and battery protocol.
- A1657/A1644 dedicated battery protocol.
- Per-device keyboard remapping.
- Per-device driver restart/reinstall, sleep/wake recovery and Bluetooth initialization.
- Real-device acceptance and long-duration stability tests.

A successful Windows CI build proves compilation and packaging only. It does not prove device-level behavior.
