# Magic Control

A Windows desktop utility for Apple Magic Mouse, Magic Trackpad, and Magic Keyboard.

## Project direction

- Target: Windows 10/11 x64.
- Application stack: C# and .NET 8.
- Start with user-mode Windows APIs; kernel drivers are out of scope unless real-device evidence proves they are required and a signed, supportable driver path exists.
- Separate device discovery, HID acquisition, report decoding, gesture processing, keyboard mapping, battery status, and background operation into testable modules.
- Synthetic HID reports are useful for unit tests but never count as real-device compatibility evidence.
- Do not require test-signing mode or unsigned drivers.

## Planned milestones

1. Repository foundation and Windows CI.
2. Device discovery and diagnostics.
3. HID input acquisition and protocol validation.
4. Mouse and trackpad gestures and scrolling.
5. Keyboard remapping and battery/connection status.
6. Background operation, installer, upgrade and uninstall validation.

## Validation policy

Features are marked complete only after relevant automated tests and, where hardware behavior is involved, real-device validation. The project does not yet claim hardware compatibility.

## License

No license has been selected yet. All rights remain with their respective owners until a license is added.
