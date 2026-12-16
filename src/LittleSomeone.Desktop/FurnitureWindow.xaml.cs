using System.Windows;

namespace LittleSomeone.Desktop;

public partial class FurnitureWindow : OverlayWindow
{
    public FurnitureWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs eventArgs)
    {
        base.OnSourceInitialized(eventArgs);
        SetClickThrough(true);
    }

    public void SetEditing(bool isEditing)
    {
        SetClickThrough(!isEditing);
        Topmost = isEditing;
        _editingOutline.Visibility = isEditing ? Visibility.Visible : Visibility.Collapsed;
    }
}
