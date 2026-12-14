# Magic Mouse touch protocol core

This change adds a clean-room, bounded parser for documented multitouch report layouts of Magic Mouse generations 1–3. It validates report ID, total size, and whole 8-byte touch blocks; rejects truncated or mismatched reports, enforces the upstream 15-contact maximum, and caps input at 256 bytes. The parser is isolated from device I/O so malformed reports cannot reach a gesture engine.

## Integration status

The parser is compiled into Magic Control and has a standalone regression test runner. The exact A1657 mouse collection now has a model-gated in-memory bridge from the HID read loop into the parser and gesture engine. Raw bytes are synchronously consumed and cleared; no report data is persisted or exposed to UI. The bridge can only recognize touch frames if the active Windows HID stack supplies report 0x12. The current Apple driver may expose ordinary mouse reports only; the lower-filter transport and multitouch mode switch are still missing. This user-mode bridge therefore does not yet guarantee live A1657 gestures.

## Layouts implemented

- Generation 2/3: report ID 0x12, 14-byte header, signed 16-bit X/Y deltas, then 8-byte touch records.
- Generation 1: report ID 0x29, 6-byte header, packed signed 10-bit X/Y deltas, then 8-byte touch records.
- Touch records: 4-bit contact ID, signed 12-bit coordinates, major/minor/size/orientation and touch state. A contact is active when its state nibble is non-zero, matching the upstream Linux driver's `down = state != TOUCH_STATE_NONE` behavior (including near-field state `0x20`).

Protocol values are based on clean-room observations and public protocol notes. Exact device/transport validation remains a release gate.

## Validation

CI runs the standalone protocol regression runner on every build. It covers coordinate decoding, header parsing, generation-1 packed deltas, report-ID rejection, truncated-report rejection, non-zero contact-state semantics, and the 15-contact protocol limit. It does not replace Bluetooth/USB hardware testing.
