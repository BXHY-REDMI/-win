# Magic Control A1657 HID filter — development prototype

This is a clean-room x64 KMDF lower-filter prototype for the Bluetooth Classic A1657 hardware ID established in the driver-forensics report.

## Scope

- Attach only to the exact A1657 Bluetooth HID hardware ID in the INF.
- Forward HID internal IOCTLs to the lower stack.
- Observe successful `IOCTL_HID_READ_REPORT` completions.
- Retain only report IDs `0x12` and `0x90`, with a 256-byte maximum and 32-entry bounded queue.
- Observe the lower-stack completion result and always complete the original forwarded HID request exactly once with the original status and information.
- Expose one read-only device interface for user-mode retrieval.
- Drop the oldest entry on overflow; no report bytes are logged or persisted.

## User-mode protocol

Interface GUID: `{8F2B47A1-6B30-4D2D-9C6A-4E2B5F3A0D71}`

IOCTL: `CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800, METHOD_BUFFERED, FILE_READ_DATA)`

Output packet (little-endian):
- `ULONG ReportLength`
- `ULONG Sequence`
- `UCHAR Report[256]`

An empty queue returns `STATUS_NO_MORE_ENTRIES`. The .NET client/parser is in `src/MagicControl/Services/MagicMouseFilterClient.cs`; it validates the packet length and allows only report IDs `0x12` and `0x90`. The A1657 diagnostic reader opens this interface only after correlating the selected HID collection's PnP instance ID and ConfigMgr parent chain with the interface's own devnode instance ID. It accepts only an exact devnode/ancestor match and fails closed on unrelated or ambiguous interfaces. Captured copies are drained while a direct HID read keeps requests active; if no proven match is available, the reader falls back to direct HID data. This software-level PnP ancestry check still requires confirmation against the actual A1657 Bluetooth stack topology on hardware.

Status IOCTL: `CTL_CODE(FILE_DEVICE_UNKNOWN, 0x801, METHOD_BUFFERED, FILE_READ_DATA)`

The status response is five little-endian `ULONG`s: protocol version (currently `1`), queue capacity, queued report count, cumulative dropped report count, and latest sequence number. It lets diagnostics distinguish an idle queue from overflow without exposing additional report data. Unknown versions, invalid capacity/count pairs, and non-exact packet lengths are rejected by the .NET client.

## Build

The dedicated workflow restores the pinned Microsoft WDK/SDK NuGet packages (10.0.28000.3231) and builds x64 with Visual Studio 2026 on the `windows-2025-vs2026` runner. The x64 KMDF link, INF stamping, Inf2Cat catalog generation and standalone InfVerif validation pass in CI.

The output is intentionally unsigned development material: SYS, stamped INF and unsigned CAT. The workflow does not sign, install, or deploy the driver.

## Explicit limitations

- This is not yet approved for installation on any user machine.
- The exact device-stack attachment and user-mode device-interface visibility must be verified on a disposable test system and a real A1657.
- The companion .NET client is integrated into A1657 diagnostics and uses read-only access with polling; there is no waitable event yet. Queue depth and overflow are available through the status IOCTL, but the current UI does not yet surface them.
- Linux's A1657 parser documents report `0x12` as either 8 bytes (motion/buttons only) or `14 + 8*N` bytes (N touch blocks). The app parser now accepts these two forms and rejects intermediate malformed lengths.
- The kernel filter itself never writes feature reports or changes device mode. The desktop app has a separate, explicit one-shot A1657 mode request: it sends `F1 02 01` only after user confirmation and only to one exact A1657 Bluetooth HID collection with a 3-byte feature report. The caller waits up to four seconds for the synchronous HID call. This is a caller wait limit, not guaranteed native-I/O cancellation; after timeout the native call may still be pending. HID transport acceptance is not proof of activation; a real `0x12` touch input report must be observed. This command is never sent automatically or to A1644.
- Lifecycle source review: `WdfFdoInitSetFilter` selects KMDF filter semantics; the default queue uses the framework's filter default (non-power-managed) rather than gating forwarded requests on this filter's D0 state. The driver creates no private worker threads or manually retained requests. Lower-target removal/cancellation is delegated to KMDF/I/O-target lifecycle handling, and the request completion routine preserves the lower driver's final status. This is source-level review only; PnP removal, cancellation races, power transitions, reconnect and sustained input still require Driver Verifier and hardware testing.
- No driver package is trusted or loadable until Microsoft Hardware Dev Center signing and the appropriate validation gates are complete.
- Do not enable test signing, disable Secure Boot, or disable Memory Integrity to test this prototype.
