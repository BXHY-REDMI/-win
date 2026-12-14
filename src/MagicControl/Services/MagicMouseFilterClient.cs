using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MagicControl.Services;

public sealed record CapturedHidReport(uint Sequence, byte[] Data)
{
    public byte ReportId => Data.Length == 0 ? (byte)0 : Data[0];
}

public sealed record MagicMouseFilterStatus(
    uint Version, uint QueueCapacity, uint QueuedReports, uint DroppedReports, uint NextSequence);

/// <summary>
/// Read-only client for the optional A1657 KMDF filter interface.
/// The client never writes HID reports or sends configuration commands.
/// </summary>
public sealed class MagicMouseFilterClient : IDisposable
{
    public static readonly Guid DeviceInterfaceGuid =
        new("8F2B47A1-6B30-4D2D-9C6A-4E2B5F3A0D71");

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint IoctlGetNextReport = 0x00226000;
    private const uint IoctlGetStatus = 0x00226004;
    private const int ErrorNoMoreItems = 259;
    private const int ErrorDeviceNotConnected = 1167;
    private const int PacketHeaderLength = 8;
    private const int StatusPacketLength = 20;
    private const int MaximumReportLength = 256;
    private SafeFileHandle? _handle;
    private string? _openedDevicePath;
    private string? _openedDeviceInstanceId;

    public bool IsOpen => _handle is { IsInvalid: false, IsClosed: false };

    public static bool IsFilterDevnodeAssociated(
        MagicControl.Models.HidDeviceInfo selectedDevice,
        string filterDeviceInstanceId)
    {
        ArgumentNullException.ThrowIfNull(selectedDevice);
        if (string.IsNullOrWhiteSpace(filterDeviceInstanceId) ||
            string.IsNullOrWhiteSpace(selectedDevice.DeviceInstanceId))
            return false;

        return string.Equals(selectedDevice.DeviceInstanceId, filterDeviceInstanceId,
                   StringComparison.OrdinalIgnoreCase) ||
               selectedDevice.ParentDeviceInstanceIds.Any(parent =>
                   string.Equals(parent, filterDeviceInstanceId, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsUniqueSelectedDevice(
        MagicControl.Models.HidDeviceInfo selectedDevice,
        IReadOnlyList<MagicControl.Models.HidDeviceInfo> presentDevices)
    {
        ArgumentNullException.ThrowIfNull(selectedDevice);
        ArgumentNullException.ThrowIfNull(presentDevices);
        if (!MagicControl.Protocol.MagicMouseTouchProcessor.IsSupportedDevice(selectedDevice))
            return false;

        var supported = presentDevices
            .Where(MagicControl.Protocol.MagicMouseTouchProcessor.IsSupportedDevice)
            .ToArray();
        // The UI selection may be older than this fresh PnP scan. Require both
        // the interface path and devnode instance ID to match so a re-enumerated
        // or replaced device cannot inherit a stale parent-chain association.
        return supported.Length == 1 &&
               !string.IsNullOrWhiteSpace(selectedDevice.DeviceInstanceId) &&
               string.Equals(supported[0].DevicePath, selectedDevice.DevicePath,
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(supported[0].DeviceInstanceId, selectedDevice.DeviceInstanceId,
                   StringComparison.OrdinalIgnoreCase);
    }

    public bool TryOpen(MagicControl.Models.HidDeviceInfo selectedDevice)
    {
        ArgumentNullException.ThrowIfNull(selectedDevice);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsOpen)
        {
            if (string.Equals(_openedDevicePath, selectedDevice.DevicePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_openedDeviceInstanceId, selectedDevice.DeviceInstanceId, StringComparison.OrdinalIgnoreCase))
                return true;

            // A client can be reused after the UI changes its selection. Never
            // keep returning a handle that was proven for a different HID devnode.
            DisposeHandle();
        }
        else
        {
            DisposeHandle();
        }

        // The filter interface is tied to its SetupAPI devnode. Match that
        // devnode to the selected HID collection itself or one of its actual
        // ConfigMgr parent devnodes; never infer association from enumeration order.
        var presentDevices = new HidDeviceDiscoveryService().ScanAppleDevices();
        if (!IsUniqueSelectedDevice(selectedDevice, presentDevices))
            return false;

        // Use the fresh scan's parent chain, not the UI's potentially stale
        // snapshot. The path + instance-ID check above proves this is the same
        // selected HID devnode while refreshing its current PnP ancestry.
        var currentSelectedDevice = presentDevices.Single(device =>
            MagicControl.Protocol.MagicMouseTouchProcessor.IsSupportedDevice(device) &&
            string.Equals(device.DevicePath, selectedDevice.DevicePath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(device.DeviceInstanceId, selectedDevice.DeviceInstanceId, StringComparison.OrdinalIgnoreCase));

        var interfaceGuid = DeviceInterfaceGuid;
        var deviceInfoSet = SetupDiGetClassDevs(
            ref interfaceGuid, IntPtr.Zero, IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);
        if (deviceInfoSet == InvalidHandleValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Unable to enumerate the Magic Control HID filter interface.");

        string? uniqueInterfacePath = null;
        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new SpDeviceInterfaceData
                {
                    Size = Marshal.SizeOf<SpDeviceInterfaceData>()
                };

                if (!SetupDiEnumDeviceInterfaces(
                    deviceInfoSet, IntPtr.Zero, ref interfaceGuid, index, ref interfaceData))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems)
                        break;
                    throw new Win32Exception(error,
                        "Failed while enumerating the Magic Control HID filter interface.");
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

                    var filterInstanceId = ReadDeviceInstanceId(deviceInfoSet, ref devInfo);
                    if (!IsFilterDevnodeAssociated(currentSelectedDevice, filterInstanceId))
                        continue;

                    // The exact PnP ancestor relationship is required; more than one
                    // matching interface remains ambiguous and fails closed.
                    if (uniqueInterfacePath is not null)
                        return false;
                    uniqueInterfacePath = path;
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

        if (string.IsNullOrWhiteSpace(uniqueInterfacePath))
            return false;

        var candidate = CreateFile(
            uniqueInterfacePath, GenericRead, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (candidate.IsInvalid)
        {
            candidate.Dispose();
            return false;
        }

        _handle = candidate;
        _openedDevicePath = selectedDevice.DevicePath;
        _openedDeviceInstanceId = selectedDevice.DeviceInstanceId;
        return true;
    }

    /// <summary>
    /// Reads one already-captured report. False means no report is queued or
    /// the optional signed filter is not installed/available.
    /// </summary>
    public bool TryReadNextReport(out CapturedHidReport? report)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        report = null;

        if (!IsOpen || _handle is null)
            return false;

        var buffer = new byte[PacketHeaderLength + MaximumReportLength];
        if (!DeviceIoControl(
            _handle, IoctlGetNextReport, IntPtr.Zero, 0,
            buffer, (uint)buffer.Length, out var bytesReturned, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNoMoreItems)
                return false;
            if (error == ErrorDeviceNotConnected)
            {
                DisposeHandle();
                return false;
            }

            throw new Win32Exception(error,
                "Unable to read a captured Magic Mouse HID report.");
        }

        if (!TryParsePacket(buffer, bytesReturned, out report))
            throw new InvalidDataException(
                "The Magic Control HID filter returned a malformed report packet.");

        return true;
    }

    /// <summary>Reads queue diagnostics from protocol version 1 of the optional filter.</summary>
    public bool TryGetStatus(out MagicMouseFilterStatus? status)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        status = null;
        if (!IsOpen || _handle is null)
            return false;

        var buffer = new byte[StatusPacketLength];
        if (!DeviceIoControl(
            _handle, IoctlGetStatus, IntPtr.Zero, 0,
            buffer, (uint)buffer.Length, out var bytesReturned, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorDeviceNotConnected)
            {
                DisposeHandle();
                return false;
            }

            throw new Win32Exception(error,
                "Unable to read Magic Mouse HID filter status.");
        }

        if (!TryParseStatusPacket(buffer, bytesReturned, out status))
            throw new InvalidDataException(
                "The Magic Control HID filter returned a malformed status packet.");

        return true;
    }

    public static bool TryParseStatusPacket(
        ReadOnlySpan<byte> packet, uint bytesReturned, out MagicMouseFilterStatus? status)
    {
        status = null;
        if (bytesReturned != StatusPacketLength || packet.Length < StatusPacketLength)
            return false;

        var version = BitConverter.ToUInt32(packet[..4]);
        var capacity = BitConverter.ToUInt32(packet.Slice(4, 4));
        var queued = BitConverter.ToUInt32(packet.Slice(8, 4));
        var dropped = BitConverter.ToUInt32(packet.Slice(12, 4));
        var sequence = BitConverter.ToUInt32(packet.Slice(16, 4));
        if (version != 1 || capacity is 0 or > 4096 || queued > capacity)
            return false;

        status = new MagicMouseFilterStatus(version, capacity, queued, dropped, sequence);
        return true;
    }

    public static bool TryParsePacket(
        ReadOnlySpan<byte> packet, uint bytesReturned, out CapturedHidReport? report)
    {
        report = null;
        if (bytesReturned < PacketHeaderLength ||
            bytesReturned > PacketHeaderLength + MaximumReportLength ||
            packet.Length < bytesReturned)
            return false;

        var length = BitConverter.ToUInt32(packet[..4]);
        var sequence = BitConverter.ToUInt32(packet.Slice(4, 4));
        if (length is < 2 or > MaximumReportLength ||
            bytesReturned != PacketHeaderLength + length)
            return false;

        var data = packet.Slice(PacketHeaderLength, (int)length).ToArray();
        if (data[0] is not (0x12 or 0x90))
            return false;

        report = new CapturedHidReport(sequence, data);
        return true;
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        DisposeHandle();
        GC.SuppressFinalize(this);
    }

    private void DisposeHandle()
    {
        _handle?.Dispose();
        _handle = null;
        _openedDevicePath = null;
        _openedDeviceInstanceId = null;
    }

    private static readonly IntPtr InvalidHandleValue = new(-1);

    private static string ReadDeviceInstanceId(IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfo)
    {
        var buffer = new System.Text.StringBuilder(512);
        return SetupDiGetDeviceInstanceId(deviceInfoSet, ref deviceInfo, buffer, buffer.Capacity, out _)
            ? buffer.ToString()
            : string.Empty;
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
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public UIntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW",
        CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        ref int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW",
        CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        ref int requiredSize, ref SpDeviceInfoData deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SpDeviceInfoData deviceInfoData,
        System.Text.StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint controlCode,
        IntPtr inputBuffer, uint inputBufferSize,
        [Out] byte[] outputBuffer, uint outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}
