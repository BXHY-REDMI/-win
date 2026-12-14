# Device discovery

## Current implementation

The desktop application enumerates present Windows HID device interfaces using SetupAPI, opens each interface with zero desired access, and reads HID attributes, descriptive strings and HID top-level collection capabilities through HidD/HidP APIs.

Only interfaces whose HID attributes identify Apple USB VID 0x05AC or Bluetooth SIG VID 0x004C are included. This is required because Bluetooth Classic Apple peripherals may enumerate with the Bluetooth SIG vendor identifier. The UI displays product/manufacturer strings, VID/PID, top-level Usage Page/Usage and input/output/feature report lengths.

## Collection hints

- Generic Desktop (0x01), Mouse (0x02): mouse collection.
- Generic Desktop (0x01), Keyboard (0x06): keyboard collection.
- Digitizer (0x0D), Touch Pad (0x05): touchpad collection.

These are descriptor-level hints, not proof of a particular Apple product or supported behavior. Product strings and collection layouts can vary by model, transport and firmware.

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

The bounded, cancellable input reader is implemented for explicitly selected mouse and touchpad collections. It reports read metadata and decodes only supported A1657 touch frames; raw report buffers are cleared and are not persisted. The optional filter copy is held only in memory and cleared after parsing. Exact-model hardware evidence is still required before claiming compatibility.


## Apple vendor identifiers

The discovery filter accepts Apple USB VID `0x05AC` and Apple's Bluetooth SIG vendor identifier `0x004C`. This matters because Bluetooth-connected Apple peripherals may report `0x004C` rather than the USB vendor ID. Known product-ID labels are explicitly marked as PID matches; they are identification hints, not proof of full protocol compatibility.

## Device change recovery

During an explicitly started input diagnostic, Windows HID arrival/removal notifications trigger a debounced rescan. The selected collection is reopened only when exactly one present collection matches its PnP instance ID, VID/PID, and HID usage. Missing or ambiguous matches remain stopped and wait for another device notification. IDs stay in memory and are not logged or persisted. Pressing Stop or starting a manual scan cancels recovery.
