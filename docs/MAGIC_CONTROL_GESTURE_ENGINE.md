# Gesture engine

## Scope

`GestureEngine` is a deterministic, device-independent recognizer that consumes `TouchFrame` values from `TouchReportParser`. It currently recognizes:

- One-finger directional swipes (left, right, up, down).
- Two-finger centroid movement as incremental scroll events.
- Two-finger distance changes as pinch-in / pinch-out events.

The engine tracks contact IDs, establishes a fresh baseline when contacts change, ignores sub-threshold movement, and latches one-finger swipes and pinch events until all contacts are released. Two-finger scrolling emits incremental deltas.

The HID reader timestamps reports with a monotonic clock. The engine ignores frames older than the newest accepted timestamp, including stale frames that arrive after contact release, so delayed reports cannot rewind the gesture baseline or trigger an action. This protects the recognizer from stale queued input; it does not establish real-device gesture compatibility.

## Safety and integration boundary

This is a pure in-process recognition component. It does not inject mouse or keyboard input, change Windows settings, or install a driver. The HID reader now passes reports from the exact A1657 mouse collection into a model-gated parser/gesture bridge in memory and clears each raw buffer. The bridge is active only when the driver supplies report 0x12 touch frames. The existing Apple driver may not expose the required raw multitouch stream, so live hardware gesture recognition remains unverified and likely requires the project's own signed lower-filter driver.

Thresholds are expressed in decoded surface-coordinate units, not physical millimetres. Defaults are conservative starting values and require real-device calibration before being exposed as user-facing settings.

## Verification

The protocol regression console covers parser coordinate decoding and malformed reports, plus gesture direction, single-fire behavior, accumulated two-finger scroll deltas, pinch direction, noise rejection, and contact replacement. CI execution proves deterministic software behavior only; it does not prove hardware transport, gesture feel, or OS-level action integration.

## Windows action mapping

The desktop app now includes an explicit, persisted opt-in switch for Windows gesture actions. When enabled, left/right swipes switch virtual desktops, up opens Task View, down shows the desktop, two-finger movement injects vertical/horizontal wheel input, and pinch injects Ctrl+wheel zoom. The switch is off by default; recognition and diagnostic display remain available without input injection. The action mappings are currently fixed defaults rather than a customizable per-gesture editor.

## Regression hardening

The recognizer keeps the original two-contact distance baseline independent from the incremental scroll baseline. This prevents a sequence of small finger-spread changes interleaved with scrolling from continually resetting the pinch threshold. Gesture thresholds must be finite and positive. Regression coverage now includes pinch recognition after multiple scroll emissions and rejection of NaN thresholds.

## A1657 input diagnostics

The HID reader exposes aggregate counters only: total reports read, A1657 reports decoded as touch frames, and reports rejected by the touch parser. It does not display, log, or persist raw report bytes. These counters can show whether the current driver is supplying the parser's expected report format, but a zero decode count does not distinguish an unsupported report descriptor from a missing multitouch-mode switch.

## Action mapping separation

Gesture recognition is now separated from Windows action planning. `GestureActionMapper` is a pure deterministic component that converts a gesture into keyboard-chord or wheel commands; `GestureActionExecutor` is the only component that calls Windows `SendInput`. The mapping has regression tests for virtual desktop switching, scroll direction and pinch zoom, including rejection of non-finite values. OS input injection remains opt-in and disabled by default.


## Trackpad driver package security hardening

The upstream Windows 11 AMD64 PTP package preparation path now validates the release asset URL against the expected GitHub repository and uses a bounded ZIP extractor rather than the convenience extraction API. The extractor rejects absolute/traversal paths, backslash/drive-qualified names, duplicate or case-colliding paths, symbolic-link entries, excessive entry counts, oversized expanded entries/totals and suspicious compression ratios. Extraction requires a fresh empty destination.

The installer requires exactly one AMD64 `AmtPtpDevice.inf`, one catalog and one SYS in the same package directory. The elevated path accepts only that INF filename, rejects nested package directories, copies only bounded top-level package files into a protected staging directory, re-verifies the catalog after copying, and then delegates package-member validation to PnPUtil. Regression tests cover traversal rejection, case-collision rejection and valid package extraction.

This hardening is covered by Windows CI; it does not constitute a real device installation test, nor does it replace PnP's signed-catalog validation.
