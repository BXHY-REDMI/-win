using System.Runtime.InteropServices;

namespace MagicControl.Services;

/// <summary>
/// Registers for Windows raw-input device arrival/removal notifications only.
/// It does not register for or consume keyboard or pointer input.
/// </summary>
public static class RawInputDeviceNotifications
{
    private const uint RidevDevNotify = 0x00002000;

    public static IReadOnlyList<string> Register(IntPtr windowHandle)
    {
        var failures = new List<string>();
        RegisterOne(0x01, 0x02, "mouse", windowHandle, failures);
        RegisterOne(0x01, 0x06, "keyboard", windowHandle, failures);
        RegisterOne(0x0D, 0x05, "digitizer touchpad", windowHandle, failures);
        return failures;
    }

    private static void RegisterOne(ushort usagePage, ushort usage, string name,
        IntPtr windowHandle, ICollection<string> failures)
    {
        var device = new RawInputDevice
        {
            UsagePage = usagePage,
            Usage = usage,
            Flags = RidevDevNotify,
            Target = windowHandle
        };

        if (!RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            failures.Add($"{name}: Win32 error {Marshal.GetLastWin32Error()}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(
        ref RawInputDevice devices, uint numberOfDevices, uint structureSize);
}
