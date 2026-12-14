using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MagicControl.Models;
using MagicControl.Protocol;

namespace MagicControl.Services;

/// <summary>
/// Reads and immediately discards input reports from an explicitly selected
/// Apple mouse or trackpad HID collection. Raw report bytes are never exposed
/// or persisted by this diagnostic service.
/// </summary>
public sealed class HidInputReportReader : IAsyncDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int MinimumReportLength = 2;
    private const int MaximumReportLength = 4096;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private FileStream? _stream;
    private CancellationTokenSource? _cancellation;
    private Task? _readerTask;
    private bool _disposed;
    private MagicMouseTouchProcessor? _touchProcessor;

    public bool IsUsingFilterCapture { get; private set; }
    public long SessionId => Interlocked.Read(ref _sessionId);
    private long _sessionId;

    public event EventHandler<HidInputReportEventArgs>? ReportRead;
    public event EventHandler<HidInputReadErrorEventArgs>? ReadError;
    public event EventHandler<MagicMouseTouchFrameEventArgs>? TouchFrameReceived;
    public event EventHandler<MagicMouseGestureEventArgs>? GestureRecognized;

    public async Task StartAsync(HidDeviceInfo device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        cancellationToken.ThrowIfCancellationRequested();

        if (!device.SupportsInputDiagnostics)
            throw new NotSupportedException("Input diagnostics are limited to mouse and trackpad HID collections.");

        if (device.InputReportLength is < MinimumReportLength or > MaximumReportLength)
            throw new InvalidOperationException(
                $"The HID input report length ({device.InputReportLength}) is outside the supported range.");

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_readerTask is { IsCompleted: false })
                throw new InvalidOperationException("Input diagnostics are already running.");

            await CleanupCompletedSessionAsync().ConfigureAwait(false);

            var handle = CreateFile(
                device.DevicePath,
                GenericRead,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                FileFlagOverlapped,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error, "Unable to open the selected HID collection for input diagnostics.");
            }

            FileStream stream;
            try
            {
                stream = new FileStream(
                    handle,
                    FileAccess.Read,
                    bufferSize: device.InputReportLength,
                    isAsync: true);
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            var cancellation = new CancellationTokenSource();
            _touchProcessor = MagicMouseTouchProcessor.IsSupportedDevice(device)
                ? new MagicMouseTouchProcessor(device)
                : null;

            MagicMouseFilterClient? filterClient = null;
            if (_touchProcessor is not null)
            {
                filterClient = new MagicMouseFilterClient();
                try
                {
                    if (!filterClient.TryOpen(device))
                    {
                        filterClient.Dispose();
                        filterClient = null;
                    }
                }
                catch
                {
                    filterClient?.Dispose();
                    filterClient = null;
                }
            }

            IsUsingFilterCapture = filterClient?.IsOpen == true;
            _stream = stream;
            _cancellation = cancellation;
            var sessionId = Interlocked.Increment(ref _sessionId);
            _readerTask = ReadLoopAsync(
                stream, device.InputReportLength, _touchProcessor, filterClient, cancellation.Token, sessionId);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCurrentSessionAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task ReadLoopAsync(
        FileStream stream,
        int reportLength,
        MagicMouseTouchProcessor? touchProcessor,
        MagicMouseFilterClient? filterClient,
        CancellationToken cancellationToken,
        long sessionId)
    {
        var buffer = new byte[reportLength];
        long readOperations = 0;
        long touchReportsDecoded = 0;
        long touchReportsRejected = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var bytesRead = await stream.ReadAsync(buffer.AsMemory(), cancellationToken)
                    .ConfigureAwait(false);

                if (bytesRead <= 0)
                    break;

                readOperations++;
                try
                {
                    if (touchProcessor is not null)
                    {
                        var capturedTouchReportSeen = false;

                        // The filter captures the exact completed HID report before
                        // HIDCLASS completes the read to this pump stream. Its copy
                        // preserves the actual report length (including valid 8-byte
                        // A1657 motion-only packets), while the direct read keeps the
                        // HID request active and remains the safe fallback.
                        if (filterClient?.IsOpen == true)
                        {
                            try
                            {
                                while (filterClient.TryReadNextReport(out var captured) && captured is not null)
                                {
                                    var capturedData = captured.Data;
                                    try
                                    {
                                        if (captured.ReportId != 0x12)
                                            continue;

                                        capturedTouchReportSeen = true;
                                        if (touchProcessor.TryProcess(
                                            capturedData, GetMonotonicTimestamp100ns(), out var capturedFrame, out var capturedGesture))
                                        {
                                            touchReportsDecoded++;
                                            RaiseTouchFrame(capturedFrame!);
                                            if (capturedGesture is not null)
                                                RaiseGesture(capturedGesture);
                                        }
                                        else
                                        {
                                            touchReportsRejected++;
                                        }
                                    }
                                    finally
                                    {
                                        Array.Clear(capturedData, 0, capturedData.Length);
                                    }
                                }
                            }
                            catch (Exception ex) when (
                                ex is Win32Exception or InvalidDataException or ObjectDisposedException)
                            {
                                // A removed or malformed optional filter must not
                                // break the ordinary HID input path.
                                filterClient.Dispose();
                                filterClient = null;
                                IsUsingFilterCapture = false;
                            }
                        }

                        // If no kernel-filter touch copy was available, process the
                        // direct HID read. This also supports systems without the
                        // optional, Microsoft-signed filter package.
                        if (!capturedTouchReportSeen && bytesRead >= MinimumReportLength && bytesRead <= reportLength)
                        {
                            if (touchProcessor.TryProcess(
                                buffer.AsSpan(0, bytesRead), GetMonotonicTimestamp100ns(),
                                out var touchFrame, out var gesture))
                            {
                                touchReportsDecoded++;
                                RaiseTouchFrame(touchFrame!);
                                if (gesture is not null)
                                    RaiseGesture(gesture);
                            }
                            else
                            {
                                touchReportsRejected++;
                            }
                        }
                    }
                }
                finally
                {
                    Array.Clear(buffer, 0, bytesRead);
                }
                RaiseReportRead(new HidInputReportEventArgs(
                    readOperations,
                    bytesRead,
                    DateTimeOffset.Now,
                    touchReportsDecoded,
                    touchReportsRejected));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected when the user stops diagnostics or closes the app.
        }
        catch (IOException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the handle is the fallback used to unblock a stuck overlapped read.
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            // The stop timeout may close the stream to unblock a pending read.
        }
        catch (Exception ex)
        {
            RaiseReadError(ex, sessionId);
        }
        finally
        {
            filterClient?.Dispose();
            IsUsingFilterCapture = false;
        }
    }

    private async Task CleanupCompletedSessionAsync()
    {
        if (_readerTask is { IsCompleted: false })
            return;

        _stream?.Dispose();
        _stream = null;
        _cancellation?.Dispose();
        _cancellation = null;
        _readerTask = null;
        _touchProcessor?.Reset();
        _touchProcessor = null;
        IsUsingFilterCapture = false;
        await Task.CompletedTask;
    }

    private async Task StopCurrentSessionAsync()
    {
        var cancellation = _cancellation;
        var stream = _stream;
        var readerTask = _readerTask;

        if (cancellation is null && stream is null && readerTask is null)
            return;

        cancellation?.Cancel();

        if (readerTask is not null)
        {
            var completed = await Task.WhenAny(readerTask, Task.Delay(StopTimeout)).ConfigureAwait(false);
            if (completed != readerTask)
                stream?.Dispose();

            try
            {
                await readerTask.ConfigureAwait(false);
            }
            catch
            {
                // ReadLoopAsync contains expected and unexpected read failures.
            }
        }

        stream?.Dispose();
        cancellation?.Dispose();
        _stream = null;
        _cancellation = null;
        _readerTask = null;
        _touchProcessor?.Reset();
        _touchProcessor = null;
        IsUsingFilterCapture = false;
    }

    private static long GetMonotonicTimestamp100ns()
    {
        var timestamp = Stopwatch.GetTimestamp();
        var frequency = Stopwatch.Frequency;
        return (timestamp / frequency) * 10_000_000L +
               (timestamp % frequency) * 10_000_000L / frequency;
    }

    private void RaiseTouchFrame(TouchFrame frame)
    {
        var handlers = TouchFrameReceived;
        if (handlers is null) return;
        var args = new MagicMouseTouchFrameEventArgs(frame);
        foreach (EventHandler<MagicMouseTouchFrameEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); } catch { }
        }
    }

    private void RaiseGesture(GestureEvent gesture)
    {
        var handlers = GestureRecognized;
        if (handlers is null) return;
        var args = new MagicMouseGestureEventArgs(gesture);
        foreach (EventHandler<MagicMouseGestureEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); } catch { }
        }
    }

    private void RaiseReportRead(HidInputReportEventArgs args)
    {
        var handlers = ReportRead;
        if (handlers is null)
            return;

        foreach (EventHandler<HidInputReportEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); }
            catch { /* A UI observer must never terminate the HID read loop. */ }
        }
    }

    private void RaiseReadError(Exception exception, long sessionId)
    {
        var args = new HidInputReadErrorEventArgs(exception, sessionId);
        var handlers = ReadError;
        if (handlers is null)
            return;

        foreach (EventHandler<HidInputReadErrorEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); }
            catch { /* A UI observer must never interfere with reader cleanup. */ }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            await StopCurrentSessionAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);
}

public sealed class HidInputReportEventArgs(
    long readOperations,
    int bytesRead,
    DateTimeOffset timestamp,
    long touchReportsDecoded = 0,
    long touchReportsRejected = 0) : EventArgs
{
    public long ReadOperations { get; } = readOperations;
    public int BytesRead { get; } = bytesRead;
    public DateTimeOffset Timestamp { get; } = timestamp;
    public long TouchReportsDecoded { get; } = touchReportsDecoded;
    public long TouchReportsRejected { get; } = touchReportsRejected;
}

public sealed class HidInputReadErrorEventArgs(Exception exception, long sessionId) : EventArgs
{
    public Exception Exception { get; } = exception;
    public long SessionId { get; } = sessionId;
}


public sealed class MagicMouseTouchFrameEventArgs(TouchFrame frame) : EventArgs
{
    public TouchFrame Frame { get; } = frame;
}

public sealed class MagicMouseGestureEventArgs(GestureEvent gesture) : EventArgs
{
    public GestureEvent Gesture { get; } = gesture;
}
