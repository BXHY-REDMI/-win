using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MagicControl.Services;

public sealed class WindowsInputSettingsService
{
    private const uint SpiGetWheelScrollLines = 0x0068;
    private const uint SpiSetWheelScrollLines = 0x0069;
    private const uint SpiGetWheelScrollChars = 0x006C;
    private const uint SpiSetWheelScrollChars = 0x006D;
    private const uint SpiGetMouseSpeed = 0x0070;
    private const uint SpiSetMouseSpeed = 0x0071;
    private const uint SpiSetMouseButtonSwap = 0x0021;
    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendChange = 0x0002;

    public int VerticalScrollLines => ReadSystemParameter(SpiGetWheelScrollLines, 3);
    public int HorizontalScrollCharacters => ReadSystemParameter(SpiGetWheelScrollChars, 3);
    public int PointerSpeed => ReadSystemParameter(SpiGetMouseSpeed, 10);
    public bool AreMouseButtonsSwapped => GetSystemMetrics(23) != 0;

    public bool IsAppleWirelessMouseDriverInstalled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\AppleWirelessMouse", writable: false);
            return key is not null;
        }
    }

    public bool IsAppleTwoButtonClickEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Apple Inc.\Mouse", writable: false);
            return Convert.ToInt32(key?.GetValue("EnableTwoButtonClick", 0) ?? 0) != 0;
        }
    }

    public bool IsPrecisionTouchpadEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status", writable: false);
            return Convert.ToInt32(key?.GetValue("Enabled", 0) ?? 0) == 1;
        }
    }

    public void SetVerticalScrollLines(int value)
    {
        if (value is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(value));
        if (!SystemParametersInfoWithNull(SpiSetWheelScrollLines, (uint)value, IntPtr.Zero,
                SpifUpdateIniFile | SpifSendChange))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void SetHorizontalScrollCharacters(int value)
    {
        if (value is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(value));
        if (!SystemParametersInfoWithNull(SpiSetWheelScrollChars, (uint)value, IntPtr.Zero,
                SpifUpdateIniFile | SpifSendChange))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void SetPointerSpeed(int value)
    {
        if (value is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(value));
        var speed = value;
        if (!SystemParametersInfoSetMouseSpeed(SpiSetMouseSpeed, 0, ref speed,
                SpifUpdateIniFile | SpifSendChange))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void SetMouseButtonsSwapped(bool swapped)
    {
        if (!SystemParametersInfoWithNull(SpiSetMouseButtonSwap, swapped ? 1u : 0u, IntPtr.Zero,
                SpifUpdateIniFile | SpifSendChange))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void SetAppleTwoButtonClick(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Apple Inc.\Mouse", writable: true)
            ?? throw new InvalidOperationException("Unable to open Apple mouse preferences.");
        key.SetValue("EnableTwoButtonClick", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    public static void OpenTouchpadSettings() =>
        Process.Start(new ProcessStartInfo("explorer.exe", "ms-settings:devices-touchpad")
        {
            UseShellExecute = true
        });

    private static int ReadSystemParameter(uint action, int fallback) =>
        SystemParametersInfoGet(action, 0, out var value, 0) ? unchecked((int)value) : fallback;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoGet(uint action, uint parameter, out uint value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoWithNull(uint action, uint parameter, IntPtr value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoSetMouseSpeed(uint action, uint parameter, ref int value, uint flags);
}
