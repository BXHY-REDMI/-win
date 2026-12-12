namespace MagicControl.Models;

public sealed record HidDeviceInfo(
    string ProductName,
    string Manufacturer,
    ushort VendorId,
    ushort ProductId,
    string DevicePath)
{
    public string DisplayName =>
        string.IsNullOrWhiteSpace(ProductName) ? "Apple HID device" : ProductName;

    public string DeviceType
    {
        get
        {
            var name = DisplayName;
            if (name.Contains("Magic Mouse", StringComparison.OrdinalIgnoreCase))
                return "Magic Mouse";
            if (name.Contains("Magic Trackpad", StringComparison.OrdinalIgnoreCase))
                return "Magic Trackpad";
            if (name.Contains("Magic Keyboard", StringComparison.OrdinalIgnoreCase))
                return "Magic Keyboard";
            return "Apple HID device";
        }
    }
}
