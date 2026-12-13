# Magic Control architecture

## Application layers

- **Desktop UI**: Windows Forms shell for device inventory, system-wide mouse settings, keyboard mapping, battery status and diagnostics.
- **Device discovery**: SetupAPI HID enumeration; accepts Apple USB VID 0x05AC and Bluetooth SIG VID 0x004C; reads HID attributes, top-level collection usage and report lengths.
- **Input acquisition**: explicit, cancellable, bounded HID input reader for selected mouse and touchpad collections. It currently counts reads and immediately discards report bytes.
- **Windows integration**: pointer/wheel settings and button swap through Windows system parameters; optional Boot Camp preference; reversible system-wide Scancode Map.
- **Trackpad driver deployment**: fetches the upstream signed PTP package, validates its catalog and stages it for PnPUtil after explicit confirmation and UAC.
- **Battery status**: reads Windows device battery properties where exposed; a separate experimental report path is restricted to the 2024 USB-C Magic Mouse PID 0x0323.
- **Protocol decoders (not implemented)**: per-model and per-transport report parsing based on documented protocol evidence and captured golden vectors.
- **Interaction engine (not implemented)**: touch tracking, gesture recognition, momentum and configurable per-device actions.
- **Device maintenance (not implemented)**: per-device driver restart/reinstall, wake recovery and Bluetooth transport initialization.

## Safety and compatibility rules

1. Start with user-mode Windows APIs where they provide the required data.
2. Never assume Magic Mouse, Trackpad or Keyboard generations share a protocol.
3. Never treat charging cables as a guaranteed data path.
4. Never use synthetic reports as proof of hardware compatibility.
5. Do not persist raw HID reports by default; current diagnostics discard them.
6. Do not send Feature Reports without a documented, justified device operation.
7. Do not require Windows test-signing mode, unsigned drivers, Secure Boot disablement or Memory Integrity disablement.
8. Preserve existing Apple driver bindings unless a verified, reversible migration is explicitly approved.
9. Keep discovery, acquisition, decoding and gesture processing separate and independently testable.

## Current implementation status

Implemented in source:
- HID interface discovery and descriptor summary.
- Explicit mouse/trackpad input-read diagnostics (read counts only; no report decoding).
- Arrival/removal notifications with debounced rescans.
- Windows-wide vertical/horizontal wheel speed, pointer speed and left/right button swap.
- Optional Apple Boot Camp two-button-click preference.
- Reversible Windows-wide Win/Alt Scancode Map.
- Battery lookup through Windows device properties and a model-restricted 2024 USB-C Magic Mouse report probe.
- Tray operation, per-user startup and settings persistence.
- Signed upstream Magic Trackpad PTP driver download/catalog validation/install flow.

Not implemented or not hardware-validated:
- A1657 raw touch-frame acquisition, touch parser and Magic Mouse gesture engine.
- A1644-specific Fn/media key mapping and battery protocol.
- A1657/A1644 dedicated battery protocol.
- Per-device keyboard remapping.
- Per-device driver restart/reinstall, sleep/wake recovery and Bluetooth initialization.
- Real-device acceptance and long-duration stability tests.

A successful Windows CI build proves compilation and packaging only. It does not prove device-level behavior.
