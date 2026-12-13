using MagicControl.Models;

namespace MagicControl.Protocol;

/// <summary>
/// Clean-room bridge from one explicitly identified Magic Mouse 2 HID collection
/// to the parser and gesture recognizer. Raw reports are consumed synchronously
/// and never retained.
/// </summary>
public sealed class MagicMouseTouchProcessor
{
    private readonly GestureEngine _gestures;

    public MagicMouseTouchProcessor(HidDeviceInfo device, GestureEngineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!IsSupportedDevice(device))
            throw new NotSupportedException("Live touch decoding is currently limited to the exact Magic Mouse 2 (A1657) mouse collection.");
        _gestures = new GestureEngine(options);
    }

    public static bool IsSupportedDevice(HidDeviceInfo device) =>
        device.ProductId == 0x0269 &&
        device.VendorId is 0x004C or 0x05AC &&
        device.UsagePage == 0x01 &&
        device.Usage == 0x02;

    public bool TryProcess(ReadOnlySpan<byte> report, long timestamp100ns,
        out TouchFrame? frame, out GestureEvent? gesture)
    {
        gesture = null;
        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, report, timestamp100ns, out frame))
            return false;

        gesture = _gestures.Process(frame!);
        return true;
    }

    public void Reset() => _gestures.Reset();
}
