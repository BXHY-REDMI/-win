using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MagicControl.Services;

public readonly record struct MagicKeyboardMapRule(
    ushort SourceMakeCode, ushort DestinationMakeCode, ushort SourceFlags, ushort DestinationFlags);

/// <summary>Read/write client for the optional A1644-only keyboard input filter.</summary>
public sealed class MagicKeyboardFilterClient : IDisposable
{
    private const string DevicePath = "\\\\.\\MagicControlA1644";
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint IoctlSetMap = 0x0002A080;
    private const int MaxRules = 32;
    private const int ConfigLength = 8 + MaxRules * 8;
    private SafeFileHandle? _handle;

    public bool TryOpen()
    {
        DisposeHandle();
        var candidate = CreateFile(DevicePath, GenericWrite, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (candidate.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            candidate.Dispose();
            if (error is 2 or 3 or 1167)
                return false;
            throw new Win32Exception(error, "无法打开 A1644 键盘映射接口。");
        }

        _handle = candidate;
        return true;
    }

    public void SetRules(IReadOnlyList<MagicKeyboardMapRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
            throw new InvalidOperationException("A1644 键盘映射驱动接口尚未打开。");
        var packet = CreateMapPacket(rules);
        if (!DeviceIoControl(_handle, IoctlSetMap, packet, (uint)packet.Length,
                IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "A1644 键盘映射驱动拒绝了设置。");
    }

    public static byte[] CreateMapPacket(IReadOnlyList<MagicKeyboardMapRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Count > MaxRules)
            throw new ArgumentOutOfRangeException(nameof(rules));

        var packet = new byte[ConfigLength];
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), (uint)rules.Count);
        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            if (rule.SourceMakeCode is 0 or > 0xFF || rule.DestinationMakeCode is 0 or > 0xFF ||
                (rule.SourceFlags & ~0x0006) != 0 || (rule.DestinationFlags & ~0x0006) != 0)
                throw new ArgumentOutOfRangeException(nameof(rules), "键盘扫描码映射参数无效。");

            var offset = 8 + index * 8;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset, 2), rule.SourceMakeCode);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset + 2, 2), rule.DestinationMakeCode);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset + 4, 2), rule.SourceFlags);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset + 6, 2), rule.DestinationFlags);
        }

        return packet;
    }

    public void Dispose()
    {
        DisposeHandle();
        GC.SuppressFinalize(this);
    }

    private void DisposeHandle()
    {
        _handle?.Dispose();
        _handle = null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint controlCode,
        [In] byte[] inputBuffer, uint inputBufferSize,
        IntPtr outputBuffer, uint outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}
