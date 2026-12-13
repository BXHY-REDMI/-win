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
- Windows x64 GitHub Actions build and downloadable build artifact.

The current discovery layer reports HID collections, not guaranteed physical-device models. A single physical device may expose several collections. Input reports are read only after the user explicitly starts diagnostics for an eligible mouse or trackpad collection; raw report bytes are immediately discarded. No Feature Reports are sent and no raw report data is persisted.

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
3. Exact-model protocol identification and report decoding. (requires real-device evidence)
4. Mouse and trackpad gestures and scrolling.
5. Keyboard remapping and battery/connection status.
6. Background operation, installer, upgrade and uninstall validation.

## Build

Pushes to `dev/**` and `main` run the Windows CI workflow. The workflow publishes a Windows x64 self-contained application artifact.

## Validation policy

Features are marked complete only after relevant automated tests and, where hardware behavior is involved, real-device validation. The project does not yet claim Magic Mouse, Trackpad or Keyboard input compatibility.

## License

No license has been selected yet. All rights remain with their respective owners until a license is added.
