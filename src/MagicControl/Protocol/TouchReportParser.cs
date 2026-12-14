using System.Buffers.Binary;

namespace MagicControl.Protocol;

public enum MagicMouseModel { Generation1, Generation2, Generation3 }
[Flags] public enum MouseButtons : byte { None=0, Left=1, Right=2 }

public readonly record struct TouchPoint(byte Id, int X, int Y, byte Major, byte Minor, byte Size, int Orientation, byte RawState)
{
    // The upstream Linux Magic Mouse driver treats every non-zero state nibble
    // as an active contact (including the documented near-field state 0x20).
    public bool IsTouching => RawState != 0;
}
public sealed record TouchFrame(MagicMouseModel Model, MouseButtons Buttons, short DeltaX, short DeltaY, IReadOnlyList<TouchPoint> Touches, long Timestamp100ns, bool HasTouchData = true);

/// <summary>Strict parser for documented Apple Magic Mouse multitouch input reports. It never guesses a model or accepts truncated touch blocks.</summary>
public static class TouchReportParser
{
    public const int MaximumReportLength = 256;
    private const int Mm2HeaderLength = 14, Mm1HeaderLength = 6, TouchBlockLength = 8;
    private const int MaximumTouchContacts = 15;

    public static bool TryParse(MagicMouseModel model, ReadOnlySpan<byte> report, long timestamp100ns, out TouchFrame? frame)
    {
        frame = null;
        if (report.Length is < 6 or > MaximumReportLength || !Enum.IsDefined(model)) return false;
        return model == MagicMouseModel.Generation1
            ? TryParseGeneration1(report, timestamp100ns, out frame)
            : TryParseGeneration2Or3(model, report, timestamp100ns, out frame);
    }

    private static bool TryParseGeneration2Or3(MagicMouseModel model, ReadOnlySpan<byte> r, long ts, out TouchFrame? frame)
    {
        frame = null;
        // Linux hid-magicmouse documents the A1657/Magic Mouse 2 report as
        // either an 8-byte buttons/motion-only packet or 14 + 8*N bytes
        // containing the device header and N touch contacts.
        if (r[0] != 0x12 ||
            (r.Length != 8 &&
             (r.Length < Mm2HeaderLength || (r.Length - Mm2HeaderLength) % TouchBlockLength != 0 ||
              (r.Length - Mm2HeaderLength) / TouchBlockLength > MaximumTouchContacts)))
            return false;

        short dx = BinaryPrimitives.ReadInt16LittleEndian(r.Slice(2, 2));
        short dy = BinaryPrimitives.ReadInt16LittleEndian(r.Slice(4, 2));
        var touchData = r.Length == 8 ? ReadOnlySpan<byte>.Empty : r[Mm2HeaderLength..];
        frame = new TouchFrame(model, (MouseButtons)(r[1] & 0x03), dx, dy, ParseTouches(touchData), ts,
            HasTouchData: r.Length != 8);
        return true;
    }

    private static bool TryParseGeneration1(ReadOnlySpan<byte> r, long ts, out TouchFrame? frame)
    {
        frame = null;
        if (r[0] != 0x29 || (r.Length - Mm1HeaderLength) % TouchBlockLength != 0 ||
            (r.Length - Mm1HeaderLength) / TouchBlockLength > MaximumTouchContacts) return false;
        int rawX = r[1] | ((r[3] >> 2 & 0x03) << 8);
        int rawY = r[2] | ((r[3] >> 4 & 0x03) << 8);
        short dx = (short)SignExtend(rawX, 10), dy = (short)SignExtend(rawY, 10);
        frame = new TouchFrame(MagicMouseModel.Generation1, (MouseButtons)(r[3] & 0x03), dx, dy, ParseTouches(r[Mm1HeaderLength..]), ts);
        return true;
    }

    private static IReadOnlyList<TouchPoint> ParseTouches(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return Array.Empty<TouchPoint>();
        var result = new TouchPoint[data.Length / TouchBlockLength];
        for (int i=0; i<result.Length; i++)
        {
            var t = data.Slice(i*TouchBlockLength, TouchBlockLength);
            int x = SignExtend((t[1] << 8) | t[0], 12);
            int y = -SignExtend((t[2] << 4) | (t[1] >> 4), 12);
            result[i] = new TouchPoint((byte)(((t[6] << 2) | (t[5] >> 6)) & 0x0F),
                x, y, t[3], t[4], (byte)(t[5] & 0x3F), (t[6] >> 2)-32, (byte)(t[7] & 0xF0));
        }
        return result;
    }

    private static int SignExtend(int value, int bits)
    {
        int shift = 32-bits;
        return (value << shift) >> shift;
    }
}
