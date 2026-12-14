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
                0x030D => "妙控鼠标（第一代，PID 型号匹配）",
                0x0269 => "妙控鼠标 2（A1657，PID 型号匹配）",
                0x0310 => "Apple 无线鼠标（PID 0310，具体型号未确认）",
                0x0323 => "妙控鼠标（USB‑C，2024，PID 型号匹配）",
                0x030E => "妙控板（第一代，PID 型号匹配）",
                0x0265 => "妙控板 2（PID 型号匹配）",
                0x0267 => "妙控键盘（第一代 A1644，PID 型号匹配）",
                0x026C => "妙控键盘（带数字键盘，PID 型号匹配）",
                0x029A => "妙控键盘（带 Touch ID，PID 型号匹配）",
                0x029C => "妙控键盘（第二代，PID 型号匹配）",
                0x029F => "妙控键盘（带 Touch ID 和数字键盘，PID 型号匹配）",
                _ => null
            };
        }
    }

    public string DisplayName =>
        KnownModel ??
        (!string.IsNullOrWhiteSpace(ProductName) ? ProductName : "Apple HID 设备");

    public string DeviceType
    {
        get
        {
            if (UsagePage == 0x0D && Usage == 0x05)
                return "触控板集合";
            if (UsagePage == 0x01 && Usage == 0x02)
                return "鼠标集合";
            if (UsagePage == 0x01 && Usage == 0x06)
                return "键盘集合";

            if (VendorId is 0x05AC or 0x004C)
            {
                if (ProductId is 0x030D or 0x0269 or 0x0310 or 0x0323)
                    return "妙控鼠标（其他 HID 集合）";
                if (ProductId is 0x030E or 0x0265 or 0x0324)
                    return "妙控板（其他 HID 集合）";
                if (ProductId is 0x0267 or 0x026C or 0x029A or 0x029C or 0x029F)
                    return "妙控键盘（其他 HID 集合）";
            }
            return "Apple HID 集合";
        }
    }

    public bool SupportsInputDiagnostics =>
        (UsagePage == 0x01 && Usage == 0x02) ||
        (UsagePage == 0x0D && Usage == 0x05);

    public string UsageDescription => $"用途页 0x{UsagePage:X4} / 用途 0x{Usage:X4}";
}
