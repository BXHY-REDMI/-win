# Device discovery

## Current implementation

The desktop application enumerates present Windows HID device interfaces using SetupAPI, opens each interface with zero desired access, and reads HID attributes and descriptive strings. It keeps interfaces whose vendor ID is Apple (0x05AC).

The UI exposes an explicit **Scan devices** action and displays product/manufacturer strings plus VID/PID.

## Important limitations

- One physical product may expose multiple HID top-level collections and therefore appear more than once.
- Product strings are supplied by device firmware and are not a reliable model identifier by themselves.
- Bluetooth and USB transports may expose different collections and report descriptors.
- Discovery does not prove that input reports are readable or that a device supports a particular feature.
- No input reports are read, stored, or transmitted by this discovery service.
- No Feature Reports are sent.
- Battery status is not inferred from HID presence.
- Hardware compatibility must be tested against named model identifiers and real devices.

## Next engineering step

Add a descriptor inspection layer that records Usage Page, Usage, report lengths and collection identity. Use those descriptors to select narrowly scoped input readers. Keep raw report contents in memory only and add device-specific decoders only after real hardware captures and repeatable test vectors are available.
