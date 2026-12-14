namespace MagicControl.Protocol;

public enum GestureKind
{
    SwipeLeft, SwipeRight, SwipeUp, SwipeDown,
    TwoFingerScroll, PinchIn, PinchOut
}

public sealed record GestureEvent(GestureKind Kind, double DeltaX, double DeltaY, double ScaleDelta, long Timestamp100ns);

public sealed record GestureEngineOptions(
    double SwipeThreshold = 90,
    double ScrollThreshold = 18,
    double PinchDistanceThreshold = 24)
{
    public void Validate()
    {
        if (!double.IsFinite(SwipeThreshold) || !double.IsFinite(ScrollThreshold) || !double.IsFinite(PinchDistanceThreshold) ||
            SwipeThreshold <= 0 || ScrollThreshold <= 0 || PinchDistanceThreshold <= 0)
            throw new ArgumentOutOfRangeException(nameof(GestureEngineOptions), "Gesture thresholds must be positive.");
    }
}

/// <summary>
/// Deterministic, device-independent gesture recognizer. It consumes parsed touch frames;
/// it does not read HID devices or inject operating-system input.
/// </summary>
public sealed class GestureEngine
{
    private readonly GestureEngineOptions _options;
    private byte[] _contactIds = Array.Empty<byte>();
    private double _startX, _startY, _scrollX, _scrollY, _startDistance;
    private bool _gestureLatched;
    private int _contactCount;
    private long _lastTimestamp100ns;

    public GestureEngine(GestureEngineOptions? options = null)
    {
        _options = options ?? new GestureEngineOptions();
        _options.Validate();
    }

    public GestureEvent? Process(TouchFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        // HID reports can arrive late after a transport or driver queue stalls.
        // Do not let an older frame rewind contact baselines or trigger a gesture.
        if (frame.Timestamp100ns < _lastTimestamp100ns)
            return null;
        _lastTimestamp100ns = frame.Timestamp100ns;

        var active = frame.Touches.Where(t => t.IsTouching).OrderBy(t => t.Id).ToArray();
        if (active.Length is < 1 or > 2)
        {
            ResetGestureState();
            return null;
        }

        var ids = active.Select(t => t.Id).ToArray();
        if (_contactCount != active.Length || !_contactIds.SequenceEqual(ids))
        {
            Begin(active, ids);
            return null;
        }

        if (_gestureLatched) return null;

        if (active.Length == 1)
        {
            double dx = active[0].X - _startX, dy = active[0].Y - _startY;
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < _options.SwipeThreshold) return null;
            _gestureLatched = true;
            GestureKind kind = Math.Abs(dx) >= Math.Abs(dy)
                ? (dx < 0 ? GestureKind.SwipeLeft : GestureKind.SwipeRight)
                : (dy < 0 ? GestureKind.SwipeUp : GestureKind.SwipeDown);
            return new GestureEvent(kind, dx, dy, 0, frame.Timestamp100ns);
        }

        double cx = (active[0].X + active[1].X) / 2.0;
        double cy = (active[0].Y + active[1].Y) / 2.0;
        double distance = Distance(active[0].X, active[0].Y, active[1].X, active[1].Y);
        double distanceDelta = distance - _startDistance;

        if (Math.Abs(distanceDelta) >= _options.PinchDistanceThreshold)
        {
            _gestureLatched = true;
            return new GestureEvent(distanceDelta < 0 ? GestureKind.PinchIn : GestureKind.PinchOut,
                cx - _startX, cy - _startY, distance / Math.Max(1, _startDistance) - 1, frame.Timestamp100ns);
        }

        double scrollX = cx - _scrollX, scrollY = cy - _scrollY;
        if (Math.Max(Math.Abs(scrollX), Math.Abs(scrollY)) < _options.ScrollThreshold)
        {
            return null;
        }

        // Report incremental deltas so a held two-finger scroll can stream multiple events.
        _scrollX = cx; _scrollY = cy;
        return new GestureEvent(GestureKind.TwoFingerScroll, scrollX, scrollY, 0, frame.Timestamp100ns);
    }

    public void Reset()
    {
        ResetGestureState();
        _lastTimestamp100ns = 0;
    }

    private void ResetGestureState()
    {
        _contactIds = Array.Empty<byte>();
        _contactCount = 0;
        _gestureLatched = false;
        _startX = _startY = _scrollX = _scrollY = _startDistance = 0;
    }

    private void Begin(TouchPoint[] points, byte[] ids)
    {
        _contactIds = ids;
        _contactCount = points.Length;
        _gestureLatched = false;
        _startX = _scrollX = points.Average(p => (double)p.X);
        _startY = _scrollY = points.Average(p => (double)p.Y);
        _startDistance = points.Length == 2
            ? Distance(points[0].X, points[0].Y, points[1].X, points[1].Y)
            : 0;
    }

    private static double Distance(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
