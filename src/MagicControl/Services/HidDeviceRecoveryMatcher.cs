using MagicControl.Models;

namespace MagicControl.Services;

/// <summary>
/// Resolves a previously selected diagnostic collection after Windows reports
/// a device change. A reconnect is accepted only when its exact PnP identity
/// and HID collection identity produce one unambiguous match.
/// </summary>
public static class HidDeviceRecoveryMatcher
{
    public static HidDeviceInfo? FindUniqueMatch(
        HidDeviceInfo previousDevice,
        IEnumerable<HidDeviceInfo> presentDevices)
    {
        ArgumentNullException.ThrowIfNull(previousDevice);
        ArgumentNullException.ThrowIfNull(presentDevices);

        if (!previousDevice.SupportsInputDiagnostics ||
            string.IsNullOrWhiteSpace(previousDevice.DeviceInstanceId))
            return null;

        var matches = presentDevices
            .Where(device =>
                device.SupportsInputDiagnostics &&
                device.VendorId == previousDevice.VendorId &&
                device.ProductId == previousDevice.ProductId &&
                device.UsagePage == previousDevice.UsagePage &&
                device.Usage == previousDevice.Usage &&
                string.Equals(device.DeviceInstanceId, previousDevice.DeviceInstanceId,
                    StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();

        return matches.Length == 1 ? matches[0] : null;
    }
}
