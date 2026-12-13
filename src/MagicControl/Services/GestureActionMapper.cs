using MagicControl.Protocol;

namespace MagicControl.Services;

public enum GestureActionCommandKind
{
    KeyboardChord,
    VerticalWheel,
    HorizontalWheel,
    CtrlWheelZoom
}

public sealed record GestureActionCommand(
    GestureActionCommandKind Kind,
    IReadOnlyList<ushort>? Keys = null,
    short Delta = 0);

/// <summary>Pure mapping from recognized gestures to Windows input commands.</summary>
public static class GestureActionMapper
{
    private const ushort VkLWin = 0x5B, VkControl = 0x11, VkTab = 0x09;
    private const ushort VkD = 0x44, VkLeft = 0x25, VkRight = 0x27;

    public static IReadOnlyList<GestureActionCommand> Map(GestureEvent gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        return gesture.Kind switch
        {
            GestureKind.SwipeLeft => Chord(VkLWin, VkControl, VkLeft),
            GestureKind.SwipeRight => Chord(VkLWin, VkControl, VkRight),
            GestureKind.SwipeUp => Chord(VkLWin, VkTab),
            GestureKind.SwipeDown => Chord(VkLWin, VkD),
            GestureKind.TwoFingerScroll => MapScroll(gesture),
            GestureKind.PinchIn => new[] { new GestureActionCommand(GestureActionCommandKind.CtrlWheelZoom, Delta: PinchDelta(gesture.ScaleDelta, false)) },
            GestureKind.PinchOut => new[] { new GestureActionCommand(GestureActionCommandKind.CtrlWheelZoom, Delta: PinchDelta(gesture.ScaleDelta, true)) },
            _ => throw new ArgumentOutOfRangeException(nameof(gesture), "Unknown gesture kind.")
        };
    }

    private static IReadOnlyList<GestureActionCommand> Chord(params ushort[] keys) =>
        new[] { new GestureActionCommand(GestureActionCommandKind.KeyboardChord, keys) };

    private static IReadOnlyList<GestureActionCommand> MapScroll(GestureEvent gesture)
    {
        if (!double.IsFinite(gesture.DeltaX) || !double.IsFinite(gesture.DeltaY))
            throw new ArgumentOutOfRangeException(nameof(gesture), "Scroll deltas must be finite.");

        var commands = new List<GestureActionCommand>(2);
        var vertical = ToWheelDelta(-gesture.DeltaY);
        var horizontal = ToWheelDelta(gesture.DeltaX);
        if (vertical != 0)
            commands.Add(new GestureActionCommand(GestureActionCommandKind.VerticalWheel, Delta: vertical));
        if (horizontal != 0)
            commands.Add(new GestureActionCommand(GestureActionCommandKind.HorizontalWheel, Delta: horizontal));
        return commands;
    }

    private static short PinchDelta(double scaleDelta, bool zoomIn)
    {
        if (!double.IsFinite(scaleDelta))
            throw new ArgumentOutOfRangeException(nameof(scaleDelta), "Pinch scale must be finite.");
        var notches = (int)Math.Clamp(Math.Round(Math.Abs(scaleDelta) * 4), 1, 4);
        return (short)(notches * 120 * (zoomIn ? 1 : -1));
    }

    private static short ToWheelDelta(double value)
    {
        if (!double.IsFinite(value)) return 0;
        return (short)Math.Clamp(Math.Round(value * 2), short.MinValue, short.MaxValue);
    }
}
