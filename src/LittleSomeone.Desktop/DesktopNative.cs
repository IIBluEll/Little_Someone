using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LittleSomeone.Desktop;

internal static class DesktopNative
{
    internal const int WM_CANCELMODE = 0x001F;
    internal const int WM_MOUSEACTIVATE = 0x0021;
    internal const int MA_NOACTIVATE = 3;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int SWP_NOSIZE = 0x0001;
    private const int SWP_NOMOVE = 0x0002;
    private const int SWP_NOZORDER = 0x0004;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int SWP_FRAMECHANGED = 0x0020;
    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int SM_SWAPBUTTON = 23;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    internal static void SetClickThrough(nint windowHandle, bool isClickThrough)
    {
        int currentStyle = GetWindowLong(windowHandle, GWL_EXSTYLE);
        int style = (currentStyle | WS_EX_NOACTIVATE) & ~WS_EX_TRANSPARENT;
        if (isClickThrough)
        {
            style |= WS_EX_TRANSPARENT;
        }
        if (style != currentStyle)
        {
            if (SetWindowLong(windowHandle, GWL_EXSTYLE, style) == 0 && Marshal.GetLastPInvokeError() != 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            SetWindowPos(windowHandle, 0, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
    }

    internal static void MoveWindow(nint windowHandle, int left, int top)
    {
        SetWindowPos(windowHandle, 0, left, top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    internal static bool IsPrimaryButtonDown()
    {
        int button = GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
        return (GetAsyncKeyState(button) & 0x8000) != 0;
    }

    internal static (WindowRect? Area, bool Fullscreen) GetForegroundPlacement()
    {
        nint handle = GetForegroundWindow();
        if (handle == 0 || handle == GetDesktopWindow() || handle == GetShellWindow() || IsIconic(handle) ||
            GetWindowThreadProcessId(handle, out uint process) == 0 || process == (uint)Environment.ProcessId || !GetWindowRect(handle, out WindowRect rect))
        {
            return (null, false);
        }
        if (DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out WindowRect visible, Marshal.SizeOf<WindowRect>()) == 0)
        {
            rect = visible;
        }
        Rectangle screen = Screen.FromHandle(handle).Bounds;
        const int tolerance = 2;
        bool fillsScreen = rect.Left <= screen.Left + tolerance && rect.Top <= screen.Top + tolerance &&
            rect.Right >= screen.Right - tolerance && rect.Bottom >= screen.Bottom - tolerance;
        return (rect, fillsScreen);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint windowHandle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint windowHandle, out uint processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out WindowRect value, int valueSize);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint windowHandle, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint windowHandle, nint insertAfter, int left, int top, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(nint windowHandle, out WindowRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out Point cursorPosition);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
