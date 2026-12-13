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
    public string DisplayName =>
        string.IsNullOrWhiteSpace(ProductName) ? "Apple HID device" : ProductName;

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
