using System.Drawing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DrawingPoint = System.Drawing.Point;
using MediaBrushes = System.Windows.Media.Brushes;
using Forms = System.Windows.Forms;

namespace LittleSomeone.Desktop;

public class OverlayWindow : Window
{
    private readonly DispatcherTimer DRAG_TIMER = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private nint _windowHandle;
    private DrawingPoint _pressPosition;
    private DrawingPoint _windowOrigin;
    private bool _isDragging;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = MediaBrushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Focusable = false;
        DRAG_TIMER.Tick += OnDragTickActioned;
    }

    protected override void OnSourceInitialized(EventArgs eventArgs)
    {
        base.OnSourceInitialized(eventArgs);
        _windowHandle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_windowHandle).AddHook(HandleWindowMessage);
        DesktopNative.SetClickThrough(_windowHandle, false);
    }

    protected override void OnClosed(EventArgs eventArgs)
    {
        DRAG_TIMER.Stop();
        base.OnClosed(eventArgs);
    }

    protected void SetClickThrough(bool isClickThrough)
    {
        CancelPointerInteraction();
        DesktopNative.SetClickThrough(_windowHandle, isClickThrough);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs eventArgs)
    {
        base.OnMouseLeftButtonDown(eventArgs);
        if (DesktopNative.GetCursorPos(out _pressPosition) && DesktopNative.GetWindowRect(_windowHandle, out DesktopNative.WindowRect bounds))
        {
            _windowOrigin = new DrawingPoint(bounds.Left, bounds.Top);
            _isDragging = false;
            DRAG_TIMER.Start();
            eventArgs.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs eventArgs)
    {
        base.OnMouseLeftButtonUp(eventArgs);
        if (DRAG_TIMER.IsEnabled)
        {
            if (DesktopNative.GetCursorPos(out DrawingPoint cursorPosition))
            {
                MoveWithPointer(cursorPosition);
            }
            EndPointerInteraction(allowClick: true);
            eventArgs.Handled = true;
        }
    }

    protected virtual void OnOverlayClicked()
    {
    }

    private nint HandleWindowMessage(nint windowHandle, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == DesktopNative.WM_MOUSEACTIVATE)
        {
            handled = true;
            return DesktopNative.MA_NOACTIVATE;
        }
        if (message == DesktopNative.WM_CANCELMODE)
        {
            CancelPointerInteraction();
        }
        return 0;
    }

    private void OnDragTickActioned(object? sender, EventArgs eventArgs)
    {
        // The overlay stays inactive, so it cannot rely on mouse capture outside its visible pixels.
        if (!DesktopNative.IsPrimaryButtonDown() || !DesktopNative.GetCursorPos(out DrawingPoint cursorPosition))
        {
            EndPointerInteraction(allowClick: false);
            return;
        }
        MoveWithPointer(cursorPosition);
    }

    private void MoveWithPointer(DrawingPoint cursorPosition)
    {
        int deltaX = cursorPosition.X - _pressPosition.X;
        int deltaY = cursorPosition.Y - _pressPosition.Y;
        if (!_isDragging)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            if (Math.Abs(deltaX) < SystemParameters.MinimumHorizontalDragDistance * dpi.DpiScaleX && Math.Abs(deltaY) < SystemParameters.MinimumVerticalDragDistance * dpi.DpiScaleY)
            {
                return;
            }
            _isDragging = true;
        }
        DesktopNative.MoveWindow(_windowHandle, _windowOrigin.X + deltaX, _windowOrigin.Y + deltaY);
    }

    private void CancelPointerInteraction()
    {
        if (DRAG_TIMER.IsEnabled)
        {
            EndPointerInteraction(allowClick: false);
        }
    }

    private void EndPointerInteraction(bool allowClick)
    {
        DRAG_TIMER.Stop();
        if (_isDragging)
        {
            KeepWindowInWorkArea();
        }
        else if (allowClick)
        {
            OnOverlayClicked();
        }
        _isDragging = false;
    }

    private void KeepWindowInWorkArea()
    {
        if (!DesktopNative.GetWindowRect(_windowHandle, out DesktopNative.WindowRect bounds))
        {
            return;
        }
        Rectangle workArea = Forms.Screen.FromHandle(_windowHandle).WorkingArea;
        int left = Math.Clamp(bounds.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - (bounds.Right - bounds.Left)));
        int top = Math.Clamp(bounds.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - (bounds.Bottom - bounds.Top)));
        if (left != bounds.Left || top != bounds.Top)
        {
            DesktopNative.MoveWindow(_windowHandle, left, top);
        }
    }
}
