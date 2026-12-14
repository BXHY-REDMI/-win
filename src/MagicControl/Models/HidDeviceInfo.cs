namespace MagicControl.Models;

public sealed record HidDeviceInfo(
    string ProductName,
    string Manufacturer,
    ushort VendorId,
    ushort ProductId,
    string DevicePath,
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    ushort FeatureReportLength)
{
    public string DeviceInstanceId { get; init; } = string.Empty;
    public IReadOnlyList<string> ParentDeviceInstanceIds { get; init; } = Array.Empty<string>();
    public string? KnownModel
    {
        get
        {
            if (VendorId is not (0x05AC or 0x004C))
                return null;

            return ProductId switch
            {
                0x030D => "Magic Mouse (1st generation, PID match)",
                0x0269 => "Magic Mouse 2 (A1657, PID match)",
                0x0310 => "Apple Wireless Mouse (PID 0310; exact model unconfirmed)",
                0x0323 => "Magic Mouse USB-C (2024, PID match)",
                0x030E => "Magic Trackpad (1st generation, PID match)",
                0x0265 => "Magic Trackpad 2 (PID match)",
                0x0267 => "Magic Keyboard (1st generation, A1644, PID match)",
                0x026C => "Magic Keyboard with Numeric Keypad (PID match)",
                0x029A => "Magic Keyboard with Touch ID (PID match)",
                0x029C => "Magic Keyboard (2nd generation, PID match)",
                0x029F => "Magic Keyboard with Touch ID and Numeric Keypad (PID match)",
                _ => null
            };
        }
    }

    public string DisplayName =>
        KnownModel ??
        (!string.IsNullOrWhiteSpace(ProductName) ? ProductName : "Apple HID device");

    public string DeviceType
    {
        get
        {
            if (UsagePage == 0x0D && Usage == 0x05)
                return "Trackpad collection";
            if (UsagePage == 0x01 && Usage == 0x02)
                return "Mouse collection";
            if (UsagePage == 0x01 && Usage == 0x06)
                return "Keyboard collection";

            var name = DisplayName;
            if (name.Contains("Magic Mouse", StringComparison.OrdinalIgnoreCase))
                return "Magic Mouse (name match)";
            if (name.Contains("Magic Trackpad", StringComparison.OrdinalIgnoreCase))
                return "Magic Trackpad (name match)";
            if (name.Contains("Magic Keyboard", StringComparison.OrdinalIgnoreCase))
                return "Magic Keyboard (name match)";
            return "Apple HID collection";
        }
    }

    public bool SupportsInputDiagnostics =>
        (UsagePage == 0x01 && Usage == 0x02) ||
        (UsagePage == 0x0D && Usage == 0x05);

    public string UsageDescription => $"Page 0x{UsagePage:X4} / Usage 0x{Usage:X4}";
}
