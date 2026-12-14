using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MagicControl.Models;

namespace MagicControl.Services;

/// <summary>
/// Enumerates present HID interfaces and returns Apple USB/Bluetooth vendor collections
/// with their HID top-level usage and report lengths. Input reports are read only by the separate opt-in diagnostic reader.
/// </summary>
public sealed class HidDeviceDiscoveryService
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint OpenExisting = 3;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const ushort AppleUsbVendorId = 0x05AC;
    private const ushort AppleBluetoothSigVendorId = 0x004C;
    private const int ErrorNoMoreItems = 259;
    private const int StringBufferBytes = 512;
    private const int HidpStatusSuccess = 0x00110000;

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
                    var devInfo = new SpDeviceInfoData { Size = Marshal.SizeOf<SpDeviceInfoData>() };
                    if (!SetupDiGetDeviceInterfaceDetail(
                        deviceInfoSet, ref interfaceData, detailBuffer,
                        requiredSize, ref requiredSize, ref devInfo))
                        continue;

                    var path = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                    if (string.IsNullOrWhiteSpace(path))
                        continue;

                    var instanceId = ReadDeviceInstanceId(deviceInfoSet, ref devInfo);
                    if (string.IsNullOrWhiteSpace(instanceId))
                        continue;
                    var device = TryReadAppleDevice(path, instanceId);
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

    private static HidDeviceInfo? TryReadAppleDevice(string path, string deviceInstanceId)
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
            !IsAppleVendorId(attributes.VendorId))
            return null;

        var caps = ReadCapabilities(handle);
        var product = ReadHidString(handle, HidD_GetProductString);
        var manufacturer = ReadHidString(handle, HidD_GetManufacturerString);

        return new HidDeviceInfo(
            product,
            manufacturer,
            attributes.VendorId,
            attributes.ProductId,
            path,
            caps.UsagePage,
            caps.Usage,
            caps.InputReportByteLength,
            caps.OutputReportByteLength,
            caps.FeatureReportByteLength)
        {
            DeviceInstanceId = deviceInstanceId,
            ParentDeviceInstanceIds = ReadParentDeviceInstanceIds(deviceInstanceId)
        };
    }


    private static string ReadDeviceInstanceId(IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfo)
    {
        var buffer = new StringBuilder(512);
        return SetupDiGetDeviceInstanceId(deviceInfoSet, ref deviceInfo, buffer, buffer.Capacity, out _)
            ? buffer.ToString()
            : string.Empty;
    }

    private static IReadOnlyList<string> ReadParentDeviceInstanceIds(string instanceId)
    {
        var parents = new List<string>();
        if (CM_Locate_DevNode(out var devInst, instanceId, 0) != 0)
            return parents;

        for (var depth = 0; depth < 32; depth++)
        {
            if (CM_Get_Parent(out var parent, devInst, 0) != 0)
                break;
            devInst = parent;
            var buffer = new StringBuilder(512);
            if (CM_Get_Device_ID(devInst, buffer, (uint)buffer.Capacity, 0) != 0)
                break;
            parents.Add(buffer.ToString());
        }
        return parents;
    }

    private static bool IsAppleVendorId(ushort vendorId) =>
        vendorId is AppleUsbVendorId or AppleBluetoothSigVendorId;

    private static HidpCaps ReadCapabilities(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var preparsedData))
            return default;

        try
        {
            var status = HidP_GetCaps(preparsedData, out var caps);
            return status == HidpStatusSuccess ? caps : default;
        }
        finally
        {
            _ = HidD_FreePreparsedData(preparsedData);
        }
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
    private struct SpDeviceInfoData
    {
        public int Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public ushort Reserved0;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public ushort Reserved4;
        public ushort Reserved5;
        public ushort Reserved6;
        public ushort Reserved7;
        public ushort Reserved8;
        public ushort Reserved9;
        public ushort Reserved10;
        public ushort Reserved11;
        public ushort Reserved12;
        public ushort Reserved13;
        public ushort Reserved14;
        public ushort Reserved15;
        public ushort Reserved16;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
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

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(
        SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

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

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        ref int requiredSize, ref SpDeviceInfoData deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfoData,
        StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNode(out uint deviceInstance, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static extern int CM_Get_Parent(out uint parentDeviceInstance, uint deviceInstance, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID(uint deviceInstance, StringBuilder buffer, uint bufferLength, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);
}
