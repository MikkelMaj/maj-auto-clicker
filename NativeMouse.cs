using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ClickRecorder
{
    internal enum ClickButton { Left, Right, Middle }

    internal static class NativeMouse
    {
        internal const int HotkeyMessage = 0x0312;
        internal const uint NoHotkeyRepeat = 0x4000;
        internal const uint ControlModifier = 0x0002;
        internal const uint ShiftModifier = 0x0004;
        private const int MouseHook = 14;
        private const uint RootWindow = 2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            public int X;
            public int Y;

            public Point(int x, int y)
            {
                X = x;
                Y = y;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseEvent
        {
            public Point Position;
            public uint ButtonData;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X;
            public int Y;
            public uint Data;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        // MOUSEINPUT is the largest member of the native INPUT union on both architectures.
        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public MouseInput Mouse;
        }

        internal delegate IntPtr HookProcedure(int code, IntPtr message, IntPtr data);

        internal static IntPtr InstallHook(HookProcedure callback)
        {
            IntPtr hook = SetWindowsHookEx(MouseHook, callback, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return hook;
        }

        internal static bool TryGetButton(int message, out ClickButton button, out bool down)
        {
            switch (message)
            {
                case 0x0201: button = ClickButton.Left; down = true; return true;
                case 0x0202: button = ClickButton.Left; down = false; return true;
                case 0x0204: button = ClickButton.Right; down = true; return true;
                case 0x0205: button = ClickButton.Right; down = false; return true;
                case 0x0207: button = ClickButton.Middle; down = true; return true;
                case 0x0208: button = ClickButton.Middle; down = false; return true;
                default: button = ClickButton.Left; down = false; return false;
            }
        }

        internal static uint ProcessAt(Point point)
        {
            return GetProcess(WindowFromPoint(point));
        }

        internal static uint GetProcess(IntPtr window)
        {
            uint process;
            GetWindowThreadProcessId(window, out process);
            return process;
        }

        internal static bool PointBelongsToWindow(Point point, IntPtr target)
        {
            return GetAncestor(WindowFromPoint(point), RootWindow) == target;
        }

        internal static void MoveTo(Point point)
        {
            if (!SetPhysicalCursorPos(point.X, point.Y))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not move the cursor.");

            Point actual = CursorPosition();
            if (actual.X != point.X || actual.Y != point.Y)
                throw new InvalidOperationException("Playback stopped because the cursor could not reach the click position.");
        }

        internal static Point CursorPosition()
        {
            Point point;
            if (!GetPhysicalCursorPos(out point))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not read the cursor position.");
            return point;
        }

        internal static void SendButton(ClickButton button, bool down)
        {
            uint downFlag;
            switch (button)
            {
                case ClickButton.Left: downFlag = 0x0002; break;
                case ClickButton.Right: downFlag = 0x0008; break;
                case ClickButton.Middle: downFlag = 0x0020; break;
                default: throw new ArgumentOutOfRangeException("button");
            }

            var input = new Input { Type = 0, Mouse = new MouseInput { Flags = down ? downFlag : downFlag << 1 } };
            if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows blocked the mouse input.");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int type, HookProcedure callback, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        internal static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr window, int id);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetPhysicalCursorPos(int x, int y);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetPhysicalCursorPos(out Point point);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] input, int size);
    }
}
