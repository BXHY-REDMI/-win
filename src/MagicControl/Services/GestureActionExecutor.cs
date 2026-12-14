using System.ComponentModel;
using System.Runtime.InteropServices;
using MagicControl.Protocol;

namespace MagicControl.Services;

/// <summary>
/// Opt-in Windows action mapping for recognized Magic Mouse gestures.
/// No input is injected unless the user enables gesture actions in the app.
/// </summary>
public static class GestureActionExecutor
{
    private const ushort VkLWin = 0x5B, VkControl = 0x11, VkAlt = 0x12, VkLeft = 0x25, VkRight = 0x27;
    private const uint KeyExtended = 0x0001, KeyUp = 0x0002;
    private const uint MouseWheel = 0x0800, MouseHorizontalWheel = 0x1000;
    private const uint MouseLeftDown = 0x0002, MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008, MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020, MouseMiddleUp = 0x0040;

    public static void Execute(GestureEvent gesture)
    {
        foreach (var command in GestureActionMapper.Map(gesture))
        {
            switch (command.Kind)
            {
                case GestureActionCommandKind.KeyboardChord:
                    SendChord(command.Keys?.ToArray() ?? Array.Empty<ushort>());
                    break;
                case GestureActionCommandKind.VerticalWheel:
                    SendWheel(MouseWheel, command.Delta);
                    break;
                case GestureActionCommandKind.HorizontalWheel:
                    SendWheel(MouseHorizontalWheel, command.Delta);
                    break;
                case GestureActionCommandKind.CtrlWheelZoom:
                    SendChordWithMouseWheel(command.Delta);
                    break;
            }
        }
    }

    public static void ExecuteBrowserNavigation(bool back)
    {
        SendChord(VkAlt, back ? (ushort)0x25 : (ushort)0x27);
    }

    public static void ExecuteClick(MouseClickButton button)
    {
        var (down, up) = button switch
        {
            MouseClickButton.Left => (MouseLeftDown, MouseLeftUp),
            MouseClickButton.Right => (MouseRightDown, MouseRightUp),
            MouseClickButton.Middle => (MouseMiddleDown, MouseMiddleUp),
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        };
        Send(new[] { MouseInput(down, 0), MouseInput(up, 0) });
    }

    private static bool IsExtendedKey(ushort key) =>
        key is VkLWin or VkLeft or VkRight;

    private static void SendChord(params ushort[] keys)
    {
        var inputs = new INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
            inputs[i] = KeyboardInput(keys[i], IsExtendedKey(keys[i]) ? KeyExtended : 0);
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[keys.Length - i - 1];
            inputs[keys.Length + i] = KeyboardInput(key, KeyUp | (IsExtendedKey(key) ? KeyExtended : 0));
        }
        Send(inputs);
    }

    private static void SendChordWithMouseWheel(short delta)
    {
        var inputs = new[]
        {
            KeyboardInput(VkControl, 0),
            MouseInput(MouseWheel, unchecked((uint)(int)delta)),
            KeyboardInput(VkControl, KeyUp)
        };
        Send(inputs);
    }

    private static void SendWheel(uint flags, short delta)
    {
        if (delta == 0) return;
        Send(new[] { MouseInput(flags, unchecked((uint)(int)delta)) });
    }

    private static INPUT KeyboardInput(ushort key, uint flags) => new()
    {
        Type = 1,
        Union = new InputUnion { Keyboard = new KeyboardInputData { VirtualKey = key, Flags = flags } }
    };

    private static INPUT MouseInput(uint flags, uint data) => new()
    {
        Type = 0,
        Union = new InputUnion { Mouse = new MouseInputData { MouseData = data, Flags = flags } }
    };

    private static void Send(INPUT[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != (uint)inputs.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows did not accept the complete gesture action.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInputData Mouse;
        [FieldOffset(0)] public KeyboardInputData Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInputData
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInputData
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int inputSize);
}

public enum MouseClickButton { Left, Right, Middle }
