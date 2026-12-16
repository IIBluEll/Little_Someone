using System.Windows;
using System.Drawing;
using Forms = System.Windows.Forms;

namespace LittleSomeone.Desktop;

public partial class App : Application
{
    private MainWindow _characterWindow = null!;
    private FurnitureWindow _furnitureWindow = null!;
    private Forms.NotifyIcon? _trayIcon;

    protected override void OnStartup(StartupEventArgs eventArgs)
    {
        base.OnStartup(eventArgs);
        _characterWindow = new MainWindow();
        _furnitureWindow = new FurnitureWindow();
        PlaceOverlays();
        _furnitureWindow.Show();
        _characterWindow.Show();

        Forms.ContextMenuStrip menu = new();
        Forms.ToolStripMenuItem editItem = new("가구 배치 편집") { CheckOnClick = true };
        editItem.CheckedChanged += (_, _) => _furnitureWindow.SetEditing(editItem.Checked);
        menu.Items.Add(editItem);
        menu.Items.Add("위치 되돌리기", null, (_, _) => PlaceOverlays());
        menu.Items.Add("종료", null, (_, _) => Shutdown());
        _trayIcon = new Forms.NotifyIcon { Icon = SystemIcons.Application, Text = "Little Someone", ContextMenuStrip = menu, Visible = true };
    }

    protected override void OnExit(ExitEventArgs eventArgs)
    {
        _trayIcon?.ContextMenuStrip?.Dispose();
        _trayIcon?.Dispose();
        base.OnExit(eventArgs);
    }

    private void PlaceOverlays()
    {
        Rect workArea = SystemParameters.WorkArea;
        _furnitureWindow.Left = Math.Max(workArea.Left, workArea.Right - _furnitureWindow.Width - 40);
        _furnitureWindow.Top = Math.Max(workArea.Top, workArea.Bottom - _furnitureWindow.Height - 36);
        _characterWindow.Left = Math.Max(workArea.Left, _furnitureWindow.Left - _characterWindow.Width - 24);
        _characterWindow.Top = Math.Max(workArea.Top, workArea.Bottom - _characterWindow.Height - 36);
    }
}
