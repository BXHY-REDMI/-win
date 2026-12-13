using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MagicControl.Models;

namespace MagicControl.Services;

public sealed record DeviceBatteryStatus(string DeviceName, int Percentage);

/// <summary>
/// Reads the battery percentage Windows exposes for connected Bluetooth device nodes.
/// It does not send undocumented HID commands or infer a percentage when Windows has none.
/// </summary>
public sealed class BluetoothBatteryService
{
    private static readonly Guid BatteryPropertyGuid = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
    private static readonly Guid FriendlyNamePropertyGuid = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    private const uint PresentOnly = 0x00000100;
    private const uint PropertyTypeUInt32 = 0x00000007;
    private const uint PropertyTypeString = 0x00000012;
    private const int CrSuccess = 0;
    private const int CrBufferSmall = 0x1A;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private static readonly TimeSpan BatteryReadTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Reads the known 2024 Magic Mouse battery input collection only.
    /// Report 0x90 has status at offset 1 and percentage at offset 2.
    /// All report bytes are discarded immediately after extracting the percentage.
    /// </summary>
    public async Task<DeviceBatteryStatus?> TryReadMagicMouse2024BatteryAsync(
        IEnumerable<HidDeviceInfo> devices, CancellationToken cancellationToken = default)
    {
        var candidates = devices.Where(d =>
            (d.VendorId is 0x05AC or 0x004C) &&
            d.ProductId == 0x0323 &&
            d.UsagePage == 0xFF00 &&
            d.Usage == 0x0014 &&
            d.InputReportLength is >= 3 and <= 64).ToArray();

        foreach (var device in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SafeFileHandle? handle = null;
            FileStream? stream = null;
            var buffer = new byte[device.InputReportLength];
            try
            {
                handle = CreateFile(device.DevicePath, GenericRead,
                    FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting,
                    FileFlagOverlapped, IntPtr.Zero);
                if (handle.IsInvalid)
                    continue;

                stream = new FileStream(handle, FileAccess.Read, bufferSize: buffer.Length, isAsync: true);
                handle = null;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(BatteryReadTimeout);
                var bytesRead = await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                if (bytesRead >= 3 && buffer[0] == 0x90 && buffer[2] <= 100)
                    return new DeviceBatteryStatus("Magic Mouse USB-C (2024)", buffer[2]);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // No battery report arrived during this short probe window.
            }
            catch (IOException)
            {
                // The collection may be unavailable in the current transport/driver mode.
            }
            catch (Win32Exception)
            {
                // Device access is unavailable for this collection.
            }
            finally
            {
                Array.Clear(buffer, 0, buffer.Length);
                stream?.Dispose();
                handle?.Dispose();
            }
        }

        return null;
    }

    /// <summary>
    /// Experimental, read-only Bluetooth GET_REPORT probe for Magic Mouse 2 (A1657).
    /// Linux HID transport evidence identifies input report 0x90 with status byte 0x04
    /// and capacity at byte offset 2. Windows transport behavior still requires
    /// validation on a real A1657; unsupported collections simply return no value.
    /// </summary>
    public async Task<DeviceBatteryStatus?> TryReadMagicMouse2BatteryAsync(
        IEnumerable<HidDeviceInfo> devices, CancellationToken cancellationToken = default)
    {
        var candidates = devices.Where(d =>
            d.VendorId == 0x004C &&
            d.ProductId == 0x0269 &&
            d.UsagePage == 0xFF00 &&
            d.InputReportLength is >= 3 and <= 64).ToArray();

        foreach (var device in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SafeFileHandle? handle = null;
            var buffer = new byte[device.InputReportLength];
            var deferredBufferClear = false;
            try
            {
                handle = CreateFile(device.DevicePath, GenericRead,
                    FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting,
                    0, IntPtr.Zero);
                if (handle.IsInvalid)
                    continue;

                var activeHandle = handle;
                var readTask = Task.Run(() =>
                    HidD_GetInputReport(activeHandle, buffer, buffer.Length));

                var timeoutTask = Task.Delay(BatteryReadTimeout, cancellationToken);
                var completed = await Task.WhenAny(readTask, timeoutTask).ConfigureAwait(false);
                if (completed != readTask)
                {
                    handle.Dispose();
                    handle = null;
                    deferredBufferClear = true;
                    _ = readTask.ContinueWith(_ => Array.Clear(buffer, 0, buffer.Length),
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    cancellationToken.ThrowIfCancellationRequested();
                    continue;
                }

                if (await readTask.ConfigureAwait(false) &&
                    buffer[0] == 0x90 &&
                    buffer[1] == 0x04 &&
                    buffer[2] <= 100)
                {
                    return new DeviceBatteryStatus("Magic Mouse 2 (A1657)", buffer[2]);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
            {
                // Bluetooth GET_REPORT may not be implemented by the active Windows HID stack.
            }
            finally
            {
                if (!deferredBufferClear)
                    Array.Clear(buffer, 0, buffer.Length);
                handle?.Dispose();
            }
        }

        return null;
    }

    public IReadOnlyList<DeviceBatteryStatus> ReadAppleDeviceBatteries()
    {
        var lengthResult = CM_Get_Device_ID_List_SizeW(out var length, null, PresentOnly);
        if (lengthResult != CrSuccess || length == 0)
            return Array.Empty<DeviceBatteryStatus>();

        var buffer = new StringBuilder(checked((int)length));
        var listResult = CM_Get_Device_ID_ListW(null, buffer, length, PresentOnly);
        if (listResult != CrSuccess)
            return Array.Empty<DeviceBatteryStatus>();

        var results = new List<DeviceBatteryStatus>();
        foreach (var instanceId in buffer.ToString().Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = ReadStringProperty(instanceId, FriendlyNamePropertyGuid, 14)
                ?? InferName(instanceId);

            if (!LooksLikeAppleMagicDevice(instanceId) &&
                (name is null || !name.Contains("Magic", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (string.IsNullOrWhiteSpace(name) ||
                !(name.Contains("Magic Mouse", StringComparison.OrdinalIgnoreCase) ||
                  name.Contains("Magic Trackpad", StringComparison.OrdinalIgnoreCase) ||
                  name.Contains("Magic Keyboard", StringComparison.OrdinalIgnoreCase)))
                continue;

            var battery = ReadUInt32Property(instanceId, BatteryPropertyGuid, 2);
            if (battery is >= 0 and <= 100)
                results.Add(new DeviceBatteryStatus(name, (int)battery.Value));
        }

        return results
            .GroupBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToArray();
    }

    private static bool LooksLikeAppleMagicDevice(string instanceId) =>
        instanceId.Contains("VID_05AC", StringComparison.OrdinalIgnoreCase) ||
        instanceId.Contains("VID&0001004C", StringComparison.OrdinalIgnoreCase) ||
        instanceId.Contains("VID_004C", StringComparison.OrdinalIgnoreCase);

    private static string? InferName(string instanceId)
    {
        if (instanceId.Contains("PID_0269", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_030D", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_0323", StringComparison.OrdinalIgnoreCase))
            return "Magic Mouse";
        if (instanceId.Contains("PID_0265", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_030E", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_0324", StringComparison.OrdinalIgnoreCase))
            return "Magic Trackpad";
        if (instanceId.Contains("PID_0267", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_026C", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_029A", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_029C", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("PID_029F", StringComparison.OrdinalIgnoreCase))
            return "Magic Keyboard";
        return null;
    }

    private static string? ReadStringProperty(string instanceId, Guid formatId, uint propertyId)
    {
        if (!TryLocate(instanceId, out var devInst))
            return null;

        var key = new DevPropKey { FormatId = formatId, PropertyId = propertyId };
        uint type = 0, size = 0;
        var result = CM_Get_DevNode_PropertyW(devInst, ref key, out type, IntPtr.Zero, ref size, 0);
        if (result != CrBufferSmall || size < 2 || size > 4096 || type != PropertyTypeString)
            return null;

        var memory = Marshal.AllocHGlobal((int)size);
        try
        {
            result = CM_Get_DevNode_PropertyW(devInst, ref key, out type, memory, ref size, 0);
            return result == CrSuccess ? Marshal.PtrToStringUni(memory)?.TrimEnd('\0') : null;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static uint? ReadUInt32Property(string instanceId, Guid formatId, uint propertyId)
    {
        if (!TryLocate(instanceId, out var devInst))
            return null;

        var key = new DevPropKey { FormatId = formatId, PropertyId = propertyId };
        uint type = 0, size = 0;
        var result = CM_Get_DevNode_PropertyW(devInst, ref key, out type, IntPtr.Zero, ref size, 0);
        if (result != CrBufferSmall || size != sizeof(uint) || type != PropertyTypeUInt32)
            return null;

        var memory = Marshal.AllocHGlobal(sizeof(uint));
        try
        {
            result = CM_Get_DevNode_PropertyW(devInst, ref key, out type, memory, ref size, 0);
            return result == CrSuccess ? unchecked((uint)Marshal.ReadInt32(memory)) : null;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static bool TryLocate(string instanceId, out uint devInst) =>
        CM_Locate_DevNodeW(out devInst, instanceId, 0) == CrSuccess;

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetInputReport(
        SafeFileHandle hidDeviceObject, [Out] byte[] reportBuffer, int reportBufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    private static extern int CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    private static extern int CM_Get_Device_ID_ListW(string? filter, StringBuilder buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern int CM_Get_DevNode_PropertyW(
        uint devInst, ref DevPropKey propertyKey, out uint propertyType,
        IntPtr buffer, ref uint bufferSize, uint flags);
}
