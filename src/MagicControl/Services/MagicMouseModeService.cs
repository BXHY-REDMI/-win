using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MagicControl.Models;

namespace MagicControl.Services;

public enum A1657ModeCommandStatus
{
    AcceptedByHidStack,
    DeviceNotFound,
    UnsupportedCollection,
    AmbiguousCollection,
    DeviceOpenFailed,
    RejectedByDevice,
    TimedOut
}

public sealed record A1657ModeCommandResult(
    A1657ModeCommandStatus Status,
    string Message,
    int? NativeErrorCode = null)
{
    public bool WasAccepted => Status == A1657ModeCommandStatus.AcceptedByHidStack;
}

/// <summary>
/// Explicit, one-shot A1657 Bluetooth multitouch-mode request.
/// Never runs at startup and never targets A1644 or another Apple device.
/// A successful HidD_SetFeature call is transport acceptance, not proof that
/// the device entered multitouch mode; an A1657 0x12 input report is required
/// for end-to-end confirmation.
/// </summary>
public sealed class MagicMouseModeService
{
    private const ushort A1657BluetoothVendorId = 0x004C;
    private const ushort A1657ProductId = 0x0269;
    private const ushort ExpectedFeatureReportLength = 3;

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    private static readonly TimeSpan FeatureReportTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Builds the Linux-documented A1657 feature report only for the exact
    /// Bluetooth vendor/product and a top-level collection with a 3-byte feature
    /// report. This pure method is safe to exercise in tests.
    /// </summary>
    public static bool TryBuildA1657MultitouchEnableReport(
        HidDeviceInfo device, out byte[] report)
    {
        report = Array.Empty<byte>();
        if (device.VendorId != A1657BluetoothVendorId ||
            device.ProductId != A1657ProductId ||
            device.FeatureReportLength != ExpectedFeatureReportLength)
            return false;

        report = new byte[] { 0xF1, 0x02, 0x01 };
        return true;
    }

    public async Task<A1657ModeCommandResult> EnableA1657MultitouchAsync(
        IEnumerable<HidDeviceInfo> devices,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var presentA1657 = devices
            .Where(d => d.VendorId == A1657BluetoothVendorId &&
                        d.ProductId == A1657ProductId)
            .ToArray();

        if (presentA1657.Length == 0)
        {
            return new A1657ModeCommandResult(
                A1657ModeCommandStatus.DeviceNotFound,
                "No Apple Magic Mouse 2 (A1657) Bluetooth HID collection is currently present.");
        }

        var candidates = presentA1657
            .Where(d => TryBuildA1657MultitouchEnableReport(d, out _))
            .ToArray();

        if (candidates.Length == 0)
        {
            return new A1657ModeCommandResult(
                A1657ModeCommandStatus.UnsupportedCollection,
                "A1657 is present, but no A1657 HID collection with the expected 3-byte feature report was found. No command was sent.");
        }

        if (candidates.Length != 1)
        {
            return new A1657ModeCommandResult(
                A1657ModeCommandStatus.AmbiguousCollection,
                "More than one matching A1657 HID collection was found. No command was sent to avoid duplicate or misdirected feature reports.");
        }

        _ = TryBuildA1657MultitouchEnableReport(candidates[0], out var command);
        return await SendFeatureReportAsync(candidates[0], command, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<A1657ModeCommandResult> SendFeatureReportAsync(
        HidDeviceInfo device, byte[] command, CancellationToken cancellationToken)
    {
        SafeFileHandle? handle = null;
        byte[]? reportBuffer = null;
        var deferredBufferClear = false;

        try
        {
            handle = CreateFile(
                device.DevicePath,
                GenericRead | GenericWrite,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                return new A1657ModeCommandResult(
                    A1657ModeCommandStatus.DeviceOpenFailed,
                    "Windows could not open the A1657 HID collection for a feature report.",
                    error);
            }

            reportBuffer = new byte[device.FeatureReportLength];
            Buffer.BlockCopy(command, 0, reportBuffer, 0, command.Length);

            var activeHandle = handle;
            var activeBuffer = reportBuffer;
            var sendTask = Task.Run(() =>
            {
                var succeeded = HidD_SetFeature(
                    activeHandle, activeBuffer, activeBuffer.Length);
                return (Succeeded: succeeded, Error: succeeded ? 0 : Marshal.GetLastWin32Error());
            }, CancellationToken.None);

            // This bounds how long the caller waits. HidD_SetFeature is a
            // synchronous native call and this timeout does not cancel that call.
            var timeoutTask = Task.Delay(FeatureReportTimeout, cancellationToken);
            var completed = await Task.WhenAny(sendTask, timeoutTask).ConfigureAwait(false);

            if (completed != sendTask)
            {
                handle.Dispose();
                handle = null;
                deferredBufferClear = true;
                _ = sendTask.ContinueWith(
                    _ => Array.Clear(activeBuffer, 0, activeBuffer.Length),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                cancellationToken.ThrowIfCancellationRequested();
                return new A1657ModeCommandResult(
                    A1657ModeCommandStatus.TimedOut,
                    "The four-second wait expired before Windows HID completed the synchronous request. The native call may still be pending; device mode is unconfirmed. Do not treat this as a successful mode change.");
            }

            var result = await sendTask.ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return new A1657ModeCommandResult(
                    A1657ModeCommandStatus.RejectedByDevice,
                    "Windows HID rejected the A1657 feature report. Multitouch mode was not confirmed.",
                    result.Error);
            }

            return new A1657ModeCommandResult(
                A1657ModeCommandStatus.AcceptedByHidStack,
                "Windows HID accepted the A1657 multitouch feature report. This does not prove the mouse changed modes; confirm by observing an A1657 input report with ID 0x12.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return new A1657ModeCommandResult(
                A1657ModeCommandStatus.DeviceOpenFailed,
                $"The A1657 feature-report request failed: {ex.Message}",
                ex is Win32Exception win32 ? win32.NativeErrorCode : null);
        }
        finally
        {
            handle?.Dispose();
            if (!deferredBufferClear && reportBuffer is not null)
                Array.Clear(reportBuffer, 0, reportBuffer.Length);
            Array.Clear(command, 0, command.Length);
        }
    }

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(
        SafeFileHandle hidDeviceObject,
        [In] byte[] reportBuffer,
        int reportBufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);
}
