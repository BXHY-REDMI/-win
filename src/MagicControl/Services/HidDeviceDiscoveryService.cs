using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MagicControl.Models;

namespace MagicControl.Services;

/// <summary>
/// Enumerates present HID interfaces and returns interfaces whose HID attributes
/// identify Apple (VID 0x05AC). This is discovery only; it does not read input reports.
/// </summary>
public sealed class HidDeviceDiscoveryService
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint OpenExisting = 3;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const ushort AppleVendorId = 0x05AC;
    private const int ErrorNoMoreItems = 259;
    private const int StringBufferBytes = 512;

    public IReadOnlyList<HidDeviceInfo> ScanAppleDevices()
    {
        HidD_GetHidGuid(out var hidGuid);
        var deviceInfoSet = SetupDiGetClassDevs(
            ref hidGuid, IntPtr.Zero, IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);

        if (deviceInfoSet == InvalidHandleValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to enumerate HID interfaces.");

        var devices = new List<HidDeviceInfo>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new SpDeviceInterfaceData
                {
                    cbSize = Marshal.SizeOf<SpDeviceInterfaceData>()
                };

                if (!SetupDiEnumDeviceInterfaces(
                    deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems)
                        break;
                    throw new Win32Exception(error, "Failed while enumerating HID interfaces.");
                }

                var requiredSize = 0;
                _ = SetupDiGetDeviceInterfaceDetail(
                    deviceInfoSet, ref interfaceData, IntPtr.Zero, 0,
                    ref requiredSize, IntPtr.Zero);

                if (requiredSize <= 4)
                    continue;

                var detailBuffer = Marshal.AllocHGlobal(requiredSize);
                try
                {
                    Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(
                        deviceInfoSet, ref interfaceData, detailBuffer,
                        requiredSize, ref requiredSize, IntPtr.Zero))
                        continue;

                    var path = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                    if (string.IsNullOrWhiteSpace(path))
                        continue;

                    var device = TryReadAppleDevice(path);
                    if (device is not null)
                        devices.Add(device);
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return devices
            .OrderBy(d => d.DeviceType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static HidDeviceInfo? TryReadAppleDevice(string path)
    {
        using var handle = CreateFile(
            path, 0, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);

        if (handle.IsInvalid)
            return null;

        var attributes = new HidAttributes
        {
            Size = Marshal.SizeOf<HidAttributes>()
        };

        if (!HidD_GetAttributes(handle, ref attributes) ||
            attributes.VendorId != AppleVendorId)
            return null;

        var product = ReadHidString(handle, HidD_GetProductString);
        var manufacturer = ReadHidString(handle, HidD_GetManufacturerString);

        return new HidDeviceInfo(
            product,
            manufacturer,
            attributes.VendorId,
            attributes.ProductId,
            path);
    }

    private static string ReadHidString(SafeFileHandle handle, HidStringReader reader)
    {
        var buffer = Marshal.AllocHGlobal(StringBufferBytes);
        try
        {
            for (var offset = 0; offset < StringBufferBytes; offset += IntPtr.Size)
                Marshal.WriteIntPtr(buffer, offset, IntPtr.Zero);

            if (!reader(handle, buffer, StringBufferBytes))
                return string.Empty;

            return Marshal.PtrToStringUni(buffer)?.TrimEnd('\0') ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private delegate bool HidStringReader(SafeFileHandle handle, IntPtr buffer, int bufferLength);

    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public UIntPtr Reserved;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(
        SafeFileHandle hidDeviceObject, ref HidAttributes attributes);

    [DllImport("hid.dll", EntryPoint = "HidD_GetProductString", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetProductString(
        SafeFileHandle hidDeviceObject, IntPtr buffer, int bufferLength);

    [DllImport("hid.dll", EntryPoint = "HidD_GetManufacturerString", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetManufacturerString(
        SafeFileHandle hidDeviceObject, IntPtr buffer, int bufferLength);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        ref int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);
}
