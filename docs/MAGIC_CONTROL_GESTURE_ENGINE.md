# Gesture engine

## Scope

`GestureEngine` is a deterministic, device-independent recognizer that consumes `TouchFrame` values from `TouchReportParser`. It currently recognizes:

- One-finger directional swipes (left, right, up, down).
- Two-finger centroid movement as incremental scroll events.
- Two-finger distance changes as pinch-in / pinch-out events.

The engine tracks contact IDs, establishes a fresh baseline when contacts change, ignores sub-threshold movement, and latches one-finger swipes and pinch events until all contacts are released. Two-finger scrolling emits incremental deltas.

## Safety and integration boundary

This is a pure in-process recognition component. It does not open HID devices, inject mouse or keyboard input, change Windows settings, or install a driver. It is not yet connected to the live A1657 touch-report stream. The existing diagnostic reader intentionally discards report bytes, and the current Apple driver does not expose the required raw multitouch stream to the application.

Thresholds are expressed in decoded surface-coordinate units, not physical millimetres. Defaults are conservative starting values and require real-device calibration before being exposed as user-facing settings.

## Verification

The protocol regression console covers parser coordinate decoding and malformed reports, plus gesture direction, single-fire behavior, accumulated two-finger scroll deltas, pinch direction, noise rejection, and contact replacement. CI execution proves deterministic software behavior only; it does not prove hardware transport, gesture feel, or OS-level action integration.
