# A1644 keyboard input filter prototype

This separate KMDF upper filter targets only the Bluetooth Magic Keyboard 2015 A1644 keyboard collection:

`HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&0267&Col01`

It hooks `IOCTL_INTERNAL_KEYBOARD_CONNECT` and rewrites `KEYBOARD_INPUT_DATA` scan codes in the per-device service callback. It does not replace `kbdhid`, `kbdclass`, the Bluetooth HID stack, or the Magic Utilities package. A private control device accepts a versioned scan-code map; authenticated users can change mappings without restarting the keyboard stack.

The current user-mode client exposes the A1644-only left/right Windows and Alt swap and a reset operation. Rules are limited to 32 scan-code pairs and preserve key up/down state while allowing E0/E1 prefix changes. Unknown flags and malformed packets are rejected.

## Current limits

- The filter has not been installed or exercised on the connected A1644. It is an unsigned development build and will not load under the normal Windows signing policy.
- Fn key state and the keyboard's F1–F12 consumer/function mode have not been established from captured A1644 input. The prototype does not claim to implement that mapping yet.
- The A1644 HID stack currently uses Microsoft's `kbdhid`/`kbdclass` path. The INF matches only the A1644 keyboard collection, not other Apple keyboards or the A1657 mouse.
- No existing Apple, Microsoft, or Magic Utilities driver is removed or replaced by this package.

The Windows WDK workflow builds this filter alongside the A1657 filter and validates both INFs. Production deployment still requires Microsoft Hardware Dev Center signing and device-level validation.
