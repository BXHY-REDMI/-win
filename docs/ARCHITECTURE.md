# Magic Control architecture

## Application layers

- **Desktop UI**: Windows Forms shell; displays device inventory and diagnostic state.
- **Device discovery**: enumerates Windows HID interfaces and identifies Apple vendor interfaces.
- **Descriptor inspection (next)**: reads HID collection capabilities and report lengths.
- **Input acquisition (next)**: bounded, cancellable readers for explicitly supported collections.
- **Protocol decoders (next)**: model/transport-specific parsing with captured golden test vectors.
- **Interaction engine (next)**: gesture recognition, scrolling and configurable mappings.
- **Device status (next)**: battery and connection information only where the transport exposes trustworthy data.

## Safety and compatibility rules

1. Start with user-mode Windows APIs.
2. Never assume all Magic Mouse, Trackpad or Keyboard generations share one protocol.
3. Never treat charging cables as a guaranteed data path.
4. Never use synthetic reports as proof of hardware compatibility.
5. Never persist raw HID reports by default.
6. Do not send Feature Reports without a documented, justified device operation.
7. Do not require Windows test-signing mode or unsigned kernel drivers.
8. Keep discovery and input acquisition separate so a failed reader cannot destabilize the UI.

## Current status

The initial WinForms shell and Apple VID-based HID interface discovery are implemented. Descriptor inspection, report reading, gesture processing, keyboard remapping, battery status, background operation and installer packaging remain future work pending validation.
