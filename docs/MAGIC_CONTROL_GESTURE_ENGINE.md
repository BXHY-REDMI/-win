# Gesture engine

## Scope

`GestureEngine` is a deterministic, device-independent recognizer that consumes `TouchFrame` values from `TouchReportParser`. It currently recognizes:

- One-finger directional swipes (left, right, up, down).
- Two-finger centroid movement as incremental scroll events.
- Two-finger distance changes as pinch-in / pinch-out events.

The engine tracks contact IDs, establishes a fresh baseline when contacts change, ignores sub-threshold movement, and latches one-finger swipes and pinch events until all contacts are released. Two-finger scrolling emits incremental deltas.

## Safety and integration boundary

This is a pure in-process recognition component. It does not inject mouse or keyboard input, change Windows settings, or install a driver. The HID reader now passes reports from the exact A1657 mouse collection into a model-gated parser/gesture bridge in memory and clears each raw buffer. The bridge is active only when the driver supplies report 0x12 touch frames. The existing Apple driver may not expose the required raw multitouch stream, so live hardware gesture recognition remains unverified and likely requires the project's own signed lower-filter driver.

Thresholds are expressed in decoded surface-coordinate units, not physical millimetres. Defaults are conservative starting values and require real-device calibration before being exposed as user-facing settings.

## Verification

The protocol regression console covers parser coordinate decoding and malformed reports, plus gesture direction, single-fire behavior, accumulated two-finger scroll deltas, pinch direction, noise rejection, and contact replacement. CI execution proves deterministic software behavior only; it does not prove hardware transport, gesture feel, or OS-level action integration.

## Windows action mapping

The desktop app now includes an explicit, persisted opt-in switch for Windows gesture actions. When enabled, left/right swipes switch virtual desktops, up opens Task View, down shows the desktop, two-finger movement injects vertical/horizontal wheel input, and pinch injects Ctrl+wheel zoom. The switch is off by default; recognition and diagnostic display remain available without input injection. The action mappings are currently fixed defaults rather than a customizable per-gesture editor.
