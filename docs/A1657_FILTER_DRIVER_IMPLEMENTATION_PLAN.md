# A1657 / A1644 device-filter driver implementation plan

## Target and safety constraints

Initial driver target is the user's exact Magic Mouse 2 (A1657), Bluetooth Classic HID identity VID 0x004C / PID 0x0269. A1644 (VID 0x004C / PID 0x0267) is a separate later target and must not be bound to the mouse filter.

The current Apple mouse package (including the installed Apple driver) must remain intact during development. No production INF is to be installed until the package is signed, a reversible migration/rollback has been tested, and the user explicitly approves installation. No test-signing mode, Secure Boot disablement, Memory Integrity disablement, or vendor binary reuse is permitted.

## Why the user-mode path is not sufficient

The desktop app now has a model-gated in-memory path:

HID collection read -> A1657 identity gate -> report 0x12 parser -> contact tracker / gesture engine -> diagnostic UI.

The reader supports both the direct HID read path and the optional filter's captured-report queue. Before opening the filter, it requires exactly one present supported A1657 mouse HID collection and requires that collection to be the one selected by the user; it also requires exactly one enumerated private filter interface. Ambiguity causes a fail-closed fallback to direct HID bytes. The client now captures each HID collection's PnP instance ID and parent chain using SetupAPI/ConfigMgr, then matches the private filter interface's devnode instance ID against the selected HID devnode or its ancestors. It fails closed when the relationship cannot be proven or multiple matching interfaces exist. This is a concrete PnP ancestry check; the actual A1657 Bluetooth stack topology still needs validation on the target hardware. When the filter interface is accepted, the HID read keeps the device's input requests flowing and the app consumes the exact-length report copy from the filter. Both paths feed the same strict parser. Ordinary mouse reports from the existing Apple/Microsoft stack do not contain the full contact surface. The current parser and synthetic tests prove software behavior, not that the Bluetooth device is switched into or delivering multitouch mode.

## Driver architecture to implement

Use a device-specific WDF filter on the A1657 HID collection, based on Microsoft's published KMDF HID filter sample architecture. The implementation must:

1. Attach only to the exact A1657 Bluetooth HID collection hardware ID; USB identity is a separately gated match.
2. Preserve all unrelated HID IOCTLs, reads, writes, PnP and power requests by forwarding them unchanged.
3. Avoid changing report descriptors or fabricating touch contacts.
4. Capture only validated input reports needed by the user-mode processor; bound report length and queue depth.
5. Provide a documented, versioned user-mode control/read interface with request cancellation, device removal handling and no unbounded kernel allocations.
6. Keep the existing pointer/keyboard path functional if the user-mode client is absent or crashes.
7. Implement a device mode switch only after the exact A1657 feature-report contract is evidenced by public documentation or controlled hardware traces. No speculative Feature Report writes.
8. Implement battery report handling separately from multitouch initialization; a failed battery probe must never block pointer input.

A1644 keyboard filtering must be a separate device-specific implementation with its own report descriptor, key mapping and battery evidence. Do not reuse the A1657 report parser or filter configuration.

## Build and signing gates

- Build with a pinned Visual Studio + WDK toolchain and record exact versions in CI.
- Compile x64 first; add ARM64 only after a supported product requirement exists.
- Run static analysis, Driver Verifier on a disposable test machine, PnP remove/re-add, sleep/resume, Bluetooth disconnect/reconnect, and long-duration pointer regression.
- Produce INF/CAT/SYS from source; never copy files from Magic Utilities.
- Production signing must use Microsoft Hardware Dev Center. Release acceptance requires the appropriate Microsoft signing and hardware validation route. No end-user test mode.

## Acceptance gates

The driver is not considered implemented until all of the following are demonstrated on a real A1657:

- Device Manager shows the intended filter bound only to A1657.
- Mouse movement, left/right click, scrolling and reconnect continue working.
- Real report 0x12 frames reach the user-mode client and match the parser against captured golden traces.
- One-finger swipe, two-finger scroll and pinch are stable across repeated sessions.
- Unplug/reconnect and sleep/resume leave no stuck handles or lost pointer input.
- Uninstall restores the prior filter stack and the original Apple driver remains present.
- Driver Verifier and signing gates pass.

## Current status

The user-mode parser/gesture pipeline is CI-compiled. An initial clean-room x64 KMDF lower-filter prototype now exists under `drivers/MagicMouseFilter/`:

- It registers a declarative, device-specific lower filter for the exact A1657 Bluetooth Classic hardware ID above. It does not match A1644 or other Apple devices.
- It forwards HID internal IOCTLs unchanged. For `IOCTL_HID_READ_REPORT`, it observes only successfully completed, length-bounded reports and retains report IDs `0x12` and `0x90`.
- It uses a bounded 32-entry nonpaged ring, caps captured reports at 256 bytes, counts overflow drops, and exposes a read-only user-mode device interface. The desktop reader now opens that interface opportunistically for A1657, drains captured reports while a normal HID read keeps input requests active, and falls back to direct HID bytes when the optional interface is unavailable. Captured copies preserve the actual report length. No report bytes are written to logs or persistent storage.
- It does not issue Feature Report writes, alter descriptors, fabricate contacts, or change the existing Apple function driver.
- The companion WDK workflow uses the Microsoft-supported `windows-2025-vs2026` runner and pins WDK/SDK NuGet packages to 10.0.28000.3231. It deliberately disables driver signing and labels any output unsigned development material.

This is an initial driver prototype, not an installable release. The x64 WDK build and standalone InfVerif validation now pass in CI with WDK/SDK NuGet 10.0.28000.3231; the build also generates an unsigned catalog. The device-interface access path, HID stack attachment point, PnP/remove behavior, actual report delivery and user-mode consumption still require independent review and real-device testing. The INF must not be installed on the user's machine. Microsoft signing, Driver Verifier, and real A1657 acceptance remain outstanding.

## Microsoft implementation references

- HID driver sample catalog: https://learn.microsoft.com/en-us/windows-hardware/drivers/samples/human-interface-devices--hid--driver-samples
- KMDF HID filter sample: https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/kmdf-filter-driver-for-a-hid-device/
- WDK version and build environment guidance: https://learn.microsoft.com/en-us/windows-hardware/drivers/download-the-wdk/
- WDK automated build / NuGet guidance: https://learn.microsoft.com/en-us/windows-hardware/drivers/install-the-wdk-using-nuget

The current Microsoft guidance requires a compatible Visual Studio + SDK + WDK toolchain. The WDK NuGet route currently documents Visual Studio 2026 and explicitly says `dotnet` is not the driver build tool; the supported VS 2022 path uses WDK 26100.6584. The existing .NET application workflow is not a driver build environment.

## HID request interception detail

The candidate capture point is the HID internal request `IOCTL_HID_READ_REPORT`, not a generic user-mode file read. Microsoft's HID samples show that this request carries input reports from the device to the HID class driver and that HID internal IOCTLs use `EvtIoInternalDeviceControl` in a KMDF kernel driver. The request is METHOD_NEITHER in the HID sample, so buffer access must follow the exact WDF/IRP contract and must not assume a normal buffered IOCTL. The filter should forward every request unchanged, attach a completion routine only to read-report requests, inspect only a successfully completed, length-validated report, and complete the original request exactly once.

The Microsoft sample code is reference material only; Magic Control will contain a clean-room implementation, not copied vendor code. The completion routine now reads the completed report through the KMDF request buffer API, checks the completion status and bounds, and completes the original forwarded request exactly once with the lower driver's original status and information. This completion requirement was caught in source review and corrected. The pinned WDK compile must be rerun after this fix; cancellation, PnP/power transitions and removal behavior still need independent code review and runtime validation.


## Prototype implementation notes

The prototype's private device interface GUID is `{8F2B47A1-6B30-4D2D-9C6A-4E2B5F3A0D71}`. User mode retrieves one queued report at a time using a read-access-only buffered IOCTL. When the 32-slot ring is full, the oldest report is discarded and the drop counter increments. A companion read-only .NET client enumerates the private interface, opens it with read access only, and polls queued packets. The app's A1657 diagnostic reader now integrates the captured-report client and uses the direct HID read as a pump/fallback. The A1657 diagnostic reader now uses those exact-length captured copies when the interface is available, while a normal HID read remains active to drive the HID stack; it falls back to direct HID reads when the filter is absent. Packet parsing is covered by regression tests. The interface discoverability, polling behavior, access control and removal/reconnect behavior still require runtime verification on a disposable Windows test system and a real A1657. Source review confirms the KMDF default queue uses filter-driver defaults (non-power-managed), so this filter does not gate lower-stack I/O on its own D0 state. The driver has no private request-holding worker; forwarded requests are completed from the lower-target completion routine. KMDF's local I/O target lifecycle is relied upon for removal/cancellation, but those races are not considered validated without Driver Verifier and PnP/power hardware tests.

The prototype is deliberately unsigned. Its CI job compiles x64, validates the INF with the x64 InfVerif tool, generates an unsigned catalog, and uploads the SYS/INF/CAT package for inspection. It does not sign or install the driver and does not imply that Windows will load it. Installation is explicitly out of scope until code review, static analysis, disposable test-machine verification, rollback validation and Microsoft Hardware Dev Center signing are complete.

## A1657 multitouch mode-switch evidence

A public Linux HID implementation now provides device-specific protocol evidence for the Bluetooth Magic Mouse 2 (A1657):

- Product match: Magic Mouse 2 / A1657, Bluetooth VID/PID `0x004C:0x0269`.
- Input report `0x12` size is documented as either exactly 8 bytes (motion/buttons, no touch blocks) or `14 + 8*N` bytes for N touch blocks. The parser now accepts the 8-byte form, validates the longer form's 8-byte contact alignment, and rejects lengths 9–13.
- Feature report bytes: `F1 02 01` (report ID `0xF1`, payload `02 01`).
- Report type/request: HID Feature Report / SET_REPORT.
- Linux sends this request from its Magic Mouse driver and schedules a retry for Magic Mouse 2 after a transport `-EIO` response; its source comments explicitly note that some devices appear to switch mode despite returning an invalid-report response.
- The Linux driver also re-sends the enable report after resume because the mouse can leave multitouch mode during resume.

The same Linux source documents A1657 report `0x12` as either 8 bytes or `14 + 8*N` bytes. The app parser was corrected to accept the 8-byte motion/buttons-only form and to validate touch-block alignment for longer reports; regression tests cover 8-byte, 14-byte and malformed 9–13-byte cases.

This replaces the earlier “protocol not evidenced” blocker: the mode-switch command is publicly documented in Linux source. It does not prove Windows `HidD_SetFeature` or the Windows lower-filter path will behave identically. Magic Control now exposes a one-shot desktop action for this request. It is available only when exactly one A1657 Bluetooth HID collection (VID 0x004C / PID 0x0269, feature report length 3) is present. The user must click the button and confirm; the app sends `F1 02 01` with `HidD_SetFeature`, bounds the caller's wait to four seconds, and never sends it automatically on startup or resume. Because `HidD_SetFeature` is synchronous and is executed on a worker thread, this wait timeout does not guarantee native-I/O cancellation; the native call may remain pending after the UI receives a timeout. A Windows HID success is reported only as transport acceptance. The app explicitly requires an actual A1657 input report `0x12` before treating multitouch as active. Unsupported, ambiguous, timed-out or rejected requests are not reported as success. The command is never sent to A1644, USB Apple devices or unrelated collections. No physical A1657 test has been performed.

Reference: https://github.com/torvalds/linux/blob/master/drivers/hid/hid-magicmouse.c
