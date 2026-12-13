# HID input diagnostics

The desktop app now offers an explicitly started input-read diagnostic for a selected HID collection.

## Scope and safety

- Eligible collections are Generic Desktop / Mouse (page 0x01, usage 0x02) and Digitizer / Touch Pad (page 0x0D, usage 0x05).
- Keyboard collections are discovery-only. The diagnostic reader never opens them.
- The user must select a collection and press **Start input test**. Scanning alone never begins input capture.
- The reader opens the selected HID interface for read access with an overlapped handle.
- Input report length must be between 2 and 4096 bytes.
- Each successful read is counted and its byte length and local timestamp are surfaced to the UI.
- Report bytes are immediately discarded. They are not decoded, logged, exposed to UI events, or persisted.
- Stop and application shutdown cancel the pending read; a bounded timeout closes the stream if cancellation does not complete promptly.

## Device identification

Discovery accepts Apple vendor identifiers `0x05AC` (USB) and `0x004C` (Bluetooth SIG). A small known-PID catalog can label common Magic Mouse, Magic Trackpad and Magic Keyboard variants. A PID match is a model hint only; connection mode, firmware and the actual HID collection still matter.

## What the diagnostic proves

A non-zero read count proves that Windows delivered input data through that selected HID collection during the test. It does not prove that the collection corresponds to every function of a physical Magic device, nor does it identify the report protocol.

A zero read count is inconclusive. Possible causes include selecting the wrong collection, a device/connection mode that exposes input elsewhere, access restrictions, or no input activity.

## Next protocol work

Model-specific decoders must be based on reports captured and inspected with an explicit privacy-conscious test process and verified against the exact device model, firmware, and connection mode. This diagnostic intentionally discards report contents, so it cannot be used to reverse-engineer report layouts. Do not infer gesture support from a successful open or read count alone.
