using System.Drawing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LittleSomeone.Core;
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
    private bool _clickThrough;

    internal event EventHandler? DragStarted;
    internal event EventHandler? DragFinished;
    internal bool IsPointerInteractionActive => DRAG_TIMER.IsEnabled;
    protected virtual WorldPoint WindowAnchor => default;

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
        if (_clickThrough == isClickThrough)
        {
            return;
        }
        _clickThrough = isClickThrough;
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

    internal WorldPoint GetAnchorPosition()
    {
        DesktopNative.WindowRect bounds = GetWindowBounds();
        DrawingPoint offset = GetAnchorOffset(bounds);
        return new WorldPoint(bounds.Left + offset.X, bounds.Top + offset.Y);
    }

    internal WorldPoint FitAnchorToWorkArea(WorldPoint position)
    {
        return GetAnchorBounds(position).Clamp(position);
    }

    internal WorldBounds GetAnchorBounds(WorldPoint position)
    {
        DrawingPoint point = new((int)Math.Round(position.X), (int)Math.Round(position.Y));
        return GetAnchorBounds(Forms.Screen.FromPoint(point));
    }

    internal WorldBounds GetAnchorBounds(Forms.Screen screen)
    {
        DesktopNative.WindowRect bounds = GetWindowBounds();
        DrawingPoint offset = GetAnchorOffset(bounds);
        Rectangle area = screen.WorkingArea;
        int minX = area.Left + offset.X;
        int minY = area.Top + offset.Y;
        int maxX = Math.Max(minX, area.Right - (bounds.Right - bounds.Left) + offset.X);
        int maxY = Math.Max(minY, area.Bottom - (bounds.Bottom - bounds.Top) + offset.Y);
        return new WorldBounds(minX, minY, maxX, maxY);
    }

    internal void MoveToAnchor(WorldPoint position)
    {
        DesktopNative.WindowRect bounds = GetWindowBounds();
        DrawingPoint offset = GetAnchorOffset(bounds);
        int left = (int)Math.Round(position.X) - offset.X;
        int top = (int)Math.Round(position.Y) - offset.Y;
        if (left != bounds.Left || top != bounds.Top)
        {
            DesktopNative.MoveWindow(_windowHandle, left, top);
        }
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
        bool isButtonDown = DesktopNative.IsPrimaryButtonDown();
        if (!DesktopNative.GetCursorPos(out DrawingPoint cursorPosition))
        {
            EndPointerInteraction(allowClick: false);
            return;
        }
        if (isButtonDown || _isDragging)
        {
            MoveWithPointer(cursorPosition);
        }
        if (!isButtonDown)
        {
            EndPointerInteraction(allowClick: false);
        }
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
            DragStarted?.Invoke(this, EventArgs.Empty);
        }
        DesktopNative.MoveWindow(_windowHandle, _windowOrigin.X + deltaX, _windowOrigin.Y + deltaY);
    }

    internal void CancelPointerInteraction()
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
            _isDragging = false;
            MoveToAnchor(FitAnchorToWorkArea(GetAnchorPosition()));
            DragFinished?.Invoke(this, EventArgs.Empty);
        }
        else if (allowClick)
        {
            OnOverlayClicked();
        }
    }

    private DesktopNative.WindowRect GetWindowBounds()
    {
        if (!DesktopNative.GetWindowRect(_windowHandle, out DesktopNative.WindowRect bounds))
        {
            throw new InvalidOperationException("오버레이 창의 현재 위치를 읽을 수 없습니다.");
        }
        return bounds;
    }

    private DrawingPoint GetAnchorOffset(DesktopNative.WindowRect bounds)
    {
        WorldPoint anchor = WindowAnchor;
        return new DrawingPoint((int)Math.Round(anchor.X * (bounds.Right - bounds.Left) / Width), (int)Math.Round(anchor.Y * (bounds.Bottom - bounds.Top) / Height));
    }
}
